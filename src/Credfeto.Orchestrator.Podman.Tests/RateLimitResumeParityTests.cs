using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// Every case of test/fixtures/podman-rate-limit-parity.json, in each of its locales, the message sent as lib/podman
// sends it (a here-string) with the fixture's now and buffer: the tool must print and exit with what the bash worked
// out (the resume time and exit 0, or nothing and exit 1), or refuse the cases marked "refuses".
public sealed class RateLimitResumeParityTests : TestBase
{
    private const string RESOURCE = "podman-rate-limit-parity.json";

    public static async Task<TheoryData<int, string>> CasesAsync()
    {
        TheoryData<int, string> cases = [];
        using JsonDocument document = await EmbeddedFixture.LoadAsync(
            resourceName: RESOURCE,
            cancellationToken: global::System.Threading.CancellationToken.None
        );
        int index = 0;

        foreach (JsonElement item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            cases.Add(p1: index, p2: item.GetProperty("name").GetString() ?? string.Empty);
            index++;
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task TheResumeTimeIsTheOneBashWorkedOutAsync(int index, string name)
    {
        using JsonDocument document = await EmbeddedFixture.LoadAsync(
            resourceName: RESOURCE,
            cancellationToken: this.CancellationToken()
        );
        JsonElement item = document.RootElement.GetProperty("cases")[index];
        string buffer = document.RootElement.GetProperty("buffer").GetInt64().ToString(CultureInfo.InvariantCulture);
        string now = item.GetProperty("now").GetInt64().ToString(CultureInfo.InvariantCulture);
        byte[] input = [.. PrintfEscapes.Decode(item.GetProperty("text").GetString() ?? string.Empty), (byte)'\n'];
        bool refuses = StringComparer.Ordinal.Equals(x: item.GetProperty("tool").GetString(), y: "refuses");

        foreach (JsonElement locale in item.GetProperty("locales").EnumerateArray())
        {
            PodmanTextCommand command = Command(locale: locale.GetString() ?? string.Empty, now: now, buffer: buffer);

            if (refuses)
            {
                Assert.Throws<PodmanRefusedException>(() =>
                    ClaudeTextQueries.Answer(command: command, input: input, environment: NoEnvironment)
                );

                continue;
            }

            PodmanResult result = ClaudeTextQueries.Answer(command: command, input: input, environment: NoEnvironment);

            Assert.Equal(
                expected: Describe(
                    name: name,
                    locale: locale.GetString(),
                    status: item.GetProperty("status").GetInt32(),
                    stdout: PrintfEscapes.Decode(item.GetProperty("stdout").GetString() ?? string.Empty)
                ),
                actual: Describe(
                    name: name,
                    locale: locale.GetString(),
                    status: result.ExitCode,
                    stdout: result.Output.Span
                )
            );
        }
    }

    private static string? NoEnvironment(string name)
    {
        return null;
    }

    private static PodmanTextCommand Command(string locale, string now, string buffer)
    {
        List<string> args =
        [
            "podman",
            "rate-limit-resume",
            "--ctype",
            locale,
            "--collate",
            locale,
            "--now",
            now,
            "--buffer",
            buffer,
        ];

        return PodmanTextCommandParser.Parse(args: args, error: out string error)
            ?? throw new InvalidOperationException("The fixture's arguments do not parse: " + error);
    }

    private static string Describe(string name, string? locale, int status, ReadOnlySpan<byte> stdout)
    {
        string code = status.ToString(CultureInfo.InvariantCulture);

        return $"{name} in {locale}: status {code}, printed {Convert.ToHexString(stdout)}";
    }
}
