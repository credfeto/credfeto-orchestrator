using System.IO;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class BashLogTests : TestBase
{
    [Theory]
    [InlineData(false, "0a e2 86 92 20 68 69 0a")]
    [InlineData(true, "0a 1b 5b 33 32 6d e2 86 92 1b 5b 30 6d 20 68 69 0a")]
    public async Task InfoGoesToStdoutAsLibCorePrintsItAsync(bool terminal, string output)
    {
        (string written, string errors) = await this.WriteAsync(
            terminal: terminal,
            write: static (log, message, token) => log.InfoAsync(message: message, cancellationToken: token)
        );

        Assert.Equal(expected: output, actual: written);
        Assert.Equal(expected: string.Empty, actual: errors);
    }

    [Theory]
    [InlineData(false, "0a 21 20 68 69 0a")]
    [InlineData(true, "0a 1b 5b 33 33 6d 21 1b 5b 30 6d 20 68 69 0a")]
    public async Task WarnGoesToStderrAsLibCorePrintsItAsync(bool terminal, string error)
    {
        (string written, string errors) = await this.WriteAsync(
            terminal: terminal,
            write: static (log, message, token) => log.WarnAsync(message: message, cancellationToken: token)
        );

        Assert.Equal(expected: string.Empty, actual: written);
        Assert.Equal(expected: error, actual: errors);
    }

    [Theory]
    [InlineData(false, "0a e2 9c 97 20 68 69 0a")]
    [InlineData(true, "0a 1b 5b 33 31 6d e2 9c 97 1b 5b 30 6d 20 68 69 0a")]
    public async Task DieGoesToStderrAsLibCorePrintsItAsync(bool terminal, string error)
    {
        (string written, string errors) = await this.WriteAsync(
            terminal: terminal,
            write: static (log, message, token) => log.DieAsync(message: message, cancellationToken: token)
        );

        Assert.Equal(expected: string.Empty, actual: written);
        Assert.Equal(expected: error, actual: errors);
    }

    private async Task<(string Output, string Error)> WriteAsync(
        bool terminal,
        System.Func<BashLog, System.ReadOnlyMemory<byte>, System.Threading.CancellationToken, ValueTask> write
    )
    {
        await using MemoryStream output = new();
        await using MemoryStream error = new();
        BashLog log = new(output: output, outputIsTerminal: terminal, error: error, errorIsTerminal: terminal);

        await write(log, "hi"u8.ToArray(), this.CancellationToken());

        return (Hex(output.ToArray()), Hex(error.ToArray()));
    }

    private static string Hex(byte[] bytes)
    {
        return string.Join(
            separator: ' ',
            values: System.Array.ConvertAll(array: bytes, converter: static b =>
                b.ToString(format: "x2", provider: System.Globalization.CultureInfo.InvariantCulture)
            )
        );
    }
}
