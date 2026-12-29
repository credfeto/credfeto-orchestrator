using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// What Session reads, writes and runs (slice 127 of 128 of #252), each as lib/podman, lib/state, lib/fingerprints,
// lib/github, lib/github-status and lib/workflow-board ran it for oneshot's session block
public interface ISessionTools
{
    // lib/core's info, warn and success lines
    void Info(string message);

    void Warn(string message);

    void Success(string message);

    // info's line sent to stderr (info ... >&2)
    void Note(string message);

    // Bytes written to stdout as they are (podman's output)
    void Output(ReadOnlySpan<byte> text);

    // Bytes written to stderr as they are (podman's stderr, the session's result text)
    void Error(ReadOnlySpan<byte> text);

    // The tool with these arguments: stdin the input (/dev/null when null), stderr hidden when quiet (else this
    // process's), stdout read; ORCHESTRATOR_CFWF_MCP_URL assigned the request's
    SessionOutput Tool(SessionRequest request, IReadOnlyList<string> arguments, string? input, bool quiet);

    // The tool with these arguments, stdin /dev/null, stderr this process's and stdout this process's, or sent to
    // stderr when toErrors: its status
    int ToolRun(SessionRequest request, IReadOnlyList<string> arguments, bool toErrors);

    // The tool with these arguments, stdin the input and stdout and stderr this process's: its status
    int ToolRunWithInput(SessionRequest request, IReadOnlyList<string> arguments, string input);

    // podman create-secret --name <name> with the secret on its stdin and this process's stdout and stderr: the status.
    // The secret is never an argument and is never written anywhere else
    int CreateSecret(SessionRequest request, string name, string secret);

    // podman run-container with the tool's arguments, podman's NUL-ended on its stdin, its stdout written to the output
    // file and its stderr to the error file: the tool's status
    int RunContainer(
        SessionRequest request,
        IReadOnlyList<string> toolArguments,
        IReadOnlyList<string> podmanArguments,
        string outputFile,
        string errorFile
    );

    // gh with these arguments, stdin the input (/dev/null when null), its stderr hidden: status and stdout
    SessionOutput GitHub(IReadOnlyList<string> arguments, string? input);

    // A program found on PATH (gpg, gpgconf, gpg-connect-agent, git), stdin the input (/dev/null when null), stderr
    // hidden: status and stdout; 127 when it is not found
    SessionOutput Program(string name, IReadOnlyList<string> arguments, string? input);

    // gpg --batch --no-tty --export <key> 2>/dev/null | GNUPGHOME=<home> gpg --batch --no-tty --import --quiet
    // 2>/dev/null: the pipeline's status
    int CopyPublicKey(string key, string gnupgHome);

    // The time now, in the local time zone
    DateTimeOffset Now();

    // sleep <seconds>
    ValueTask PauseAsync(int seconds, CancellationToken cancellationToken);

    // Writes the answer file's "started" before the container starts
    void MarkStarted();

    // mktemp [-d] with the suffix in the directory: the path, or null when it could not be made
    string? TemporaryFile(string directory, string suffix);

    string? TemporaryDirectory(string directory, string suffix);

    // Writes the file (made if missing, truncated if not): whether it did
    bool WriteFile(string path, ReadOnlySpan<byte> content);

    // The file's content, or null when it cannot be read
    byte[]? ReadFile(string path);

    bool CopyFile(string source, string destination);

    // mkdir -p
    bool MakeDirectories(string path);

    // chmod 0700
    bool OwnerOnly(string path);

    // touch
    bool Touch(string path);

    // rm -f, rm -rf: whether nothing is left
    bool Delete(string path);

    bool DeleteTree(string path);

    // What is at the path, links not followed (Link or DanglingLink for a link) or followed
    SessionPathKind Kind(string path, bool follow);

    // The directory's entries (full paths, sorted), or null when it cannot be read
    IReadOnlyList<string>? Entries(string directory);

    // The regular files under the directory (paths relative to it), any entry named .git skipped, links not followed
    IReadOnlyList<string> Files(string directory);

    // Whether a per-item directory has been idle for more than the minutes (transcript_item_idle): true, false, or null
    // when it cannot be read
    bool? Idle(string directory, int minutes, bool directoryTimeCounts);
}
