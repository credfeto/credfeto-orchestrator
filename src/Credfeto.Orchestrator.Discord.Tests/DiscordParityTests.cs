using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Discord.Tests;

// Every fixture case, built through the discord command line from the same values (their bytes, and the strings .NET
// makes of them): the payload must be the text the shell function printed with jq, or the cases marked "refuses"
// refused
public sealed class DiscordParityTests : TestBase
{
    // How the runtime reads an argument on Linux: UTF-8, every invalid sequence replaced with U+FFFD
    private static readonly Encoding Arguments = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: false
    );

    public static Task<TheoryData<string, int, string>> CasesAsync()
    {
        return DiscordParityFixture.CaseNamesAsync();
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task ThePayloadMatchesTheShellFunctionAsync(string fixture, int index, string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        DiscordParityCase parity = await DiscordParityFixture.CaseAsync(
            resourceName: fixture,
            index: index,
            cancellationToken: cancellationToken
        );

        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using StringWriter output = new(CultureInfo.InvariantCulture);
        IReadOnlyList<byte[]> raw = CommandLine(parity);
        int status = await DiscordCommandRunner.RunAsync(
            args: [.. raw.Select(Arguments.GetString)],
            input: () => throw new InvalidOperationException("stdin was opened"),
            rawArguments: () => [.. raw.Select(bytes => new ReadOnlyMemory<byte>(bytes))],
            output: output,
            error: error,
            cancellationToken: cancellationToken
        );

        if (StringComparer.Ordinal.Equals(x: parity.Tool, y: "refuses"))
        {
            Assert.Equal(expected: $"{name}: {DiscordCommandRunner.Refused}", actual: $"{name}: {status}");

            return;
        }

        Assert.Equal(expected: $"{name}: {parity.Status}", actual: $"{name}: {status}");
        Assert.Equal(expected: parity.Stdout, actual: output.ToString());
        Assert.Equal(expected: string.Empty, actual: error.ToString());
    }

    // The bytes of each argument lib/discord hands the tool
    private static List<byte[]> CommandLine(DiscordParityCase parity)
    {
        Assert.Equal(expected: parity.Options.Count, actual: parity.Arguments.Count);
        List<byte[]> args =
        [
            Encoding.UTF8.GetBytes(DiscordCommandParser.Verb),
            Encoding.UTF8.GetBytes(DiscordCommandParser.Payload),
            Encoding.UTF8.GetBytes(parity.Kind),
        ];

        for (int index = 0; index < parity.Options.Count; index++)
        {
            args.Add(Encoding.UTF8.GetBytes("--" + parity.Options[index]));
            args.Add(PrintfEscapes.Decode(parity.Arguments[index]));
        }

        return args;
    }
}
