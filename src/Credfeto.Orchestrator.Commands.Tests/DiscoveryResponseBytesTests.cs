using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Fingerprints;
using Credfeto.Orchestrator.GitHub;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// The board and GitHub response reads given bytes that are not UTF-8 (#252, slice 72 of ~95): the jq reads print U+FFFD
// exactly where and as often as jq 1.8.2 does (the answers below were recorded from jq 1.8.2), and the reads of gh's
// --jq output refuse such a response, which gh itself fails on, while answering one that holds U+FFFD as a character
public sealed class DiscoveryResponseBytesTests : TestBase
{
    private const string OPTION_ID = "f75ad846";
    private const string REPLACEMENT = "�";

    // The bytes put in a repository name, and the text jq 1.8.2 printed for them
    [Theory]
    [InlineData("c0af", REPLACEMENT + REPLACEMENT)]
    [InlineData("eda080", REPLACEMENT)]
    [InlineData("f4908080", REPLACEMENT)]
    [InlineData("e080af", REPLACEMENT)]
    [InlineData("8080", REPLACEMENT + REPLACEMENT)]
    [InlineData("f888808080", REPLACEMENT + REPLACEMENT + REPLACEMENT + REPLACEMENT + REPLACEMENT)]
    [InlineData("e282", REPLACEMENT)]
    [InlineData("f09f98", REPLACEMENT)]
    [InlineData("fffe", REPLACEMENT + REPLACEMENT)]
    [InlineData("e282e282ac", REPLACEMENT + "€")]
    [InlineData("c3", REPLACEMENT)]
    [InlineData("efbfbd", REPLACEMENT)]
    public async Task TheApprovedItemsReadBytesAsJqDoesAsync(string sequence, string printed)
    {
        byte[] page = Concat(
            "{\"data\":{\"node\":{\"items\":{\"pageInfo\":{\"endCursor\":null,\"hasNextPage\":false},\"nodes\":"
                + "[{\"content\":{\"number\":7,\"repository\":{\"nameWithOwner\":\"o/r",
            Convert.FromHexString(sequence),
            "x\"}},\"fieldValues\":{\"nodes\":[{\"optionId\":\"" + OPTION_ID + "\"}]}}]}}}}"
        );

        Result result = await this.RunAsync(
            args: ["discovery", "board-approved-items", "--option-id", OPTION_ID],
            stdin: page
        );

        Assert.Equal(expected: 0, actual: result.ExitCode);
        Assert.Equal(expected: "false\nfalse\no/r" + printed + "x/7\n", actual: result.Output);
    }

    [Theory]
    [InlineData("board-response-field", "--field", "node-id")]
    [InlineData("github-response-field", "--field", "allow-auto-merge")]
    [InlineData("github-response-field", "--field", "issue-texts")]
    public async Task AGhReadRefusesAResponseThatIsNotUtf8Async(string read, string option, string value)
    {
        byte[] response = Concat(
            "{\"node_id\":\"I_x\",\"allow_auto_merge\":true,\"body\":\"a",
            [0xE2, 0x82],
            "\",\"comments\":[]}"
        );

        Result result = await this.RunAsync(args: ["discovery", read, option, value], stdin: response);

        Assert.Equal(expected: ExitCodes.Unparseable, actual: result.ExitCode);
        Assert.Equal(expected: string.Empty, actual: result.Output);
    }

    [Theory]
    [InlineData("board-setup-issue")]
    [InlineData("issue-number-by-title")]
    public async Task AnIssueListReadRefusesAListThatIsNotUtf8Async(string read)
    {
        byte[] issues = Concat("[{\"number\":4,\"title\":\"T", [0xFF], "\"},{\"number\":5,\"title\":\"T\"}]");

        Result result = await this.RunAsync(args: ["discovery", read, "--title", "T"], stdin: issues);

        Assert.Equal(expected: ExitCodes.Unparseable, actual: result.ExitCode);
    }

    [Fact]
    public async Task AGhReadAnswersAResponseHoldingTheReplacementCharacterAsync()
    {
        byte[] response = Encoding.UTF8.GetBytes("{\"node_id\":\"I_x\",\"body\":\"broken " + REPLACEMENT + " log\"}");

        Result result = await this.RunAsync(
            args: ["discovery", "board-response-field", "--field", "node-id"],
            stdin: response
        );

        Assert.Equal(expected: 0, actual: result.ExitCode);
        Assert.Equal(expected: "I_x\n", actual: result.Output);
    }

    [Fact]
    public async Task TheCollaboratorLookupReadsBytesAsJqDoesAsync()
    {
        // jq -r '.[]' prints the overlong form as two U+FFFD
        byte[] logins = Concat("[\"a", [0xC0, 0xAF], "b\"]");

        Result result = await this.RunAsync(args: ["discovery", "board-collaborator-lookup"], stdin: logins);

        Assert.Equal(expected: 0, actual: result.ExitCode);
        Assert.Equal(
            expected: "1\nquery{u0:user(login:\"a" + REPLACEMENT + REPLACEMENT + "b\"){id}}\n",
            actual: result.Output
        );
    }

    private static byte[] Concat(string before, byte[] bytes, string after)
    {
        byte[] start = Encoding.UTF8.GetBytes(before);
        byte[] end = Encoding.UTF8.GetBytes(after);
        byte[] all = new byte[start.Length + bytes.Length + end.Length];
        start.CopyTo(array: all, index: 0);
        bytes.CopyTo(array: all, index: start.Length);
        end.CopyTo(array: all, index: start.Length + bytes.Length);

        return all;
    }

    private async Task<Result> RunAsync(string[] args, byte[] stdin)
    {
        GitHubReader github = new(new ScriptedMcpToolCaller(failures: int.MaxValue, result: string.Empty));
        CommandRunner runner = new(
            fingerprints: new FingerprintCalculator(),
            files: new FakeFileContentReader(),
            github: github,
            discovery: DiscoveryFakes.NotExpected(github)
        );
        using MemoryStream input = new(stdin);
        await using StringWriter output = new();
        await using StringWriter error = new();

        int exitCode = await runner.RunAsync(
            args: args,
            input: input,
            output: output,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        return new(ExitCode: exitCode, Output: output.ToString(), Error: error.ToString());
    }
}
