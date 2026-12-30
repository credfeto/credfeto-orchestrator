using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// What TickNotices, TickBlocked and TickItemChecks ask of the world (slice 128 of 128 of #252): the clock, the log, the
// tool's own reads and writes run as a child (state, podman, git, config, discovery), gh and git, the webhook post and
// the state files. TickTools answers them for the run; the tests fake them
public interface ITickTools
{
    // date +%s
    long Now();

    // The value of an environment variable, null when it is not set
    string? Variable(string name);

    // lib/core's info (stdout) and warn (stderr) lines
    ValueTask InfoAsync(string message, CancellationToken cancellationToken);

    ValueTask WarnAsync(string message, CancellationToken cancellationToken);

    // lib/core's die line (stderr) for a die that ends only part of the tick, as one in a subshell did
    ValueTask DieTextAsync(string message, CancellationToken cancellationToken);

    // sleep seconds
    ValueTask PauseAsync(int seconds, CancellationToken cancellationToken);

    // The tool (ORCHESTRATOR_CMD) run with these arguments: what it printed on stdout and its exit status (127 when it
    // could not be started)
    ValueTask<TickToolOutput> ToolAsync(TickToolCall call, CancellationToken cancellationToken);

    // The tool run with its stdin the input, its stdout and stderr appended to the file at outputPath (podman
    // run-container's log): its exit status, 127 when it could not be started
    ValueTask<int> ToolToFileAsync(
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte> input,
        string outputPath,
        CancellationToken cancellationToken
    );

    // A command found in PATH (git) run with stdin /dev/null and stderr thrown away: its stdout and exit status
    ValueTask<TickToolOutput> CommandAsync(
        string program,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    );

    // The payload posted to one webhook in this process as _discord_post's curl posted it (WebhookSender): whether the target accepted it
    ValueTask<bool> PostAsync(string payload, string url, CancellationToken cancellationToken);

    // [ -f path ]
    bool IsFile(string path);

    // [ -d path ]
    bool IsDirectory(string path);

    // [ -S path ]
    bool IsSocket(string path);

    // [ -e path ]
    bool Exists(string path);

    // Every regular file under root, relative to it, .git directories left out, as a find that prunes .git lists them:
    // null when the tree cannot be read
    IReadOnlyList<string>? Files(string root);

    // rm -rf path: whether nothing is there afterwards
    bool DeleteTree(string path);

    // The file's text, null when it cannot be read
    string? ReadText(string path);

    // The text written to the file, its directory made first: whether it was written
    bool WriteText(string path, string content);

    // rm -f path: whether nothing is there afterwards
    bool Delete(string path);

    // mv -f source destination: whether it moved
    bool Move(string source, string destination);
}
