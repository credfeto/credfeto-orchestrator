using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// prepare_claude_container_args for an agent session (slice 127 of 128 of #252): the CLAUDE.md file and the scratch
// directory made under XDG_RUNTIME_DIR (the pre-check's log copied in), the persistent state, transcript and cache
// directories made, the memory limit resolved, then the container's arguments: the run options, the mounts, the
// secret-file masks, the agent session's own mounts and environment, and the three secrets, each removed first and
// made only when its token is set
public sealed partial class Session
{
    private static readonly string SystemTemporary = Path.Combine(path1: "/", path2: "tmp");

    private static readonly string[] StateDirectories = ["sessions", "session-env", "plans", "cache", "backups"];

    private void PrepareContainer(SessionState state, string container)
    {
        SessionRequest request = state.Request;

        if (request.Text("CLAUDE_MD").Length == 0)
        {
            throw DiesWithError(state: state, message: "claude_md_content is required but was not provided");
        }

        this.MakeInvocationFiles(state);
        string transcripts = this.MakeStateDirectories(state);
        this.ResolveMemory(state);
        AddRunOptions(state: state, container: container);
        this.AddSshAgent(state);
        this.AddSecretMasks(state);
        state.RunArguments.AddRange(["--volume", state.ClaudeMdFile + ":/home/developer/.claude/CLAUDE.md:ro"]);
        this.AddAgentSession(state: state, transcripts: transcripts);
        AddEnvironment(state: state, name: "GIT_USER_NAME", value: request.Text("GIT_USER_NAME"));
        AddEnvironment(state: state, name: "GIT_USER_EMAIL", value: request.Text("GIT_USER_EMAIL"));
        AddEnvironment(state: state, name: "WORK_ITEM_URL", value: ItemUrl(request));
        this.AddSecrets(state: state, container: container);
        string host = request.Text("GH_HOST");

        if (host.Length > 0)
        {
            AddEnvironment(state: state, name: "GH_HOST", value: NormalizeHost(host));
        }

        state.RunArguments.AddRange([
            "--env",
            "CLAUDE_CODE_AUTO_COMPACT_WINDOW=" + request.Text("CLAUDE_CODE_AUTO_COMPACT_WINDOW"),
            "--env",
            "CODEGRAPH_INIT_TIMEOUT_SECS=" + request.Text("CODEGRAPH_INIT_TIMEOUT_SECS"),
        ]);
    }

    private void MakeInvocationFiles(SessionState state)
    {
        SessionRequest request = state.Request;
        string runtime = RuntimeDirectory(request);
        state.ClaudeMdFile = this._tools.TemporaryFile(directory: runtime, suffix: ".claude-md")
            ?? throw new SessionDiedException("Failed to create temp file for CLAUDE.md");
        _ = this._tools.WriteFile(path: state.ClaudeMdFile, content: Encoding.UTF8.GetBytes(request.Text("CLAUDE_MD")));
        state.ScratchDirectory = this._tools.TemporaryDirectory(directory: runtime, suffix: ".claude-scratch")
            ?? throw new SessionDiedException("Failed to create scratch directory");
        string log = request.Text("PRECHECK_SESSION_LOG");

        if (log.Length == 0)
        {
            return;
        }

        string containerLog = request.Text("PRECHECK_CONTAINER_LOG");
        string name = containerLog[(containerLog.AsSpan().LastIndexOf('/') + 1)..];

        if (!this._tools.CopyFile(source: log, destination: state.ScratchDirectory + "/" + name))
        {
            this._tools.Warn("Failed to copy the pre-check log into the session's scratch directory");
        }
    }

    // The persistent Claude state, the item's transcript directory and the global cache directory: the transcript
    // directory's path
    private string MakeStateDirectories(SessionState state)
    {
        SessionRequest request = state.Request;

        foreach (string name in StateDirectories)
        {
            string directory = request.Text("CLAUDE_STATE_DIR") + "/" + name;

            if (!this._tools.MakeDirectories(directory))
            {
                throw new SessionDiedException("Failed to create persistent Claude state directory: " + directory);
            }
        }

        string transcripts = ItemDirectory(request: request, root: "transcripts");

        if (!this.EnsureItemDirectory(state: state, directory: transcripts, quiet: false))
        {
            throw new SessionDiedException("Failed to create transcript directory: " + transcripts);
        }

        string cache = request.Text("ORCHESTRATOR_CACHE_DIR") + "/global";

        return this._tools.MakeDirectories(cache)
            ? transcripts
            : throw new SessionDiedException("Failed to create persistent orchestrator cache directory: " + cache);
    }

