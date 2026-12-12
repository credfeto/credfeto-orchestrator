using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// Each read prints what jq 1.8.2 -r '<program>' <file> prints and exits 0 where jq exits 0, 1 where it does not
// (the expected output probed with jq). A string here is the file's bytes and the output's, one character a byte.
public sealed class ClaudeResultQueriesTests : TestBase
{
    private const int DEPTH = 10000;

    [Theory]
    [InlineData("result-text", "{\"result\":\"a\\u0000b\"}", "a\u0000b\n", 0)]
    [InlineData("result-text", "{\"result\":\"a\"} {\"result\":\"b\"}", "a\nb\n", 0)]
    [InlineData("result-text", "[1] {\"result\":\"b\"}", "b\n", 0)]
    [InlineData("result-text", "{\"result\":\"a\"} [1]", "a\n", 1)]
    [InlineData("result-text", "{\"result\":\"a\"} x", "a\n", 1)]
    [InlineData("result-text", "", "", 0)]
    [InlineData("result-text", " \n\t", "", 0)]
    [InlineData("result-text", "null", "\n", 0)]
    [InlineData("result-text", "\"x\"", "", 1)]
    [InlineData("result-text", "[]", "", 1)]
    [InlineData("result-text", "7", "", 1)]
    [InlineData("result-object-check", "1,", "", 1)]
    [InlineData("result-object-check", "1 ,", "false\n", 1)]
    [InlineData("result-object-check", "1]", "", 1)]
    [InlineData("result-object-check", "true}", "", 1)]
    [InlineData("result-object-check", "1:", "", 1)]
    [InlineData("result-object-check", "1[2]", "false\nfalse\n", 0)]
    [InlineData("result-object-check", "1\"x\"", "false\nfalse\n", 0)]
    [InlineData("result-object-check", "\"a\",", "false\n", 1)]
    [InlineData("result-object-check", "[1],", "false\n", 1)]
    [InlineData("result-object-check", "nan}", "", 1)]
    [InlineData("result-text", "\u00EF\u00BB\u00BF{\"result\":\"a\"}", "a\n", 0)]
    [InlineData("result-text", "\u00EF", "", 0)]
    [InlineData("result-text", "\u00EF\u00BB", "", 0)]
    [InlineData("result-text", "\u00EF\u00BB\n", "", 1)]
    [InlineData("result-text", "\u00EF1", "", 1)]
    [InlineData("result-text", "\u00EF\u00BB\u00BF\u00EF\u00BB\u00BF{\"result\":\"a\"}", "", 1)]
    [InlineData("result-text", "{\"result\":\"\u00F0\\n\"}", "\u00EF\u00BF\u00BD\n", 0)]
    [InlineData("result-text", "{\"result\":\"\u00E2\u0082\\u00ac\"}", "\u00EF\u00BF\u00BD\u00C2\u00AC\n", 0)]
    [InlineData("result-text", "{\"result\":\"\\udc00x\"}", "\u00EF\u00BF\u00BDx\n", 0)]
    [InlineData("result-text", "{\"result\":\"\\ud83d\\ude00\"}", "\u00F0\u009F\u0098\u0080\n", 0)]
    [InlineData("result-text", "{\"result\":\"\\ud800\"}", "", 1)]
    [InlineData("result-text", "{\"result\":\"a\tb\"}", "", 1)]
    [InlineData("result-text", "{\"result\":\"\u00FF\u00C3\u00A9\"}", "\u00EF\u00BF\u00BD\u00C3\u00A9\n", 0)]
    [InlineData("result-text", "{\"result\":\"a\"}\u00FF", "a\n", 1)]
    [InlineData("result-text", "{\"result\":\"a\"}1\u00002", "a\n", 1)]
    [InlineData("result-text", "{\"result\":1.0}", "1.0\n", 0)]
    [InlineData("result-text", "{\"result\":1e3}", "1E+3\n", 0)]
    [InlineData("result-text", "{\"result\":nan}", "null\n", 0)]
    [InlineData("result-text", "{\"result\":nAn}", "null\n", 0)]
    [InlineData("result-text", "{\"result\":-nan0}", "null\n", 0)]
    [InlineData("result-text", "{\"result\":1e1000}", "1E+1000\n", 0)]
    [InlineData("result-text", "{\"result\":-Infinity}", "-1.7976931348623157e+308\n", 0)]
    [InlineData("result-text", "{\"result\":-0}", "-0\n", 0)]
    [InlineData("result-text", "{\"result\":0.10}", "0.10\n", 0)]
    [InlineData("result-text", "{\"result\":01}", "1\n", 0)]
    [InlineData("result-text", "{\"result\":+1}", "1\n", 0)]
    [InlineData("result-text", "{\"result\":.5}", "0.5\n", 0)]
    [InlineData("result-text", "{\"result\":1.}", "1\n", 0)]
    [InlineData("result-text", "{\"result\":12345678901234567890}", "12345678901234567890\n", 0)]
    [InlineData("result-text", "{\"result\":1e1000000000}", "1.7976931348623157e+308\n", 0)]
    [InlineData(
        "result-text",
        "{\"result\":{\"a\":[1,{},[]],\"b\":null}}",
        "{\n  \"a\": [\n    1,\n    {},\n    []\n  ],\n  \"b\": null\n}\n",
        0
    )]
    [InlineData("result-text", "{\"result\":false}", "\n", 0)]
    [InlineData("result-error-text", "{\"result\":false}", "Unknown error\n", 0)]
    [InlineData("result-terminal-reason", "{\"terminal_reason\":\"max_turns\"}", "max_turns\n", 0)]
    [InlineData("result-api-error-status", "{\"api_error_status\":429.0}", "429.0\n", 0)]
    [InlineData("result-is-error", "{\"is_error\":0}", "0\n", 0)]
    [InlineData("result-is-error", "{}", "false\n", 0)]
    [InlineData("result-type-check", "{\"type\":\"result\"}", "true\n", 0)]
    [InlineData("result-type-check", "{\"type\":[\"result\"]}", "false\n", 0)]
    [InlineData("result-type-check", "[]", "", 1)]
    [InlineData("result-object-check", "{\"is_error\":null}", "true\n", 0)]
    [InlineData("result-object-check", "[]", "false\n", 0)]
    [InlineData("denials-summary", "[]", "", 1)]
    [InlineData("denials-summary", "null", "", 0)]
    [InlineData(
        "denials-summary",
        "{\"permission_denials\":[{\"tool_name\":\"X\",\"tool_input\":{\"n\":1.50,\"e\":1e3,\"z\":nan}}]}",
        "- X: {\"n\":1.50,\"e\":1E+3,\"z\":null}\n",
        0
    )]
    [InlineData(
        "denials-summary",
        "{\"permission_denials\":[{\"tool_name\":7,\"tool_input\":{\"command\":\"a\\u0000b\\r\\nc\"}},\"s\",[1E2]]}",
        "- 7: a\u0000b c\n- malformed-denial-entry: {\"raw\":\"s\"}\n- malformed-denial-entry: {\"raw\":[1E+2]}\n",
        0
    )]
    [InlineData(
        "denials-summary",
        "{\"permission_denials\":[{\"tool_input\":{\"file_path\":-0.0}}]} "
            + "{\"permission_denials\":[{\"tool_name\":\"B\"}]} 1",
        "- unknown: -0.0\n- B: {}\n",
        1
    )]
    [InlineData(
        "denied-command-names",
        "{\"permission_denials\":[{\"tool_name\":\"Bash\","
            + "\"tool_input\":{\"command\":\"env -u X FOO=1 /usr/bin/git x\"}},{\"tool_name\":1e3}]}",
        "1E+3,git\n",
        0
    )]
    [InlineData("denied-command-names", "\"x\"", "", 1)]
    [InlineData("denied-command-names", "{\"permission_denials\":[]} 1,", "\n", 1)]
    public async Task EachReadAnswersAsJqDoesAsync(string query, string content, string expected, int status)
    {
        PodmanResult result = await this.ReadAsync(query: query, content: Encoding.Latin1.GetBytes(content));

        Assert.Equal(
            expected: (status, expected),
            actual: (result.ExitCode, Encoding.Latin1.GetString(result.Output.Span))
        );
    }

