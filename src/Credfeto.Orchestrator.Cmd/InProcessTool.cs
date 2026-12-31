using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Run;

namespace Credfeto.Orchestrator.Cmd;

// The tool's own commands run in the tick's process (slice 133 of 140 of #252): the commands ToolCommands runs, with
// stdin the bytes the child would have read, stdout collected (bytes written untouched and text written as Console.Out
// writes it: UTF-8, no byte order mark, flushed as written, so the two stay in order), stderr and the environment the
// child would have had
internal sealed class InProcessTool : ISelfTool
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public bool Runs(IReadOnlyList<string> arguments)
    {
        return ToolCommands.RunsInProcess([.. arguments]);
    }

    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> arguments,
        SelfToolIo io,
        CancellationToken cancellationToken
    )
    {
        await using StreamWriter text = new(stream: io.Output, encoding: Utf8, leaveOpen: true) { AutoFlush = true };
        byte[] input = io.Input.ToArray();
        ToolIo own = new(
            Input: io.InputInherited
                ? Console.OpenStandardInput
                : () => new MemoryStream(buffer: input, writable: false),
            Output: () => new KeptOpen(io.Output),
            Text: text,
            Error: io.Error,
            Errors: () => new KeptOpen(io.Errors),
            Variable: io.Variable,
            Arguments: () => CommandLine(arguments),
            Children: new(
                Input: io.InputInherited ? default(ReadOnlyMemory<byte>?) : input,
                Environment: SelfToolPrograms.Overrides(
                    variable: io.Variable,
                    blockNames: Names(io.Environment),
                    ownNames: OwnNames()
                ),
                Program: SelfToolPrograms.Resolver(io.Variable)
            )
        );

        return await ToolCommands.RunAsync(args: [.. arguments], io: own, cancellationToken: cancellationToken);
    }

    // The command line the child would have had: this executable, then the arguments, as UTF-8
    private static IReadOnlyList<ReadOnlyMemory<byte>> CommandLine(IReadOnlyList<string> arguments)
    {
        List<ReadOnlyMemory<byte>> line = [Utf8.GetBytes(Environment.ProcessPath ?? string.Empty)];
        line.AddRange(arguments.Select(argument => (ReadOnlyMemory<byte>)Utf8.GetBytes(argument)));

        return line;
    }

    // The names of an environment block's NAME=value entries
    private static IEnumerable<string> Names(IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        foreach (ReadOnlyMemory<byte> entry in environment)
        {
            int equals = entry.Span.IndexOf((byte)'=');

            if (equals > 0)
            {
                yield return Encoding.UTF8.GetString(entry.Span[..equals]);
            }
        }
    }

    private static IEnumerable<string> OwnNames()
    {
        return Environment.GetEnvironmentVariables().Keys.Cast<string>();
    }
}