    private static void AddRunOptions(SessionState state, string container)
    {
        SessionRequest request = state.Request;
        string memory = state.Memory;
        state.RunArguments.AddRange([
            "run",
            "--name",
            container,
            "--rm",
            "--interactive",
            "--userns=keep-id:uid=1000,gid=1000",
            "--user",
            "0:0",
            "--cpus=4",
            "--memory=" + memory,
            "--memory-swap=" + memory,
            "--pids-limit=4096",
            "--init",
            "--volume",
            request.Text("REPO_WORK_DIR") + ":" + request.Text("CONTAINER_REPO_PATH") + ":rw",
            "--volume",
            request.Text("RULES_DIR") + ":" + request.Text("CONTAINER_RULES_PATH") + ":ro",
            "--volume",
            state.ScratchDirectory + ":" + request.Text("CONTAINER_SCRATCH_PATH") + ":rw",
            "--replace",
        ]);
        string parent = request.Text("PODMAN_CGROUP_PARENT");

        if (parent.Length > 0)
        {
            state.RunArguments.AddRange(["--cgroup-parent", parent]);
        }
    }

    private void AddSshAgent(SessionState state)
    {
        string socket = state.Request.Text("SSH_AUTH_SOCK");

        if (socket.Length > 0 && this._tools.Kind(path: socket, follow: true) == SessionPathKind.Socket)
        {
            state.RunArguments.AddRange([
                "--volume",
                socket + ":/tmp/ssh-agent.sock:ro",
                "--env",
                "SSH_AUTH_SOCK=/tmp/ssh-agent.sock",
            ]);

            return;
        }

        this._tools.Warn(
            "SSH_AUTH_SOCK is not set or socket is absent - SSH git operations will not be available in the agent container"
        );
    }

    // An --env for a value that is set
    private static void AddEnvironment(SessionState state, string name, string value)
    {
        if (value.Length > 0)
        {
            state.RunArguments.AddRange(["--env", name + "=" + value]);
        }
    }

    // ensure_item_state_dir: the tool makes the directory and restricts it and its root to the owner; quietly, its
    // own failure (exit 1) is not warned about
    private bool EnsureItemDirectory(SessionState state, string directory, bool quiet)
    {
        IReadOnlyList<string> arguments = ["ensure-item-dir", "--dir", directory];

        if (!quiet)
        {
            return this.StateWrite(state: state, arguments: arguments);
        }

        SessionOutput output = this._tools.Tool(
            request: state.Request,
            arguments: ["state", .. arguments],
            input: null,
            quiet: true
        );

        if (output.Status is not (0 or 1))
        {
            this.ToolFailed(
                state: state,
                what: "state ensure-item-dir",
                status: output.Status,
                then: "taking the state change as not made"
            );
        }

        return output.Status == 0;
    }

    // build_item_url
    private static string ItemUrl(SessionRequest request)
    {
        string repository = "https://github.com/" + request.RepoFull;

        return request.ItemType switch
        {
            "Issue" => repository + "/issues/" + request.ItemId,
            PULL_REQUEST => repository + "/pull/" + request.ItemId,
            _ => repository,
        };
    }

    // normalize_gh_host: lower-cased, api.github.com folded to github.com
    private static string NormalizeHost(string host)
    {
        string lower = AsciiLower(host);

        return StringComparer.Ordinal.Equals(x: lower, y: "api.github.com") ? "github.com" : lower;
    }

    // ASCII letters lower-cased, as jq's ascii_downcase and bash's ${x,,} over a host name
    private static string AsciiLower(string text)
    {
        char[] characters = text.ToCharArray();

        for (int index = 0; index < characters.Length; ++index)
        {
            char character = characters[index];
            characters[index] = character is >= 'A' and <= 'Z' ? (char)(character + ('a' - 'A')) : character;
        }

        return new(characters);
    }

    // <SESSION_BASE_DIR>/<root>/<type>_<id> (transcript_dir_path, codegraph_index_dir_path)
    private static string ItemDirectory(SessionRequest request, string root)
    {
        return request.Text("SESSION_BASE_DIR") + "/" + root + "/" + request.ItemType + "_" + request.ItemId;
    }

    private static string RuntimeDirectory(SessionRequest request)
    {
        string runtime = request.Text("XDG_RUNTIME_DIR");

        return runtime.Length > 0 ? runtime : SystemTemporary;
    }
}
