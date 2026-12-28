using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// What one session's run holds as it goes (slice 127 of 128 of #252): lib/podman's invocation-scoped globals (the
// temporary files and directories and the secrets made for it, the container's arguments), the SESSION_* outcome
// globals of lib/globals, main's pre-session captures and the per-run values handed back
public sealed class SessionState
{
    public SessionState(SessionRequest request)
    {
        this.Request = request;
        this.Pulled = request.Flag("ORCHESTRATOR_IMAGE_PULLED_THIS_RUN");
        this.Memory = request.Text("AGENT_CONTAINER_MEMORY");
    }

    public SessionRequest Request { get; }

    public SessionAnswer Answer { get; } = new();

    // ORCHESTRATOR_IMAGE_PULLED_THIS_RUN and AGENT_CONTAINER_MEMORY
    public bool Pulled { get; set; }

    public string Memory { get; set; }

    // CLAUDE_MD_TMPFILE, CLAUDE_SCRATCH_TMPDIR, GPG_PUBKEY_TMPDIR and the session's result file
    public string? ClaudeMdFile { get; set; }

    public string? ScratchDirectory { get; set; }

    public string? GpgDirectory { get; set; }

    public string? ResultFile { get; set; }

    // PODMAN_SECRET_NAME, GH_ENTERPRISE_SECRET_NAME and KB_MCP_SECRET_NAME, as they are made
    public List<string> Secrets { get; } = [];

    // PODMAN_RUN_ARGS
    public List<string> RunArguments { get; } = [];

    // SESSION_DENIAL_COUNT, SESSION_DENIED_COMMANDS, SESSION_TOOL_DENIED_QUIT, SESSION_RESULT_TEXT
    public int DenialCount { get; set; }

    public string DeniedCommands { get; set; } = string.Empty;

    public bool ToolDeniedQuit { get; set; }

    public string ResultText { get; set; } = string.Empty;

    // main's pre_session_board_status, pre_session_comment_ts (null when it could not be computed) and
    // pre_session_head
    public string PreBoard { get; set; } = string.Empty;

    public string? PreCommentTime { get; set; }

    public string PreHead { get; set; } = string.Empty;

    // The kind of the last pre-flight failure (PREFLIGHT_FAILURE_KIND): name-conflict, github-ssh-auth or container
    public string PreflightKind { get; set; } = string.Empty;
}
