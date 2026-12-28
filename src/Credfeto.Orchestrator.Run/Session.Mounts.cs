using System;
using System.Collections.Generic;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The agent session's mounts (slice 127 of 128 of #252): add_secret_mask_podman_args (an empty file mounted over every
// untracked file in the checkout whose name matches the secret-file list), add_agent_session_podman_args (GPG signing,
// ~/.database, the persistent ~/.claude state, the transcripts and the global cache), add_codegraph_index_podman_args
// and validate_bind_mounts
public sealed partial class Session
{
    private void AddSecretMasks(SessionState state)
    {
        SessionRequest request = state.Request;
        string local = request.Text("SECRET_FILES_LOCAL_DIR") + "/secret-files.local";
        string file =
            this._tools.Kind(path: local, follow: true) == SessionPathKind.File
                ? local
                : request.Text("SECRET_FILES_DIR") + "/secret-files";
        byte[] content = this._tools.ReadFile(file)
            ?? throw new SessionDiedException("Secret file pattern list " + file + " is missing or unreadable");
        List<string> patterns = SecretPatterns(Encoding.UTF8.GetString(content));

        if (patterns.Count == 0)
        {
            throw new SessionDiedException("Secret file pattern list " + file + " lists no pattern");
        }

        string repository = request.Text("REPO_WORK_DIR");
        string[] neverSecret = request.Text("SECRET_FILES_NEVER_SECRET").Split('\n');
        List<string> candidates = [];

        foreach (string path in this._tools.Files(repository))
        {
            string name = path[(path.AsSpan().LastIndexOf('/') + 1)..];

            if (
                Array.IndexOf(array: neverSecret, value: name) < 0
                && patterns.Exists(pattern => SessionGlob.Matches(pattern: pattern, text: name))
            )
            {
                candidates.Add(path);
            }
        }

        if (candidates.Count > 0)
        {
            this.MaskUntracked(state: state, candidates: candidates);
        }
    }

    private void MaskUntracked(SessionState state, List<string> candidates)
    {
        SessionRequest request = state.Request;
        string repository = request.Text("REPO_WORK_DIR");
        SessionOutput listed = this._tools.Program(
            name: "git",
            arguments: ["-C", repository, "ls-files", "-z"],
            input: null
        );
        HashSet<string> tracked = [with(StringComparer.Ordinal)];

        if (listed.Status == 0)
        {
            tracked.UnionWith(listed.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries));
        }
        else
        {
            this._tools.Warn(
                "git ls-files failed in " + repository + "; masking every secret-pattern file, tracked or not"
            );
        }

        List<string> masked = [];
        List<string> unmasked = [];

        foreach (string path in candidates)
        {
            if (tracked.Contains(path))
            {
                unmasked.Add(path);

                continue;
            }

            state.RunArguments.AddRange([
                "--volume",
                "/dev/null:" + request.Text("CONTAINER_REPO_PATH") + "/" + path + ":ro",
            ]);
            masked.Add(path);
        }

        if (masked.Count > 0)
        {
            this._tools.Warn(
                "Masking secret-bearing files in the agent container: " + string.Join(separator: ' ', values: masked)
            );
        }

