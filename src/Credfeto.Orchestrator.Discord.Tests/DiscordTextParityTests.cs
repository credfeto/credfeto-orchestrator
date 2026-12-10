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

// Every fixture case, run through the discord command line with exactly the arguments (their bytes, and the strings
// .NET makes of them) and stdin lib/discord's _discord_text_from_tool hands the tool for that function: the text must
// be what the shell function printed with jq, or the cases marked "refuses" refused
public sealed class DiscordTextParityTests : TestBase
{
    // How the runtime reads an argument on Linux: UTF-8, every invalid sequence replaced with U+FFFD
    private static readonly Encoding Arguments = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: false
    );

    public static Task<TheoryData<int, string>> CasesAsync()
    {
        return DiscordTextParityFixture.CaseNamesAsync();
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task TheTextMatchesTheShellFunctionAsync(int index, string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        DiscordTextParityCase parity = await DiscordTextParityFixture.CaseAsync(
            index: index,
            cancellationToken: cancellationToken
        );

        if (StringComparer.Ordinal.Equals(x: parity.Tool, y: "not-called"))
        {
            // serialize_item_status_log with no entries prints [] in bash without asking the tool
            Assert.Equal(expected: $"{name}: []", actual: $"{name}: {parity.Stdout}");

            return;
        }

        (IReadOnlyList<byte[]> raw, byte[] input) = Invocation(parity);
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using StringWriter output = new(CultureInfo.InvariantCulture);
        int status = await DiscordCommandRunner.RunAsync(
            args: [.. raw.Select(Arguments.GetString)],
            input: () => new MemoryStream(input),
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

    // The tool's arguments and stdin for the case, as lib/discord builds them
    private static (IReadOnlyList<byte[]> Args, byte[] Input) Invocation(DiscordTextParityCase parity)
    {
        IReadOnlyList<byte[]> values = [.. parity.Arguments.Select(PrintfEscapes.Decode)];

        return parity.Function switch
        {
            "record_item_status" => (
                [
                    Utf8("discord"),
                    Utf8("item-status"),
                    Utf8("--type"),
                    values[0],
                    Utf8("--id"),
                    values[1],
                    Utf8("--repo"),
                    values[2],
                    Utf8("--reason"),
                    values[3],
                ],
                []
            ),
            "serialize_item_status_log" => ([Utf8("discord"), Utf8("item-status-log")], HereString(Lines(values))),
            "_build_no_work_item_breakdown" => (
                [
                    Utf8("discord"),
                    Utf8("no-work-breakdown"),
                    Utf8("--default-repo"),
                    PrintfEscapes.Decode(parity.RepoFull ?? string.Empty),
                    Utf8("--length-unit"),
                    StringComparer.Ordinal.Equals(x: parity.Locale, y: "C") ? Utf8("bytes") : Utf8("characters"),
                ],
                HereString(values[0])
            ),
            "discord_text_slice" => (
                [Utf8("discord"), Utf8("slice"), Utf8("--max-length"), values[0]],
                HereString(values[1])
            ),
            "discord_item_field" => (
                [Utf8("discord"), Utf8("item-field"), Utf8("--field"), values[0]],
                HereString(values[1])
            ),
            "truncate_for_display" => (
                [Utf8("discord"), Utf8("truncate"), Utf8("--max-length"), MaxLength(values)],
                HereString(values[0])
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(parity), parity.Function, "Unknown text function"),
        };
    }

    private static byte[] Utf8(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }

    // truncate_for_display's "${2:-900}"
    private static byte[] MaxLength(IReadOnlyList<byte[]> values)
    {
        return values.Count > 1 && values[1].Length > 0 ? values[1] : Utf8("900");
    }

    // printf -v entries '%s\n' "$@"
    private static byte[] Lines(IReadOnlyList<byte[]> values)
    {
        return [.. values.SelectMany(value => value.Append((byte)'\n'))];
    }

    // <<< "${value}": the value and one newline
    private static byte[] HereString(byte[] value)
    {
        return [.. value, (byte)'\n'];
    }
}
