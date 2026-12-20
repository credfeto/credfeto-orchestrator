using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The commands, files, environment and clock the start-up checks ask, each answered in this process as the tool, bash
// or the command bash ran would answer it
public interface IStartUpTools
{
    // What credfeto-orchestrator config <arguments> prints on stdout, and its exit status; its own messages go to
    // stderr, as they did from bash
    ValueTask<ToolAnswer> ConfigAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken);

    // What git -C <repository> <arguments> prints on stdout, and its exit status (127 when git cannot be run); its
    // stderr is thrown away (bash's 2>/dev/null)
    ValueTask<ToolAnswer> GitAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    );

    // The exit status of credfeto-orchestrator agent stop-ssh-agent --socket <socket> --user <user>, which prints
    // nothing (bash sent its output and errors to /dev/null)
    ValueTask<int> StopSshAgentAsync(string socket, string user, CancellationToken cancellationToken);

    // The value of a variable in the environment bash gave the tool, null when it is not set
    string? Variable(string name);

    // What credfeto-orchestrator git commits-behind --repo <repository> --ref HEAD --upstream origin/main prints on
    // stdout, and its exit status; its stderr is thrown away (lib/git's quiet _git_tool_answers)
    ValueTask<ToolAnswer> CommitsBehindAsync(string repository, CancellationToken cancellationToken);

    // What credfeto-orchestrator discord <arguments> prints on stdout given no stdin, and its exit status, the
    // arguments' bytes as bash passed them; its own messages go to stderr, as they did from bash
    ValueTask<ToolAnswer> DiscordAsync(
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        CancellationToken cancellationToken
    );

    // The exit status of curl <arguments> as lib/discord's _discord_post ran it: found in PATH (with HOME for a ~
    // element) as bash finds a command, its stdout and stderr thrown away, with the environment bash gave it, which
    // had load_env_config's exports
    ValueTask<int> CurlAsync(
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        string? path,
        string? home,
        IReadOnlyList<EnvExport> exports,
        CancellationToken cancellationToken
    );

    // date +%s
    long Now();

    // [ -f path ]: a regular file, following links
    bool IsRegularFile(string path);

    // The bytes `read -r line < path` reads, up to the first newline or the end, before it drops NULs and strips white
    // space; empty when the file cannot be opened or read
    byte[] ReadFirstLine(string path);

    // mkdir -p of directory, its failure ignored, then printf '%s' of content > path, whose failure is ignored too
    void Record(string directory, string path, ReadOnlyMemory<byte> content);
}
