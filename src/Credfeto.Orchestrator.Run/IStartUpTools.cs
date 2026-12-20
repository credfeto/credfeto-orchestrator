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
    // stderr is thrown away (bash's 2>/dev/null); git found and run as CommandAsync runs a command
    ValueTask<ToolAnswer> GitAsync(
        string repository,
        IReadOnlyList<string> arguments,
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    );

    // The exit status of credfeto-orchestrator agent stop-ssh-agent --socket <socket> --user <user>, which prints
    // nothing (bash sent its output and errors to /dev/null)
    ValueTask<int> StopSshAgentAsync(string socket, string user, CancellationToken cancellationToken);

    // The value of a variable in the environment bash gave the tool, null when it is not set
    string? Variable(string name);

    // What credfeto-orchestrator git commits-behind --repo <checkout directory> --ref HEAD --upstream origin/main
    // prints on stdout, and its exit status; its stderr is thrown away (lib/git's quiet _git_tool_answers)
    ValueTask<ToolAnswer> CommitsBehindAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    );

    // What credfeto-orchestrator discord <arguments> prints on stdout given no stdin, and its exit status, the
    // arguments' bytes as bash passed them; its own messages go to stderr, as they did from bash
    ValueTask<ToolAnswer> DiscordAsync(
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        CancellationToken cancellationToken
    );

    // The exit status bash gave the command (ChildCommand): curl as lib/discord's _discord_post ran it, gpg for the
    // signing key check and ssh-add for preload_ssh_keys, found in PATH as bash finds a command, run with the
    // environment bash gave it after load_env_config (ChildEnvironment) and the signal mask bash's children had
    // (ChildProcess)
    ValueTask<int> CommandAsync(ChildCommand command, CancellationToken cancellationToken);

    // The exit status of credfeto-orchestrator agent ssh-key-state --socket <socket>, which prints nothing (bash sent
    // its output and errors to /dev/null)
    ValueTask<int> SshKeyStateAsync(ReadOnlyMemory<byte> socket, CancellationToken cancellationToken);

    // [ -S path ]: a socket, following links
    bool IsSocket(ReadOnlyMemory<byte> path);

    // bash's EUID
    uint EffectiveUserId();

    // date +%s
    long Now();

    // [ -f path ]: a regular file, following links
    bool IsRegularFile(string path);

    // The bytes `read -r line < path` reads, up to the first newline or the end, before it drops NULs and strips white
    // space; empty when the file cannot be opened or read
    byte[] ReadFirstLine(string path);

    // The bytes of the file at path as cat read them, or null when cat could not open or read it (a directory, a file
    // it may not read, nothing there)
    byte[]? ReadFile(ReadOnlySpan<byte> path);

    // mkdir -p directory: null when it succeeded, else why not
    string? MakeDirectoryParents(ReadOnlySpan<byte> directory);

    // printf of content > path, as one write: null when it succeeded, else why not (the open or the write failed)
    string? Redirect(ReadOnlySpan<byte> path, ReadOnlySpan<byte> content);

    // mkdir -p of directory, its failure ignored, then printf '%s' of content > path, whose failure is ignored too
    void Record(string directory, string path, ReadOnlyMemory<byte> content);

    // name=value as main assigns a shell variable: when name was exported to the tool (an entry of the environment bash
    // gave it), every command run after this gets value
    void Assign(string name, ReadOnlyMemory<byte> value);
}
