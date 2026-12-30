using System.Text;
using Credfeto.Orchestrator.Jq;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The pull-request path's jq programs in this process (slice 131 of 141), each answer what jq 1.8.2 printed for the
// same input (probed on the hosts' jq)
public sealed class RunJqProgramsTests : TestBase
{
    private const string MARKER = "Code review round:";

    // [.comments[]? | select(.body // "" | contains($m))] | length, once a text, whatever jq's exit status
    [Theory]
    [InlineData(
        "{\"comments\":[{\"body\":\"Code review round: 1\"},{\"body\":\"x\"},{\"body\":\"a Code review round: 2\"}]}",
        "2\n"
    )]
    [InlineData("{\"comments\":[]}", "0\n")]
    [InlineData("{\"comments\":null}", "0\n")]
    [InlineData("{}", "0\n")]
    [InlineData("null", "0\n")]
    [InlineData("{\"comments\":5}", "0\n")]
    [InlineData("{\"comments\":\"s\"}", "0\n")]
    [InlineData(
        "{\"comments\":{\"a\":{\"body\":\"Code review round:\"},\"b\":{\"body\":\"Code review round:\"}}}",
        "2\n"
    )]
    [InlineData("{\"comments\":[null,{\"body\":null},{\"body\":false},{}]}", "0\n")]
    [InlineData("{\"comments\":[{\"body\":\"code review round:\"}]}", "0\n")]
    [InlineData("{\"comments\":[{\"body\":\"Code review round:\"}]} {\"comments\":[]}", "1\n0\n")]
    [InlineData("{\"comments\":[{\"body\":\"Code review round:\"}]} nope", "1\n")]
    [InlineData("\uFEFF{\"comments\":[{\"body\":\"Code review round:\"}]}", "1\n")]
    [InlineData("[1]", "")]
    [InlineData("\"x\"", "")]
    [InlineData("5", "")]
    [InlineData("{\"comments\":[{\"body\":5}]}", "")]
    [InlineData("{\"comments\":[{\"body\":[\"Code review round:\"]}]}", "")]
    [InlineData("{\"comments\":[\"Code review round:\"]}", "")]
    [InlineData("{\"comments\":[[1]]}", "")]
    [InlineData("", "")]
    [InlineData("  \n", "")]
    public static void TheCountIsWhatJqPrinted(string source, string printed)
    {
        byte[] output = RunJqPrograms.Count(
            source: Encoding.UTF8.GetBytes(source),
            marker: Encoding.UTF8.GetBytes(MARKER)
        );

        Assert.Equal(expected: printed, actual: Encoding.UTF8.GetString(output));
    }

    // The marker is a substring of the body's text, as jq's contains finds one
    [Fact]
    public static void TheMarkerIsFoundAnywhereInTheBody()
    {
        byte[] source = Encoding.UTF8.GetBytes(
            "{\"comments\":[{\"body\":\"\u00e9 - returning to Development\\u0000\"}]}"
        );

        byte[] output = RunJqPrograms.Count(source: source, marker: " - returning to Development"u8.ToArray());

        Assert.Equal(expected: "1\n", actual: Encoding.UTF8.GetString(output));
    }

    // .headCheckRunsRunning = true, printed compact: a key already there keeps its place, null becomes an object
    [Theory]
    [InlineData("{\"number\":5}", "{\"number\":5,\"headCheckRunsRunning\":true}\n", true)]
    [InlineData("{\"headCheckRunsRunning\":false,\"n\":1.50}", "{\"headCheckRunsRunning\":true,\"n\":1.50}\n", true)]
    [InlineData(" {\"a\" : [ 1 , \"\u00e9\" ] } ", "{\"a\":[1,\"\u00e9\"],\"headCheckRunsRunning\":true}\n", true)]
    [InlineData("null", "{\"headCheckRunsRunning\":true}\n", true)]
    [InlineData("{} {}", "{\"headCheckRunsRunning\":true}\n{\"headCheckRunsRunning\":true}\n", true)]
    [InlineData("", "", true)]
    [InlineData("[1]", "", false)]
    [InlineData("{} [1]", "{\"headCheckRunsRunning\":true}\n", false)]
    [InlineData("[1] {}", "{\"headCheckRunsRunning\":true}\n", true)]
    [InlineData("{} {", "{\"headCheckRunsRunning\":true}\n", false)]
    [InlineData("not json", "", false)]
    public static void TheRunningMarkIsWhatJqPrinted(string json, string printed, bool succeeded)
    {
        (byte[] output, bool ok) = RunJqPrograms.MarkRunning(Encoding.UTF8.GetBytes(json));

        Assert.Equal(expected: printed, actual: Encoding.UTF8.GetString(output));
        Assert.Equal(expected: succeeded, actual: ok);
    }

    // A value nested as deep as jq reads is printed on jq's own stack
    [Fact]
    public static void ADeeplyNestedValueIsPrinted()
    {
        const int depth = 9000;
        string nested = "{\"a\":" + new string(c: '[', count: depth) + new string(c: ']', count: depth) + "}";

        (byte[] output, bool ok) = RunJqPrograms.MarkRunning(Encoding.UTF8.GetBytes(nested));

        Assert.True(condition: ok, userMessage: "marked");
        Assert.Equal(
            expected: nested[..^1] + ",\"headCheckRunsRunning\":true}\n",
            actual: Encoding.UTF8.GetString(output)
        );
    }

    // split("\n") | map(select(length > 0 and . != $creator)) | unique over the raw lines
    [Theory]
    [InlineData("b\na\n\nb\nprpixie\nB\n", "prpixie", "[\"B\",\"a\",\"b\"]")]
    [InlineData("x\n", "", "[\"x\"]")]
    [InlineData("", "prpixie", "[]")]
    [InlineData("\n\n", "prpixie", "[]")]
    [InlineData("a\tb\nc", "c", "[\"a\\tb\"]")]
    public static void TheAppsAreTheSortedUniqueLinesLessTheCreator(string lines, string creator, string apps)
    {
        JqValue value = RunJqPrograms.Apps(
            lines: Encoding.UTF8.GetBytes(lines),
            creator: Encoding.UTF8.GetBytes(creator)
        );

        Assert.Equal(expected: apps, actual: JqFormatter.ToJson(value));
    }

    // A line that is not UTF-8 is taken as jq -R takes it, each bad sequence one U+FFFD
    [Fact]
    public static void ALineThatIsNotUtf8HasAReplacementCharacter()
    {
        JqValue value = RunJqPrograms.Apps(lines: [0xFF, (byte)'z', (byte)'\n'], creator: []);

        Assert.Equal(expected: "[\"\uFFFDz\"]", actual: JqFormatter.ToJson(value));
    }

    // The users program: null when jq would not exit 0
    [Theory]
    [InlineData("[\"a\",\"Bot\",2]", "[\"a\",2]\n")]
    [InlineData("{\"a\":1}", "{\"a\":1}\n")]
    [InlineData("", "")]
    [InlineData("[] []", "[]\n[]\n")]
    [InlineData("[\"BOT\"] [", null)]
    public static void TheUsersAreTheLoginsLessTheApps(string logins, string? users)
    {
        JqValue apps = JqValue.FromArray([JqValue.FromString("bot")]);

        byte[]? output = RunJqPrograms.Users(logins: Encoding.UTF8.GetBytes(logins), apps: apps);

        Assert.Equal(expected: users, actual: output is null ? null : Encoding.UTF8.GetString(output));
    }
}
