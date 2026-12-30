using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// How bash set up a command's standard files (slice 124 of ~128 of #252, ChildProcess.Shell): stdin, stdout and
// stderr, the bytes written to a stdin pipe or the descriptor a here-string is open on, and whether bash ran it in an
// asynchronous list (a process substitution: SIGINT and SIGQUIT ignored)
[DebuggerDisplay("Input={Input}, Output={Output}, Errors={Errors}")]
public sealed record ShellIo(
    ShellInput Input,
    ShellOutput Output,
    ShellErrors Errors,
    ReadOnlyMemory<byte> Bytes,
    int Descriptor,
    bool Asynchronous
)
{
    // The file stdout is opened on (created or truncated, mode 0666 less the umask) when Output is File, and the one
    // stderr is opened on when Errors is File; each NUL-terminated
    public ReadOnlyMemory<byte> OutputFile { get; init; }

    public ReadOnlyMemory<byte> ErrorsFile { get; init; }

    // "$(cmd)": stdin and stderr this process's
    public static ShellIo Read { get; } =
        Of(input: ShellInput.Inherit, output: ShellOutput.Capture, errors: ShellErrors.Inherit);

    // "$(cmd 2> /dev/null)"
    public static ShellIo ReadQuietly { get; } =
        Of(input: ShellInput.Inherit, output: ShellOutput.Capture, errors: ShellErrors.Null);

    // "$(cmd < /dev/null)"
    public static ShellIo ReadFromNull { get; } =
        Of(input: ShellInput.Null, output: ShellOutput.Capture, errors: ShellErrors.Inherit);

    // "$(cmd < /dev/null 2> /dev/null)"
    public static ShellIo ReadFromNullQuietly { get; } =
        Of(input: ShellInput.Null, output: ShellOutput.Capture, errors: ShellErrors.Null);

    // "cmd": every standard file this process's
    public static ShellIo AsIs { get; } =
        Of(input: ShellInput.Inherit, output: ShellOutput.Inherit, errors: ShellErrors.Inherit);

    // "cmd 2> /dev/null"
    public static ShellIo Quietly { get; } =
        Of(input: ShellInput.Inherit, output: ShellOutput.Inherit, errors: ShellErrors.Null);

    // "cmd > /dev/null 2>&1"
    public static ShellIo Silently { get; } =
        Of(input: ShellInput.Inherit, output: ShellOutput.Null, errors: ShellErrors.Output);

    // "cmd < /dev/null": stdout and stderr this process's
    public static ShellIo FromNull { get; } =
        Of(input: ShellInput.Null, output: ShellOutput.Inherit, errors: ShellErrors.Inherit);

    public static ShellIo Of(ShellInput input, ShellOutput output, ShellErrors errors)
    {
        return new(
            Input: input,
            Output: output,
            Errors: errors,
            Bytes: ReadOnlyMemory<byte>.Empty,
            Descriptor: -1,
            Asynchronous: false
        );
    }

    // "printf '%s' bytes | cmd ...": stdin a pipe the bytes are written to, the rest as given
    public static ShellIo Piped(ReadOnlyMemory<byte> bytes, ShellOutput output, ShellErrors errors)
    {
        return new(
            Input: ShellInput.Bytes,
            Output: output,
            Errors: errors,
            Bytes: bytes,
            Descriptor: -1,
            Asynchronous: false
        );
    }

    // "cmd ... 2> errors" (and "> output" when output is given): stderr opened on that file, stdout a file too or as given
    public ShellIo WithFiles(string? output, string errors)
    {
        return this with
        {
            Output = output is null ? this.Output : ShellOutput.File,
            OutputFile = output is null ? ReadOnlyMemory<byte>.Empty : Terminated(output),
            Errors = ShellErrors.File,
            ErrorsFile = Terminated(errors),
        };
    }

    private static byte[] Terminated(string path)
    {
        return [.. System.Text.Encoding.UTF8.GetBytes(path), 0];
    }

    // "cmd <<< text ...": stdin the here-string's descriptor, the rest as given
    public static ShellIo FromDescriptor(int descriptor, ShellOutput output, ShellErrors errors)
    {
        return new(
            Input: ShellInput.Descriptor,
            Output: output,
            Errors: errors,
            Bytes: ReadOnlyMemory<byte>.Empty,
            Descriptor: descriptor,
            Asynchronous: false
        );
    }
}