    [Fact]
    public async Task AMissingFileFailsWithNothingPrintedAsync()
    {
        using ResultFiles files = new();

        PodmanResult result = await new ClaudeResultQueries().DenialsSummaryAsync(
            resultFile: Path.Combine(path1: files.Directory, path2: "missing.json"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: (1, 0), actual: (result.ExitCode, result.Output.Length));
    }

    [Fact]
    public async Task ADirectoryFailsWithNothingPrintedAsync()
    {
        using ResultFiles files = new();

        PodmanResult result = await new ClaudeResultQueries().DeniedCommandNamesAsync(
            resultFile: files.Directory,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: (1, 0), actual: (result.ExitCode, result.Output.Length));
    }

    [Theory]
    [InlineData("result\uFFFD.json")]
    [InlineData("result\0.json")]
    public async Task ANameThatIsNotUtf8IsRefusedAsync(string name)
    {
        using ResultFiles files = new();

        PodmanRefusedException refused = await Assert.ThrowsAsync<PodmanRefusedException>(() =>
            new ClaudeResultQueries()
                .DeniedCommandNamesAsync(
                    resultFile: Path.Combine(path1: files.Directory, path2: name),
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "the result file name is not valid UTF-8, so the tool cannot open the file bash would",
            actual: refused.Message
        );
    }

    [Fact]
    public async Task TheAnswerIsUtf8Async()
    {
        PodmanResult result = await this.ReadAsync(
            query: "denials-summary",
            content: Encoding.UTF8.GetBytes("""{"permission_denials":[{"tool_name":"Réad","tool_input":"x"}]}""")
        );

        Assert.Equal(expected: 0, actual: result.ExitCode);
        Assert.Equal(expected: "2D2052C3A961643A20780A", actual: Convert.ToHexString(result.Output.Span));
    }

    [Theory]
    [InlineData(DEPTH, 0)]
    [InlineData(DEPTH + 1, 1)]
    public async Task ATopLevelValueNestsAtMostTenThousandDeepAsync(int depth, int status)
    {
        PodmanResult result = await this.ReadAsync(
            query: "result-object-check",
            content: Encoding.ASCII.GetBytes(new string(c: '[', count: depth) + new string(c: ']', count: depth))
        );

        Assert.Equal(
            expected: (status, status == 0 ? "false\n" : string.Empty),
            actual: (result.ExitCode, Encoding.ASCII.GetString(result.Output.Span))
        );
    }

    [Fact]
    public async Task ADeepResultPrintsAsIndentedJsonAsync()
    {
        // Indented, arrays n deep print 2n² characters, so this stays well short of the 10000 levels jq reads
        const int arrays = 2000;
        PodmanResult result = await this.ReadAsync(
            query: "result-text",
            content: Encoding.ASCII.GetBytes(
                "{\"result\":" + new string(c: '[', count: arrays) + new string(c: ']', count: arrays) + "}"
            )
        );

        Assert.Equal(expected: 0, actual: result.ExitCode);
        Assert.Equal(expected: IndentedArrays(arrays), actual: Encoding.ASCII.GetString(result.Output.Span));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ADenialInputTenThousandLevelsDeepIsCutAsTextAsync(int extra)
    {
        // The result, its permission_denials, the entry, its tool_input and the key a take seven of the levels
        int arrays = DEPTH - 7 + extra;
        PodmanResult result = await this.ReadAsync(
            query: "denials-summary",
            content: Encoding.ASCII.GetBytes(
                "{\"permission_denials\":[{\"tool_name\":\"X\",\"tool_input\":{\"a\":"
                    + new string(c: '[', count: arrays)
                    + new string(c: ']', count: arrays)
                    + "}}]}"
            )
        );
        // tostring cut to 200 code points
        string expected =
            extra == 0 ? "- X: {\"a\":" + new string(c: '[', count: 195) + "...(truncated)\n" : string.Empty;

        Assert.Equal(
            expected: (extra, expected),
            actual: (result.ExitCode, Encoding.ASCII.GetString(result.Output.Span))
        );
    }

    // jq's indented form of arrays nested count deep, the innermost empty
    private static string IndentedArrays(int count)
    {
        StringBuilder text = new();

        for (int level = 0; level < count - 1; level++)
        {
            text.Append(value: ' ', repeatCount: level * 2).Append("[\n");
        }

        text.Append(value: ' ', repeatCount: (count - 1) * 2).Append("[]\n");

        for (int level = count - 2; level >= 0; level--)
        {
            text.Append(value: ' ', repeatCount: level * 2).Append("]\n");
        }

        return text.ToString();
    }

    private static PodmanQuery SessionRead(string query, string resultFile)
    {
        PodmanCommand command = PodmanCommandParser.Parse(
            args: ["podman", query, "--result", resultFile],
            error: out string problem
        ) ?? throw new InvalidOperationException(problem);

        return command.Query;
    }

    private async Task<PodmanResult> ReadAsync(string query, byte[] content)
    {
        using ResultFiles files = new();
        string resultFile = await files.WriteAsync(content: content, cancellationToken: this.CancellationToken());
        ClaudeResultQueries queries = new();

        return query switch
        {
            "denials-summary" => await queries.DenialsSummaryAsync(
                resultFile: resultFile,
                cancellationToken: this.CancellationToken()
            ),
            "denied-command-names" => await queries.DeniedCommandNamesAsync(
                resultFile: resultFile,
                cancellationToken: this.CancellationToken()
            ),
            _ => await queries.SessionReadAsync(
                query: SessionRead(query: query, resultFile: resultFile),
                resultFile: resultFile,
                cancellationToken: this.CancellationToken()
            ),
        };
    }
}
