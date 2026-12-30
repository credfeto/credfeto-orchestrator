using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Discovery;
using Credfeto.Orchestrator.Fingerprints;
using Credfeto.Orchestrator.GitHub;
using Credfeto.Orchestrator.Jq;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// Runs the tool on every case of test/fixtures/discovery-parity.json and maps its exit code as the lib/github and
// lib/github-health switch branches do, so the status compared is the shell function's return code
public sealed class DiscoveryParityTests : TestBase
{
    private const string STATUS_URL = "https://status.example/api/v2/summary.json";

    public static Task<TheoryData<int, string>> GitHubHealthCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.GitHubHealth);
    }

    public static Task<TheoryData<int, string>> PriorityCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.Priorities);
    }

    public static Task<TheoryData<int, string>> TrustedLoginsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.TrustedLogins);
    }

    public static Task<TheoryData<int, string>> ItemGatesCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.ItemGates);
    }

    [Theory]
    [MemberData(nameof(ItemGatesCasesAsync))]
    public async Task TheItemGatesMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.ItemGates,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        Result result = await this.RunAsync(
            urls: new(),
            mcp: Unused(),
            args:
            [
                "discovery",
                "item-gates",
                "--skip-repos",
                DiscoveryParityFixture.Text(element: parity, name: "skipRepos"),
            ],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "items")
        );

        if (StringComparer.Ordinal.Equals(x: DiscoveryParityFixture.Text(element: parity, name: "tool"), y: "fails"))
        {
            // jq failed on it, so the read fails and the shell skips what it cannot tell (slice 73 of ~98)
            Assert.Equal(
                expected: name + ": 3",
                actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
            );
            Assert.Equal(expected: string.Empty, actual: result.Output);

            return;
        }

        List<string> expected = [];
        List<string> ignored =
        [
            .. parity.GetProperty("ignored").EnumerateArray().Select(entry => entry.GetString() ?? string.Empty),
        ];
        expected.Add(ignored.Count.ToString(CultureInfo.InvariantCulture));
        expected.AddRange(ignored);
        expected.AddRange(
            parity.GetProperty("gates").EnumerateArray().Select(gate => gate.GetString() ?? string.Empty)
        );

        Assert.Equal(
            expected: name + ": 0",
            actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        Assert.Equal(
            expected: name + ": " + string.Concat(expected.Select(entry => entry + "\0")),
            actual: name + ": " + result.Output
        );
    }

    public static Task<TheoryData<int, string>> StandOffCandidatesCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.StandOffCandidates);
    }

    [Theory]
    [MemberData(nameof(StandOffCandidatesCasesAsync))]
    public async Task TheStandOffCandidatesMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.StandOffCandidates,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        Result result = await this.RunAsync(
            urls: new(),
            mcp: Unused(),
            args:
            [
                "discovery",
                "standoff-candidates",
                "--issue",
                DiscoveryParityFixture.Text(element: parity, name: "issue"),
                "--trusted",
                DiscoveryParityFixture.Text(element: parity, name: "trusted"),
                "--me",
                DiscoveryParityFixture.Text(element: parity, name: "me"),
                "--creator",
                DiscoveryParityFixture.Text(element: parity, name: "creator"),
            ],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "prs")
        );

        if (StringComparer.Ordinal.Equals(x: DiscoveryParityFixture.Text(element: parity, name: "tool"), y: "fails"))
        {
            // jq failed on it, so the read fails and the shell skips what it cannot tell (slice 73 of ~98)
            Assert.Equal(
                expected: name + ": 3",
                actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
            );
            Assert.Equal(expected: string.Empty, actual: result.Output);

            return;
        }

        string expected = string.Join(
            separator: '\n',
            values: parity
                .GetProperty("candidates")
                .EnumerateArray()
                .Select(candidate => candidate.GetString() ?? string.Empty)
        );

        Assert.Equal(
            expected: name + ": 0",
            actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        Assert.Equal(expected: name + ": " + expected, actual: name + ": " + result.Output);
    }

    public static Task<TheoryData<int, string>> QueuedItemsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.QueuedItems);
    }

    [Theory]
    [MemberData(nameof(QueuedItemsCasesAsync))]
    public async Task TheQueuedItemsMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.QueuedItems,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        Result result = await this.RunAsync(
            urls: new(),
            mcp: Unused(),
            args: ["discovery", "queued-items", "--repo", DiscoveryParityFixture.Text(element: parity, name: "repo")],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "items")
        );

        if (StringComparer.Ordinal.Equals(x: DiscoveryParityFixture.Text(element: parity, name: "tool"), y: "fails"))
        {
            // jq failed on it, so the read fails and the shell skips what it cannot tell (slice 73 of ~98)
            Assert.Equal(
                expected: name + ": 3",
                actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
            );
            Assert.Equal(expected: string.Empty, actual: result.Output);

            return;
        }

        string expected = string.Join(
            separator: '\n',
            values: parity.GetProperty("lines").EnumerateArray().Select(line => line.GetString() ?? string.Empty)
        );

        Assert.Equal(
            expected: name + ": 0",
            actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        Assert.Equal(expected: name + ": " + expected, actual: name + ": " + result.Output);
    }

    public static Task<TheoryData<int, string>> BoardApprovedPagesCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.BoardApprovedPages);
    }

    [Theory]
    [MemberData(nameof(BoardApprovedPagesCasesAsync))]
    public async Task TheBoardApprovedItemsMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.BoardApprovedPages,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        await this.AssertBoardReadAsync(
            name: name,
            parity: parity,
            args:
            [
                "discovery",
                "board-approved-items",
                "--option-id",
                DiscoveryParityFixture.Text(element: parity, name: "optionId"),
            ],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "page"),
            expected: GoldenLines(parity)
        );
    }

    public static Task<TheoryData<int, string>> BoardStatusPagesCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.BoardStatusPages);
    }

    [Theory]
    [MemberData(nameof(BoardStatusPagesCasesAsync))]
    public async Task TheBoardItemStatusesMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.BoardStatusPages,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        await this.AssertBoardReadAsync(
            name: name,
            parity: parity,
            args: ["discovery", "board-item-statuses"],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "page"),
            expected: GoldenLines(parity)
        );
    }

    public static Task<TheoryData<int, string>> BoardItemCardsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.BoardItemCards);
    }

    [Theory]
    [MemberData(nameof(BoardItemCardsCasesAsync))]
    public async Task TheBoardItemCardMatchesTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.BoardItemCards,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        await this.AssertBoardReadAsync(
            name: name,
            parity: parity,
            args:
            [
                "discovery",
                "board-item-card",
                "--project-id",
                DiscoveryParityFixture.Text(element: parity, name: "projectId"),
            ],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "response"),
            expected: DiscoveryParityFixture.Text(element: parity, name: "presence")
                + "\n"
                + DiscoveryParityFixture.Text(element: parity, name: "optionId")
                + "\n"
        );
    }

    public static Task<TheoryData<int, string>> BoardResponseFieldsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.BoardResponseFields);
    }

    [Theory]
    [MemberData(nameof(BoardResponseFieldsCasesAsync))]
    public async Task TheBoardResponseFieldMatchesGhsJqFilterAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.BoardResponseFields,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        await this.AssertBoardReadAsync(
            name: name,
            parity: parity,
            args:
            [
                "discovery",
                "board-response-field",
                "--field",
                DiscoveryParityFixture.Text(element: parity, name: "field"),
            ],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "response"),
            expected: DiscoveryParityFixture.Text(element: parity, name: "output")
        );
    }

    public static Task<TheoryData<int, string>> GitHubResponseFieldsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.GitHubResponseFields);
    }

    [Theory]
    [MemberData(nameof(GitHubResponseFieldsCasesAsync))]
    public async Task TheGitHubResponseFieldMatchesGhsJqFilterAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.GitHubResponseFields,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        await this.AssertBoardReadAsync(
            name: name,
            parity: parity,
            args:
            [
                "discovery",
                "github-response-field",
                "--field",
                DiscoveryParityFixture.Text(element: parity, name: "field"),
            ],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "response"),
            expected: DiscoveryParityFixture.Text(element: parity, name: "output")
        );
    }

    public static Task<TheoryData<int, string>> GitHubResponseNamesCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.GitHubResponseNames);
    }

    [Theory]
    [MemberData(nameof(GitHubResponseNamesCasesAsync))]
    public async Task TheGitHubResponseNamesMatchGhsJqFilterAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.GitHubResponseNames,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        await this.AssertBoardReadAsync(
            name: name,
            parity: parity,
            args:
            [
                "discovery",
                "github-response-names",
                "--field",
                DiscoveryParityFixture.Text(element: parity, name: "field"),
            ],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "response"),
            expected: DiscoveryParityFixture.Text(element: parity, name: "output")
        );
    }

    public static Task<TheoryData<int, string>> FeedResponseFieldsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.FeedResponseFields);
    }

    [Theory]
    [MemberData(nameof(FeedResponseFieldsCasesAsync))]
    public async Task TheFeedResponseFieldMatchesTheSelfInstallsJqFilterAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.FeedResponseFields,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        await this.AssertBoardReadAsync(
            name: name,
            parity: parity,
            args:
            [
                "discovery",
                "feed-response-field",
                "--field",
                DiscoveryParityFixture.Text(element: parity, name: "field"),
            ],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "response"),
            expected: DiscoveryParityFixture.Text(element: parity, name: "output")
        );
    }

    public static Task<TheoryData<int, string>> ProjectStatusFieldsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.ProjectStatusFields);
    }

    [Theory]
    [MemberData(nameof(ProjectStatusFieldsCasesAsync))]
    public async Task TheProjectStatusFieldMatchesTheRecordedJqAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.ProjectStatusFields,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        string input = RoundTrip(DiscoveryParityFixture.Text(element: parity, name: "input"));
        string? answer = ProjectStatusFields.Field(
            json: input,
            field: DiscoveryParityFixture.Text(element: parity, name: "field"),
            problem: out _
        );

        AssertDirectRead(
            name: name,
            parity: parity,
            answer: answer,
            expected: DiscoveryParityFixture.Text(element: parity, name: "output")
        );
    }

    public static Task<TheoryData<int, string>> ProjectStatusConversionCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.ProjectStatusConversion);
    }

    [Theory]
    [MemberData(nameof(ProjectStatusConversionCasesAsync))]
    public async Task TheProjectStatusConversionMatchesTheRecordedJqAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.ProjectStatusConversion,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        string input = RoundTrip(DiscoveryParityFixture.Text(element: parity, name: "input"));
        string? answer = ProjectStatusConversion.Field(
            input: input,
            field: DiscoveryParityFixture.Text(element: parity, name: "field"),
            problem: out _
        );

        AssertDirectRead(
            name: name,
            parity: parity,
            answer: answer,
            expected: DiscoveryParityFixture.Text(element: parity, name: "output")
        );
    }

    public static Task<TheoryData<int, string>> BoardSetupIssuesCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.BoardSetupIssues);
    }

    [Theory]
    [MemberData(nameof(BoardSetupIssuesCasesAsync))]
    public async Task TheBoardSetupIssueMatchesGhsJqFilterAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.BoardSetupIssues,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        await this.AssertBoardReadAsync(
            name: name,
            parity: parity,
            args:
            [
                "discovery",
                "board-setup-issue",
                "--title",
                DiscoveryParityFixture.Text(element: parity, name: "title"),
            ],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "issues"),
            expected: DiscoveryParityFixture.Text(element: parity, name: "output")
        );
    }

    public static Task<TheoryData<int, string>> BoardCollaboratorLookupsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.BoardCollaboratorLookups);
    }

    [Theory]
    [MemberData(nameof(BoardCollaboratorLookupsCasesAsync))]
    public async Task TheBoardCollaboratorLookupMatchesTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.BoardCollaboratorLookups,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        await this.AssertBoardReadAsync(
            name: name,
            parity: parity,
            args: ["discovery", "board-collaborator-lookup"],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "trusted"),
            expected: DiscoveryParityFixture.Text(element: parity, name: "output")
        );
    }

    public static Task<TheoryData<int, string>> BoardCollaboratorInvitesCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.BoardCollaboratorInvites);
    }

    [Theory]
    [MemberData(nameof(BoardCollaboratorInvitesCasesAsync))]
    public async Task TheBoardCollaboratorInviteMatchesTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.BoardCollaboratorInvites,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        await this.AssertBoardReadAsync(
            name: name,
            parity: parity,
            args:
            [
                "discovery",
                "board-collaborator-invite",
                "--project-id",
                DiscoveryParityFixture.Text(element: parity, name: "projectId"),
                "--count",
                parity.GetProperty("count").GetInt32().ToString(CultureInfo.InvariantCulture),
            ],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "lookup"),
            expected: DiscoveryParityFixture.Text(element: parity, name: "output")
        );
    }

    // What the jq read printed, each line ended by a newline
    private static string GoldenLines(JsonElement parity)
    {
        return string.Concat(
            DiscoveryParityFixture.Texts(parity.GetProperty("lines")).Select(static line => line + "\n")
        );
    }

    // A case marked "refuses" must exit 3 with nothing printed, which the shell takes as a failed read (slice 72 of
    // ~95: no jq fallback); any other must print exactly what jq's read gives
    // The tick reads the board in-process (TickWorkflowBoard), so the board reads are checked on the reader itself;
    // the input goes through UTF-8 as a stdin read did
    private static string RoundTrip(string text)
    {
        return Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text));
    }

    // answers: jq's output; fails (jq exits non-zero) and refuses (the input cannot arrive intact): no answer
    private static void AssertDirectRead(string name, JsonElement parity, string? answer, string expected)
    {
        string tool = DiscoveryParityFixture.Text(element: parity, name: "tool");
        bool answers = StringComparer.Ordinal.Equals(x: tool, y: "answers");

        Assert.True(
            answers
                || StringComparer.Ordinal.Equals(x: tool, y: "fails")
                || StringComparer.Ordinal.Equals(x: tool, y: "refuses"),
            userMessage: name + ": the label is answers, fails or refuses, not " + tool
        );
        Assert.Equal(
            expected: name + ": " + (answers ? expected : "(none)"),
            actual: name + ": " + (answer ?? "(none)")
        );
    }

    private async Task AssertBoardReadAsync(
        string name,
        JsonElement parity,
        IReadOnlyList<string> args,
        string stdin,
        string expected
    )
    {
        Result result = await this.RunRawAsync(urls: new(), mcp: Unused(), args: args, stdin: stdin);
        string tool = DiscoveryParityFixture.Text(element: parity, name: "tool");
        bool answers = StringComparer.Ordinal.Equals(x: tool, y: "answers");

        // answers: jq's output, exit 0; fails (jq exits non-zero) and refuses (the input cannot arrive intact): exit 3
        // with nothing printed
        Assert.True(
            answers
                || StringComparer.Ordinal.Equals(x: tool, y: "fails")
                || StringComparer.Ordinal.Equals(x: tool, y: "refuses"),
            userMessage: name + ": the label is answers, fails or refuses, not " + tool
        );
        Assert.Equal(
            expected: name + ": " + (answers ? "0" : "3"),
            actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        Assert.Equal(expected: name + ": " + (answers ? expected : string.Empty), actual: name + ": " + result.Output);
    }

    public static Task<TheoryData<int, string>> WorkListCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.WorkList);
    }

    [Theory]
    [MemberData(nameof(WorkListCasesAsync))]
    public async Task TheWorkListMatchesTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.WorkList,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        string owner = DiscoveryParityFixture.Text(element: parity, name: "owner");
        List<string> args = ["discovery", "work-list"];

        if (owner.Length != 0)
        {
            args.AddRange(["--owner", owner]);
        }

        Result result = await this.RunAsync(
            urls: new(),
            mcp: Unused(),
            args: args,
            stdin: DiscoveryParityFixture.Text(element: parity, name: "items")
        );

        if (StringComparer.Ordinal.Equals(x: DiscoveryParityFixture.Text(element: parity, name: "tool"), y: "fails"))
        {
            // jq failed on it, so the read fails and the shell skips what it cannot tell (slice 73 of ~98)
            Assert.Equal(
                expected: name + ": 3",
                actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
            );
            Assert.Equal(expected: string.Empty, actual: result.Output);

            return;
        }

        // the runner drops the trailing newline, as the shell's command substitution does
        string expected = DiscoveryParityFixture.Text(element: parity, name: "count");

        if (owner.Length != 0)
        {
            expected += "\n" + DiscoveryParityFixture.Text(element: parity, name: "list");
        }

        Assert.Equal(
            expected: name + ": 0",
            actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        Assert.Equal(expected: name + ": " + expected, actual: name + ": " + result.Output);
    }

    public static Task<TheoryData<int, string>> WorkItemsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.WorkItems);
    }

    [Theory]
    [MemberData(nameof(WorkItemsCasesAsync))]
    public async Task TheWorkItemFieldsMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.WorkItems,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        Result result = await this.RunAsync(
            urls: new(),
            mcp: Unused(),
            args: ["discovery", "work-items"],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "items")
        );

        if (StringComparer.Ordinal.Equals(x: DiscoveryParityFixture.Text(element: parity, name: "tool"), y: "fails"))
        {
            // jq failed on it, so the read fails and the shell skips what it cannot tell (slice 73 of ~98)
            Assert.Equal(
                expected: name + ": 3",
                actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
            );
            Assert.Equal(expected: string.Empty, actual: result.Output);

            return;
        }

        Assert.Equal(
            expected: name + ": 0",
            actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        string[] fields = result.Output.Split('\0');
        Assert.Equal(expected: string.Empty, actual: fields[^1]);
        Assert.Equal(expected: DiscoveryParityFixture.Texts(parity.GetProperty("fields")), actual: fields[..^1]);
    }

    public static Task<TheoryData<int, string>> PrFieldsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.PrFields);
    }

    [Theory]
    [MemberData(nameof(PrFieldsCasesAsync))]
    public async Task ThePullRequestFieldsMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.PrFields,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        Result result = await this.RunAsync(
            urls: new(),
            mcp: Unused(),
            args: ["discovery", "pr-fields"],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "pr")
        );

        if (StringComparer.Ordinal.Equals(x: DiscoveryParityFixture.Text(element: parity, name: "tool"), y: "fails"))
        {
            // jq fails on it, so read_pr_fields fails and the loop skips the item
            Assert.Equal(
                expected: name + ": 3",
                actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
            );
            Assert.Equal(expected: string.Empty, actual: result.Output);

            return;
        }

        Assert.Equal(
            expected: name + ": 0",
            actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        string[] fields = result.Output.Split('\0');
        Assert.Equal(expected: string.Empty, actual: fields[^1]);

        // the ten fields, then the Blocked answer the blockedLabel cases check, then the auto-merge, review and base
        // branch answers the prMergeFields cases check
        Assert.Equal(
            expected: name + ": 20",
            actual: name + ": " + (fields.Length - 1).ToString(CultureInfo.InvariantCulture)
        );
        Assert.Equal(expected: DiscoveryParityFixture.Texts(parity.GetProperty("fields")), actual: fields[..10]);
    }

    public static Task<TheoryData<int, string>> PrAssignmentCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.PrAssignment);
    }

    [Theory]
    [MemberData(nameof(PrAssignmentCasesAsync))]
    public async Task ThePullRequestAssigneeAnswerMatchesTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.PrAssignment,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        Result result = await this.RunAsync(
            urls: new(),
            mcp: Unused(),
            args: ["discovery", "pr-fields-for", "--me", DiscoveryParityFixture.Text(element: parity, name: "me")],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "pr")
        );

        if (StringComparer.Ordinal.Equals(x: DiscoveryParityFixture.Text(element: parity, name: "tool"), y: "fails"))
        {
            // jq fails on it, so read_pr_fields fails and the loop skips the item
            Assert.Equal(
                expected: name + ": 3",
                actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
            );
            Assert.Equal(expected: string.Empty, actual: result.Output);

            return;
        }

        Assert.Equal(
            expected: name + ": 0",
            actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        string[] fields = result.Output.Split('\0');
        Assert.Equal(expected: string.Empty, actual: fields[^1]);
        Assert.Equal(
            expected: name + ": 21",
            actual: name + ": " + (fields.Length - 1).ToString(CultureInfo.InvariantCulture)
        );
        string expected = parity.GetProperty("assignedToAnother").ValueKind == JsonValueKind.True ? "true" : "false";
        Assert.Equal(expected: name + ": " + expected, actual: name + ": " + fields[^2]);
    }

    public static Task<TheoryData<int, string>> PrStandOffCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.PrStandOff);
    }

    // The goldens are what lib/github's pr_json_assigned_to_another and pr_json_is_owner_adopted_dependency_pr jq
    // programs decide under jq 1.8.2 (the assignees alone, #1745, recomputed from the inputs main recorded in slice 102
    // of ~110); trustedUsers is what trusted_users_from printed, null when it failed, so the shell passes no
    // --trusted-users
    [Theory]
    [MemberData(nameof(PrStandOffCasesAsync))]
    public async Task ThePullRequestStandOffMatchesTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.PrStandOff,
            index: index,
            cancellationToken: this.CancellationToken()
        );
        List<string> args =
        [
            "discovery",
            "pr-standoff",
            "--me",
            DiscoveryParityFixture.Text(element: parity, name: "me"),
            "--creator",
            DiscoveryParityFixture.Text(element: parity, name: "creator"),
        ];

        if (parity.GetProperty("trustedUsers").ValueKind == JsonValueKind.String)
        {
            args.Add("--trusted-users");
            args.Add(DiscoveryParityFixture.Text(element: parity, name: "trustedUsers"));
        }

        Result result = await this.RunAsync(
            urls: new(),
            mcp: Unused(),
            args: [.. args],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "pr")
        );

        if (StringComparer.Ordinal.Equals(x: DiscoveryParityFixture.Text(element: parity, name: "tool"), y: "fails"))
        {
            // jq fails on it, so read_pr_fields fails and main never asks about it
            Assert.Equal(
                expected: name + ": 3",
                actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
            );
            Assert.Equal(expected: string.Empty, actual: result.Output);

            return;
        }

        Assert.Equal(
            expected: name + ": 0",
            actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        Assert.Equal(
            expected: name + ": " + DiscoveryParityFixture.Text(element: parity, name: "verdict"),
            actual: name + ": " + result.Output
        );
    }

    public static Task<TheoryData<int, string>> PrCiGateCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.PrCiGate);
    }

    // The goldens are what oneshot's main did with lib/github-status' pr_json_has_pending_ci_checks and
    // lib/fingerprints' ci_checks_timed_out before the tool decided it (slice 103 of ~110): clear, pending, timed-out,
    // or pending-restart where the shell wrote "<head> <now>" to the state file. Where the shell's arithmetic failed on
    // the saved time and ended main (bashAborted), the tool starts the clock again. stateKind is what
    // PullRequest_5.pending_ci is: none, file (stateHex its bytes), dir, link (to a file holding stateHex), dangling (a
    // link to nothing) or linkdir
    [Theory]
    [MemberData(nameof(PrCiGateCasesAsync))]
    public async Task ThePullRequestCiGateMatchesTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.PrCiGate,
            index: index,
            cancellationToken: this.CancellationToken()
        );
        DirectoryInfo directory = Directory.CreateTempSubdirectory("pr-ci-gate-parity.");

        try
        {
            string stateFile = await this.PrCiGateStateFileAsync(directory: directory.FullName, parity: parity);
            List<string> args = ["discovery", "pr-ci-gate", "--state-file", stateFile];
            string head = DiscoveryParityFixture.Text(element: parity, name: "head");

            if (head.Length != 0)
            {
                args.AddRange(["--head-sha", head]);
            }

            args.AddRange([
                "--now",
                DiscoveryParityFixture.Text(element: parity, name: "now"),
                "--timeout-minutes",
                DiscoveryParityFixture.Text(element: parity, name: "timeout"),
            ]);

            Result result = await this.RunAsync(
                urls: new(),
                mcp: Unused(),
                args: [.. args],
                stdin: DiscoveryParityFixture.Text(element: parity, name: "pr")
            );

            Assert.Equal(
                expected: name + ": 0 " + DiscoveryParityFixture.Text(element: parity, name: "answer"),
                actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture) + " " + result.Output
            );
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    // Lays out PullRequest_5.pending_ci in <directory> as the case's stateKind says and returns its path
    private async Task<string> PrCiGateStateFileAsync(string directory, JsonElement parity)
    {
        string stateFile = Path.Combine(path1: directory, path2: "PullRequest_5.pending_ci");
        string target = Path.Combine(path1: directory, path2: "target");
        byte[] content = Convert.FromHexString(DiscoveryParityFixture.Text(element: parity, name: "stateHex"));

        switch (DiscoveryParityFixture.Text(element: parity, name: "stateKind"))
        {
            case "file":
                await File.WriteAllBytesAsync(
                    path: stateFile,
                    bytes: content,
                    cancellationToken: this.CancellationToken()
                );

                break;
            case "dir":
                Directory.CreateDirectory(stateFile);

                break;
            case "link":
                await File.WriteAllBytesAsync(
                    path: target,
                    bytes: content,
                    cancellationToken: this.CancellationToken()
                );
                File.CreateSymbolicLink(path: stateFile, pathToTarget: target);

                break;
            case "dangling":
                File.CreateSymbolicLink(path: stateFile, pathToTarget: target);

                break;
            case "linkdir":
                Directory.CreateDirectory(target);
                File.CreateSymbolicLink(path: stateFile, pathToTarget: target);

                break;
        }

        return stateFile;
    }

    public static Task<TheoryData<int, string>> IssueStandOffCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.IssueStandOff);
    }

    // The goldens are what oneshot's main decided with lib/github's read_issue_fields and issue_assigned_to_another
    // before the tool did (slice 104 of ~110): assigned or none, or fails where read_issue_fields' read failed on the
    // Issue (exit 3), which main never asks about
    [Theory]
    [MemberData(nameof(IssueStandOffCasesAsync))]
    public async Task TheIssueStandOffMatchesTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.IssueStandOff,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        Result result = await this.RunAsync(
            urls: new(),
            mcp: Unused(),
            args: ["discovery", "issue-standoff", "--me", DiscoveryParityFixture.Text(element: parity, name: "me")],
            stdin: DiscoveryParityFixture.Text(element: parity, name: "issue")
        );

        if (StringComparer.Ordinal.Equals(x: DiscoveryParityFixture.Text(element: parity, name: "tool"), y: "fails"))
        {
            Assert.Equal(
                expected: name + ": 3",
                actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
            );
            Assert.Equal(expected: string.Empty, actual: result.Output);

            return;
        }

        Assert.Equal(
            expected: name + ": 0",
            actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        Assert.Equal(
            expected: name + ": " + DiscoveryParityFixture.Text(element: parity, name: "verdict"),
            actual: name + ": " + result.Output
        );
    }

    public static Task<TheoryData<int, string>> IssueFieldsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.IssueFields);
    }

    [Theory]
    [MemberData(nameof(IssueFieldsCasesAsync))]
    public async Task TheIssueFieldsMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.IssueFields,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        JsonElement me = parity.GetProperty("me");
        string[] args =
            me.ValueKind == JsonValueKind.Null
                ? ["discovery", "issue-fields"]
                : ["discovery", "issue-fields", "--me", me.GetString() ?? string.Empty];

        Result result = await this.RunAsync(
            urls: new(),
            mcp: Unused(),
            args: args,
            stdin: DiscoveryParityFixture.Text(element: parity, name: "issue")
        );

        if (StringComparer.Ordinal.Equals(x: DiscoveryParityFixture.Text(element: parity, name: "tool"), y: "fails"))
        {
            // jq fails on it, so read_issue_fields fails and the loop skips the item
            Assert.Equal(
                expected: name + ": 3",
                actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
            );
            Assert.Equal(expected: string.Empty, actual: result.Output);

            return;
        }

        Assert.Equal(
            expected: name + ": 0",
            actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        string[] fields = result.Output.Split('\0');
        Assert.Equal(expected: string.Empty, actual: fields[^1]);
        JsonElement assigned = parity.GetProperty("assignedToAnother");
        string expectedAssigned = assigned.ValueKind switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty,
        };
        Assert.Equal(
            expected: [.. DiscoveryParityFixture.Texts(parity.GetProperty("fields")), expectedAssigned],
            actual: fields[..3]
        );
        Assert.Equal(
            expected: name + ": 4",
            actual: name + ": " + (fields.Length - 1).ToString(CultureInfo.InvariantCulture)
        );
    }

    public static Task<TheoryData<int, string>> BlockedLabelCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.BlockedLabel);
    }

    [Theory]
    [MemberData(nameof(BlockedLabelCasesAsync))]
    public async Task TheBlockedAnswerMatchesTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.BlockedLabel,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        // _json_has_blocked_label's answer, or empty where only grep can say (the shell's read then fails)
        string expected = ExpectedBlockedField(parity);
        string item = DiscoveryParityFixture.Text(element: parity, name: "item");

        await this.AssertBlockedFieldAsync(
            name: name,
            args: ["discovery", "pr-fields"],
            item: item,
            count: 20,
            index: 10,
            expected: expected
        );
        await this.AssertBlockedFieldAsync(
            name: name,
            args: ["discovery", "pr-fields-for", "--me", "bot"],
            item: item,
            count: 21,
            index: 10,
            expected: expected
        );
        await this.AssertBlockedFieldAsync(
            name: name,
            args: ["discovery", "issue-fields"],
            item: item,
            count: 4,
            index: 3,
            expected: expected
        );
        await this.AssertBlockedFieldAsync(
            name: name,
            args: ["discovery", "issue-fields", "--me", "bot"],
            item: item,
            count: 4,
            index: 3,
            expected: expected
        );
    }

    public static Task<TheoryData<int, string>> PrMergeFieldsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.PrMergeFields);
    }

    [Theory]
    [MemberData(nameof(PrMergeFieldsCasesAsync))]
    public async Task TheAutoMergeReviewAndBaseBranchAnswersMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.PrMergeFields,
            index: index,
            cancellationToken: this.CancellationToken()
        );
        string pr = DiscoveryParityFixture.Text(element: parity, name: "pr");
        bool fails = StringComparer.Ordinal.Equals(
            x: DiscoveryParityFixture.Text(element: parity, name: "tool"),
            y: "fails"
        );

        // pr_json_auto_merge_unset's and pr_json_review_gated's jq -e answers, then the base branch as $(jq -r) gives it
        string[] expected =
        [
            parity.GetProperty("autoMergeUnset").ValueKind == JsonValueKind.True ? "true" : "false",
            parity.GetProperty("reviewGated").ValueKind == JsonValueKind.True ? "true" : "false",
            DiscoveryParityFixture.Text(element: parity, name: "baseBranch"),
        ];

        await this.AssertMergeFieldsAsync(
            name: name,
            args: ["discovery", "pr-fields"],
            pr: pr,
            count: 20,
            fails: fails,
            expected: expected
        );
        await this.AssertMergeFieldsAsync(
            name: name,
            args: ["discovery", "pr-fields-for", "--me", "bot"],
            pr: pr,
            count: 21,
            fails: fails,
            expected: expected
        );
    }

    private async Task AssertMergeFieldsAsync(
        string name,
        IReadOnlyList<string> args,
        string pr,
        int count,
        bool fails,
        IReadOnlyList<string> expected
    )
    {
        string read = name + " (" + string.Join(separator: ' ', values: args) + ")";
        Result result = await this.RunAsync(urls: new(), mcp: Unused(), args: args, stdin: pr);

        if (fails)
        {
            // jq fails on it, so read_pr_fields fails and the loop skips the item
            Assert.Equal(
                expected: read + ": 3",
                actual: read + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
            );
            Assert.Equal(expected: string.Empty, actual: result.Output);

            return;
        }

        Assert.Equal(
            expected: read + ": 0",
            actual: read + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        string[] fields = result.Output.Split('\0');
        Assert.Equal(expected: string.Empty, actual: fields[^1]);
        Assert.Equal(
            expected: read + ": " + count.ToString(CultureInfo.InvariantCulture),
            actual: read + ": " + (fields.Length - 1).ToString(CultureInfo.InvariantCulture)
        );
        Assert.Equal(expected: expected, actual: fields[11..14]);
    }

    public static Task<TheoryData<int, string>> PrRoutingFieldsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.PrRoutingFields);
    }

    [Theory]
    [MemberData(nameof(PrRoutingFieldsCasesAsync))]
    public async Task TheRoutingAnswersMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.PrRoutingFields,
            index: index,
            cancellationToken: this.CancellationToken()
        );
        string pr = DiscoveryParityFixture.Text(element: parity, name: "pr");
        bool fails = StringComparer.Ordinal.Equals(
            x: DiscoveryParityFixture.Text(element: parity, name: "tool"),
            y: "fails"
        );

        // the changes-requested, review-required, DIRTY-or-BEHIND and placeholder-file jq -e answers
        string[] expected =
        [
            Flag(element: parity, name: "changesRequested"),
            Flag(element: parity, name: "reviewRequired"),
            Flag(element: parity, name: "dirtyOrBehind"),
            Flag(element: parity, name: "placeholderFile"),
        ];

        await this.AssertFieldRangeAsync(
            name: name,
            args: ["discovery", "pr-fields"],
            pr: pr,
            count: 20,
            fails: fails,
            range: new(start: 14, end: 18),
            expected: expected
        );
        await this.AssertFieldRangeAsync(
            name: name,
            args: ["discovery", "pr-fields-for", "--me", "bot"],
            pr: pr,
            count: 21,
            fails: fails,
            range: new(start: 14, end: 18),
            expected: expected
        );
    }

    public static Task<TheoryData<int, string>> PrLabelFieldsCasesAsync()
    {
        return DiscoveryParityFixture.CaseNamesAsync(DiscoveryParityFixture.PrLabelFields);
    }

    [Theory]
    [MemberData(nameof(PrLabelFieldsCasesAsync))]
    public async Task TheLabelAnswersMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.PrLabelFields,
            index: index,
            cancellationToken: this.CancellationToken()
        );
        string pr = DiscoveryParityFixture.Text(element: parity, name: "pr");
        bool fails = StringComparer.Ordinal.Equals(
            x: DiscoveryParityFixture.Text(element: parity, name: "tool"),
            y: "fails"
        );
        bool known = parity.GetProperty("labelsKnown").ValueKind == JsonValueKind.True;

        // true and the label names one per line, or empty twice when only jq can compare them
        string[] expected = known
            ? ["true", DiscoveryParityFixture.Text(element: parity, name: "labelNames")]
            : [string.Empty, string.Empty];

        await this.AssertFieldRangeAsync(
            name: name,
            args: ["discovery", "pr-fields"],
            pr: pr,
            count: 20,
            fails: fails,
            range: new(start: 18, end: 20),
            expected: expected
        );
        await this.AssertFieldRangeAsync(
            name: name,
            args: ["discovery", "pr-fields-for", "--me", "bot"],
            pr: pr,
            count: 21,
            fails: fails,
            range: new(start: 18, end: 20),
            expected: expected
        );
    }

    private static string Flag(JsonElement element, string name)
    {
        return element.GetProperty(name).ValueKind == JsonValueKind.True ? "true" : "false";
    }

    private async Task AssertFieldRangeAsync(
        string name,
        IReadOnlyList<string> args,
        string pr,
        int count,
        bool fails,
        Range range,
        IReadOnlyList<string> expected
    )
    {
        string read = name + " (" + string.Join(separator: ' ', values: args) + ")";
        Result result = await this.RunAsync(urls: new(), mcp: Unused(), args: args, stdin: pr);

        if (fails)
        {
            // jq fails on it, so read_pr_fields fails and the loop skips the item
            Assert.Equal(
                expected: read + ": 3",
                actual: read + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
            );
            Assert.Equal(expected: string.Empty, actual: result.Output);

            return;
        }

        Assert.Equal(
            expected: read + ": 0",
            actual: read + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        string[] fields = result.Output.Split('\0');
        Assert.Equal(expected: string.Empty, actual: fields[^1]);
        Assert.Equal(
            expected: read + ": " + count.ToString(CultureInfo.InvariantCulture),
            actual: read + ": " + (fields.Length - 1).ToString(CultureInfo.InvariantCulture)
        );
        Assert.Equal(expected: expected, actual: fields[range]);
    }

    private static string ExpectedBlockedField(JsonElement parity)
    {
        if (StringComparer.Ordinal.Equals(x: DiscoveryParityFixture.Text(element: parity, name: "tool"), y: "leaves"))
        {
            return string.Empty;
        }

        return parity.GetProperty("blocked").ValueKind == JsonValueKind.True ? "true" : "false";
    }

    private async Task AssertBlockedFieldAsync(
        string name,
        IReadOnlyList<string> args,
        string item,
        int count,
        int index,
        string expected
    )
    {
        string read = name + " (" + string.Join(separator: ' ', values: args) + ")";
        Result result = await this.RunAsync(urls: new(), mcp: Unused(), args: args, stdin: item);

        Assert.Equal(
            expected: read + ": 0",
            actual: read + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture)
        );
        string[] fields = result.Output.Split('\0');
        Assert.Equal(expected: string.Empty, actual: fields[^1]);
        Assert.Equal(
            expected: read + ": " + count.ToString(CultureInfo.InvariantCulture),
            actual: read + ": " + (fields.Length - 1).ToString(CultureInfo.InvariantCulture)
        );
        Assert.Equal(expected: read + ": " + expected, actual: read + ": " + fields[index]);
    }

    [Theory]
    [MemberData(nameof(GitHubHealthCasesAsync))]
    public async Task TheGitHubIncidentMatchesTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.GitHubHealth,
            index: index,
            cancellationToken: this.CancellationToken()
        );
        List<string> args = await this.GitHubHealthArgsAsync(parity: parity, read: "github-incident");
        FakeUrlReader urls = new(DiscoveryParityFixture.OptionalText(element: parity, name: "body"));

        Result result = await this.RunAsync(urls: urls, mcp: Unused(), args: args);

        // github_incident_open: 0 and 3 print the tool's line, 4 is no incident, anything else fails open
        int status = result.ExitCode switch
        {
            0 or 3 when result.Output.Length != 0 => result.ExitCode,
            4 => 1,
            _ => 2,
        };
        AssertShellResult(
            name: name,
            parity: parity,
            status: status,
            output: status is 0 or 3 ? result.Output : string.Empty
        );
        Assert.Equal(expected: STATUS_URL, actual: Assert.Single(urls.Requests).Url.OriginalString);
    }

    // main's decision from github_incident_open's answer, as it made it before the tool did (slice 100 of ~110): skip
    // on 0, warn on 3 and 2, nothing on 1, the line split at its first tabs as ${line%%$'\t'*} and ${line#*$'\t'} did
    [Theory]
    [MemberData(nameof(GitHubHealthCasesAsync))]
    public async Task TheGitHubGateDecidesAsTheShellDidAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.GitHubHealth,
            index: index,
            cancellationToken: this.CancellationToken()
        );
        List<string> args = await this.GitHubHealthArgsAsync(parity: parity, read: "github-gate");
        FakeUrlReader urls = new(DiscoveryParityFixture.OptionalText(element: parity, name: "body"));

        Result result = await this.RunAsync(urls: urls, mcp: Unused(), args: args);

        string decision = ShellGateDecision(
            status: parity.GetProperty("status").GetInt32(),
            line: DiscoveryParityFixture.Text(element: parity, name: "output")
        );

        Assert.Equal(
            expected: name + ": 0 " + decision,
            actual: name + ": " + result.ExitCode.ToString(CultureInfo.InvariantCulture) + " " + result.Output
        );
    }

    [Theory]
    [MemberData(nameof(PriorityCasesAsync))]
    public async Task ThePrioritiesMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.Priorities,
            index: index,
            cancellationToken: this.CancellationToken()
        );
        string feed = await DiscoveryParityFixture.PriorityFeedUrlAsync(this.CancellationToken());
        List<string> args = ["discovery", "priorities", "--url", feed];
        string? user = DiscoveryParityFixture.OptionalText(element: parity, name: "user");

        if (user is not null)
        {
            args.AddRange(["--user", user]);
        }

        args.AddRange(["--attempts", parity.GetProperty("attempts").GetRawText(), "--delay-secs", "0"]);
        FakeUrlReader urls = new(DiscoveryParityFixture.OptionalTexts(parity.GetProperty("responses")));

        Result result = await this.RunAsync(urls: urls, mcp: Unused(), args: args);

        // fetch_all_priorities: 0 prints the tool's output, 3 is a parse failure (2), anything else unreachable (1)
        int status = result.ExitCode switch
        {
            0 => 0,
            3 => 2,
            _ => 1,
        };
        AssertShellResult(
            name: name,
            parity: parity,
            status: status,
            output: status == 0 ? result.Output : string.Empty
        );
        Assert.Equal(expected: parity.GetProperty("requests").GetInt32(), actual: urls.Requests.Count);
        Assert.All(urls.Requests, request =>
            Assert.Equal(
                expected: DiscoveryParityFixture.Text(element: parity, name: "url"),
                actual: request.Url.OriginalString
            )
        );
    }

    [Theory]
    [MemberData(nameof(TrustedLoginsCasesAsync))]
    public async Task TheTrustedLoginsMatchTheShellVersionAsync(int index, string name)
    {
        JsonElement parity = await DiscoveryParityFixture.CaseAsync(
            collection: DiscoveryParityFixture.TrustedLogins,
            index: index,
            cancellationToken: this.CancellationToken()
        );
        string repository = DiscoveryParityFixture.Text(element: parity, name: "repo");
        ScriptedMcpToolCaller mcp = new(
            failures: parity.GetProperty("failures").GetInt32(),
            result: CollaboratorsResult(
                repository: repository,
                logins: DiscoveryParityFixture.Texts(parity.GetProperty("collaborators"))
            )
        );
        string[] args =
        [
            "discovery",
            "trusted-logins",
            "--repo",
            repository,
            "--owner",
            DiscoveryParityFixture.Text(element: parity, name: "owner"),
            "--whitelist",
            DiscoveryParityFixture.Text(element: parity, name: "whitelist"),
            "--creator",
            DiscoveryParityFixture.Text(element: parity, name: "creator"),
            .. TrustedAppsArguments(parity),
            "--attempts",
            parity.GetProperty("attempts").GetRawText(),
            "--delay-secs",
            "0",
        ];

        Result result = await this.RunAsync(urls: new(), mcp: mcp, args: args);

        // get_trusted_logins: only a successful, non-empty answer is trusted
        int status = result.ExitCode == 0 && result.Output.Length != 0 ? 0 : 1;
        AssertShellResult(
            name: name,
            parity: parity,
            status: status,
            output: status == 0 ? result.Output : string.Empty
        );
        Assert.Equal(expected: parity.GetProperty("requests").GetInt32(), actual: mcp.Calls);
        Assert.Equal(expected: "repo_collaborators", actual: mcp.Tool);
        Assert.Equal(expected: repository, actual: mcp.Arguments?["repo"]);
    }

    // get_trusted_logins passes --apps only when TRUSTED_APPS is set (#2181); older cases have no "apps"
    private static IReadOnlyList<string> TrustedAppsArguments(JsonElement parity)
    {
        string apps = parity.TryGetProperty(propertyName: "apps", out JsonElement value)
            ? value.GetString() ?? string.Empty
            : string.Empty;

        return apps.Length == 0 ? [] : ["--apps", apps];
    }

    private static void AssertShellResult(string name, JsonElement parity, int status, string output)
    {
        Assert.Equal(
            expected: Describe(
                name: name,
                status: parity.GetProperty("status").GetInt32(),
                output: DiscoveryParityFixture.Text(element: parity, name: "output")
            ),
            actual: Describe(name: name, status: status, output: output)
        );
    }

    private static string Describe(string name, int status, string output)
    {
        return $"{name}: {status} {Quote(output)}";
    }

    private static string CollaboratorsResult(string repository, IReadOnlyList<string> logins)
    {
        return "{\"repository\":"
            + Quote(repository)
            + ",\"collaborators\":["
            + string.Join(
                separator: ',',
                values: logins.Select(static login => "{\"login\":" + Quote(login) + ",\"role\":\"write\"}")
            )
            + "]}";
    }

    private static string Quote(string text)
    {
        return JqFormatter.ToJson(JqValue.FromString(text));
    }

    private static ScriptedMcpToolCaller Unused()
    {
        return new(failures: int.MaxValue, result: string.Empty);
    }

    private async Task<List<string>> GitHubHealthArgsAsync(JsonElement parity, string read)
    {
        List<string> args = ["discovery", read, "--url", STATUS_URL];

        if (parity.TryGetProperty(propertyName: "components", out JsonElement components))
        {
            // a case may name its own components, as github_packages_incident_open does (slice 73 of ~98)
            foreach (string component in DiscoveryParityFixture.Texts(components))
            {
                args.AddRange(["--component", component]);
            }
        }
        else
        {
            await this.AddListAsync(args: args, option: "--component", list: "components");
        }

        await this.AddListAsync(args: args, option: "--serious-impact", list: "seriousImpacts");
        await this.AddListAsync(args: args, option: "--outage-status", list: "outageStatuses");

        return args;
    }

    private static string ShellGateDecision(int status, string line)
    {
        string[] first = line.Split(separator: '\t', count: 2);
        string name = first[0];
        string rest = first.Length == 2 ? first[1] : line;

        if (status == 1)
        {
            return string.Empty;
        }

        if (status == 0)
        {
            return "skip GitHub incident open (" + name + ", since " + rest + ") - skipping work this tick";
        }

        if (status == 2)
        {
            return "warn Could not read GitHub status from " + STATUS_URL + " - carrying on as if GitHub is healthy";
        }

        string[] second = rest.Split(separator: '\t', count: 2);
        string tail = second.Length == 2 ? second[1] : rest;

        return "warn GitHub incident open (" + name + ", since " + second[0] + ", " + tail + ") - minor, continuing";
    }

    private async Task AddListAsync(List<string> args, string option, string list)
    {
        IReadOnlyList<string> values = await DiscoveryParityFixture.GitHubHealthListAsync(
            name: list,
            cancellationToken: this.CancellationToken()
        );

        foreach (string value in values)
        {
            args.AddRange([option, value]);
        }
    }

    // What the shell's command substitution keeps: the output without its trailing newlines
    private Task<Result> RunAsync(FakeUrlReader urls, ScriptedMcpToolCaller mcp, IReadOnlyList<string> args)
    {
        return this.RunAsync(urls: urls, mcp: mcp, args: args, stdin: string.Empty);
    }

    private async Task<Result> RunAsync(
        FakeUrlReader urls,
        ScriptedMcpToolCaller mcp,
        IReadOnlyList<string> args,
        string stdin
    )
    {
        Result result = await this.RunRawAsync(urls: urls, mcp: mcp, args: args, stdin: stdin);

        return result with
        {
            Output = result.Output.TrimEnd('\n'),
        };
    }

    // The output as printed, trailing newlines kept, for a read the shell takes in whole
    private async Task<Result> RunRawAsync(
        FakeUrlReader urls,
        ScriptedMcpToolCaller mcp,
        IReadOnlyList<string> args,
        string stdin
    )
    {
        GitHubReader github = new(mcp);
        CommandRunner runner = new(
            fingerprints: new FingerprintCalculator(),
            files: new FakeFileContentReader(),
            github: github,
            discovery: DiscoveryFakes.Runner(urls: urls, delay: new(), github: github)
        );
        using MemoryStream input = new(Encoding.UTF8.GetBytes(stdin));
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