        if (unmasked.Count > 0)
        {
            this._tools.Warn(
                "Leaving tracked files that match a secret pattern unmasked (already in the repository): "
                    + string.Join(separator: ' ', values: unmasked)
            );
        }
    }

    // The list's patterns: each line without what follows a #, without surrounding whitespace, when not empty
    private static List<string> SecretPatterns(string list)
    {
        List<string> patterns = [];

        foreach (string line in list.Split('\n'))
        {
            int comment = line.IndexOf('#', StringComparison.Ordinal);
            string pattern = (comment >= 0 ? line[..comment] : line).Trim(' ', '\t', '\r', '\v', '\f');

            if (pattern.Length > 0)
            {
                patterns.Add(pattern);
            }
        }

        return patterns;
    }

    private void AddAgentSession(SessionState state, string transcripts)
    {
        SessionRequest request = state.Request;
        this.VerifyGpgSigning(state);
        this.AddGpg(state);
        string home = request.Text("HOME");

        if (this._tools.Kind(path: home + "/.database", follow: true) == SessionPathKind.File)
        {
            state.RunArguments.AddRange(["--volume", home + "/.database:/home/developer/.database:ro"]);
        }
        else
        {
            this._tools.Warn(
                "$HOME/.database not found - database credentials will not be available in the agent container"
            );
        }

        foreach (string name in StateDirectories)
        {
            state.RunArguments.AddRange([
                "--volume",
                request.Text("CLAUDE_STATE_DIR") + "/" + name + ":/home/developer/.claude/" + name + ":rw",
            ]);
        }

        state.RunArguments.AddRange([
            "--volume",
            transcripts + ":/home/developer/.claude/projects:rw",
            "--volume",
            request.Text("ORCHESTRATOR_CACHE_DIR") + "/global:/home/developer/.cache/orchestrator/global:rw",
        ]);
        AddEnvironment(state: state, name: "GIT_SIGNING_KEY", value: request.Text("GIT_SIGNING_KEY"));
    }

    // add_codegraph_index_podman_args: the item's index directory mounted at the checkout's .codegraph, unless the
    // checkout tracks files there (or git cannot say), and touched so the prune measures idleness from this session
    private void AddCodeGraphIndex(SessionState state)
    {
        SessionRequest request = state.Request;
        string repository = request.Text("REPO_WORK_DIR");
        SessionOutput tracked = this._tools.Program(
            name: "git",
            arguments: ["-C", repository, "ls-files", "--", ".codegraph"],
            input: null
        );

        if (tracked.Status != 0)
        {
            this._tools.Warn(
                "git ls-files -- .codegraph failed in "
                    + repository
                    + ", so the CodeGraph index is not mounted in case the checkout tracks files there - this session runs without a CodeGraph index"
            );

            return;
        }

        if (tracked.Trimmed.Length > 0)
        {
            this._tools.Warn(
                "The checkout tracks files under .codegraph, so the CodeGraph index is not mounted over them - this session runs without a CodeGraph index"
            );

            return;
        }

        string index = ItemDirectory(request: request, root: "codegraph");

        if (!this.EnsureItemDirectory(state: state, directory: index, quiet: true))
        {
            this._tools.Warn(
                "Failed to create CodeGraph index directory: " + index + " - this session's index will not be kept"
            );

            return;
        }

        if (!this._tools.Touch(index))
        {
            this._tools.Warn(
                "Failed to record use of CodeGraph index directory " + index + ", so it may be purged as idle"
            );
        }

        state.RunArguments.AddRange(["--volume", index + ":" + request.Text("CONTAINER_REPO_PATH") + "/.codegraph:rw"]);
    }

    // validate_bind_mounts: every --volume source exists (a socket where its name says it is one), since podman makes
    // a missing source as a directory
    private void ValidateBindMounts(SessionState state)
    {
        List<string> arguments = state.RunArguments;

        for (int index = 0; index + 1 < arguments.Count; ++index)
        {
            if (!StringComparer.Ordinal.Equals(x: arguments[index], y: "--volume"))
            {
                continue;
            }

            string volume = arguments[index + 1];
            int colon = volume.IndexOf(':', StringComparison.Ordinal);
            string source = colon >= 0 ? volume[..colon] : volume;
            SessionPathKind kind = this._tools.Kind(path: source, follow: true);

            if (IsSocketPath(source) && kind != SessionPathKind.Socket)
            {
                throw new SessionDiedException(
                    "Bind-mount source must be a socket but is missing or wrong type: " + source
                );
            }

            if (!IsSocketPath(source) && kind == SessionPathKind.Missing)
            {
                throw new SessionDiedException("Bind-mount source does not exist: " + source);
            }
        }
    }

    private static bool IsSocketPath(string source)
    {
        return source.EndsWith(value: ".sock", comparisonType: StringComparison.Ordinal)
            || source.EndsWith(value: "/S.gpg-agent", comparisonType: StringComparison.Ordinal)
            || source.EndsWith(value: "/S.gpg-agent.extra", comparisonType: StringComparison.Ordinal);
    }
}
