using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Run;

namespace Credfeto.Orchestrator.Cmd;

// The tool's own commands run in the tick's process (slice 133 of 142 of #252): the commands ToolCommands runs, with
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
            Input: () => new MemoryStream(buffer: input, writable: false),
            Output: () => new KeptOpen(io.Output),
            Text: text,
            Error: io.Error,
            Variable: io.Variable
        );

        return await ToolCommands.RunAsync(args: [.. arguments], io: own, cancellationToken: cancellationToken);
    }
}
