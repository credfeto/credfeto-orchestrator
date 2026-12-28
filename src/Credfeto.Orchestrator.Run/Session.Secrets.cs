using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// The container's secrets and the invocation's cleanup (slice 127 of 128 of #252), as prepare_claude_container_args,
// create_podman_secret and cleanup_claude_invocation_tmpfiles did: the secrets are named after the container, each
// removed on every launch whether its token is set or not (and the two pre-rename names swept), made from the token on
// podman's stdin only, and removed again on every path out of the invocation with its temporary files
public sealed partial class Session
{
    private void AddSecrets(SessionState state, string container)
    {
        SessionRequest request = state.Request;
        this.RemoveSecrets(state: state, names: ["claude-oauth-" + request.Owner, "gh-enterprise-token"]);
        this.AddSecret(
            state: state,
            name: "claude-oauth-" + container,
            token: request.Text("OWNER_TOKEN"),
            options: "type=env,target=CLAUDE_CODE_OAUTH_TOKEN",
            label: "Claude OAuth token"
        );
        this.AddSecret(
            state: state,
            name: "gh-enterprise-token-" + container,
            token: request.Text("GH_ENTERPRISE_TOKEN"),
            options: RootOnly("gh-token"),
            label: "GH_ENTERPRISE_TOKEN"
        );
        this.AddSecret(
            state: state,
            name: "kb-mcp-token-" + container,
            token: request.Text("KB_MCP_TOKEN"),
            options: RootOnly("kb-mcp-token"),
            label: "KB_MCP_TOKEN"
        );
    }

    // The secret removed, then, when the token is set, made again from it (create_podman_secret, which removes it once
    // more first) and its --secret argument added; a secret that could not be made stops the launch
    private void AddSecret(SessionState state, string name, string token, string options, string label)
    {
        this.RemoveSecrets(state: state, names: [name]);

        if (token.Length == 0)
        {
            return;
        }

        state.Secrets.Add(name);
        this.RemoveSecrets(state: state, names: [name]);
        int status = this._tools.CreateSecret(request: state.Request, name: name, secret: token);

        if (status is not (0 or 1))
        {
            this.ToolFailed(
                state: state,
                what: "podman create-secret",
                status: status,
                then: "the secret's creation not done"
            );
        }

        if (status != 0)
        {
            throw DiesWithError(state: state, message: "Failed to create Podman secret for " + label);
        }

        state.RunArguments.AddRange(["--secret", name + "," + options]);
    }

    // remove_podman_secrets: one podman secret rm, never a failure
    private void RemoveSecrets(SessionState state, System.Collections.Generic.IReadOnlyList<string> names)
    {
        System.Collections.Generic.List<string> arguments = ["remove-secrets"];

        foreach (string name in names)
        {
            arguments.AddRange(["--name", name]);
        }

        _ = this.PodmanDid(state: state, arguments: arguments, what: "the secrets' removal");
    }

    // root_only_secret_options: a file only the container's root-owned token broker may read
    private static string RootOnly(string file)
    {
        return "type=mount,target=" + file + ",uid=0,gid=0,mode=0400";
    }

    // cleanup_claude_invocation_tmpfiles: the CLAUDE.md file, the GPG and scratch directories and the result file
    // removed, then every secret made for the invocation; nothing is left to remove a second time
    private void CleanupInvocation(SessionState state)
    {
        if (state.ClaudeMdFile is not null)
        {
            _ = this._tools.Delete(state.ClaudeMdFile);
            state.ClaudeMdFile = null;
        }

        if (state.GpgDirectory is not null)
        {
            _ = this._tools.DeleteTree(state.GpgDirectory);
            state.GpgDirectory = null;
        }

        if (state.ScratchDirectory is not null)
        {
            _ = this._tools.DeleteTree(state.ScratchDirectory);
            state.ScratchDirectory = null;
        }

        if (state.ResultFile is not null)
        {
            _ = this._tools.Delete(state.ResultFile);
            state.ResultFile = null;
        }

        foreach (string secret in state.Secrets)
        {
            this.RemoveSecrets(state: state, names: [secret]);
        }

        state.Secrets.Clear();
    }

    // A podman size: a whole number above 0 with an optional b, k, m or g
    [GeneratedRegex(
        pattern: "^[1-9][0-9]*[bkmgBKMG]?$",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex MemorySize { get; }
}
