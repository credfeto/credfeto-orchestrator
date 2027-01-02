using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// run work-prompts (slice 127 of 128 of #252): the resumable Issue branch, the unaddressed trusted comments, both texts
// the prompt command builds, and an Issue's first touch of its board card
public sealed class WorkPromptsTests : TestBase
{
    private readonly FakeWorkTools _tools = new();

    [Fact]
    public void APullRequestsTextsAreBuiltFromTheRecordsLibPromptsSent()
    {
        this._tools.Unaddressed = "- owner (comment):\nfix it";

        WorkAnswer answer = this.Decide(WorkRequests.Prompts(WorkContext.PULL_REQUEST, "comments-max=200"));

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(expected: ["text of pr-launch", "text of pr-claude-md", string.Empty, "0"], actual: answer.Values);
        Assert.Equal(
            expected: ["repo-full=acme/r1", "item=5", "repo-path=/workspace/repo"],
            actual: this._tools.PromptRecords[0]
        );
        Assert.Equal(
            expected:
            [
                "repo-full=acme/r1",
                "board=true",
                "review-rounds=3",
                "item=5",
                "ai-instructions=/workspace/repo/.ai-instructions",
                "merge-state=UNKNOWN",
                "branch=feat/5-x",
                "repo-path=/workspace/repo",
                "dirty-branch=",
                "dependency-pr=false",
                "trusted-logins=[\"owner\"]",
                "background-stall=false",
                "unaddressed-comments=- owner (comment):\nfix it",
                "next-phase=PHASE E (code review)",
                "precheck-section=SECTION",
                "dependency-branch=false",
            ],
            actual: this._tools.PromptRecords[1]
        );
    }

    [Fact]
    public void TheUnaddressedCommentsAreReadSinceTheAgentLastReadThePullRequest()
    {
        this._tools.Files["/s/PullRequest_5.last-agent-comment-seen"] = "2026-01-01T00:00:00Z\n";

        _ = this.Decide(WorkRequests.Prompts(WorkContext.PULL_REQUEST));

        WorkUnaddressedQuery query = this._tools.UnaddressedQuery ?? throw new InvalidOperationException("not asked");
        Assert.Equal(expected: "2026-01-01T00:00:00Z", actual: query.LastSeen);
        Assert.Equal(expected: "[]", actual: query.ReviewComments);
        Assert.Equal(expected: "[]", actual: query.IssueComments);
        Assert.Equal(expected: "bot", actual: query.ExcludeLogin);
        Assert.Equal(expected: "500", actual: query.PerCommentMax);
    }

    [Fact]
    public void UnaddressedCommentsThatCannotBeReadOnlyLoseTheQuote()
    {
        this._tools.Unaddressed = null;

        WorkAnswer answer = this.Decide(WorkRequests.Prompts(WorkContext.PULL_REQUEST));

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Contains(
            expected: "unaddressed-comments=",
            collection: this._tools.PromptRecords[1],
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void AnIssueResumesItsStalledBranchAndTouchesItsBoardCardFirst()
    {
        this._tools.Directories.Add(WorkRequests.CHECKOUT + "/.git");
        this._tools.Git["stale-issue-branch"] = new(Status: 0, Output: "feat/7-thing");
        this._tools.OpenCount = "00";

        WorkAnswer answer = this.Decide(WorkRequests.Prompts(WorkContext.ISSUE, "plan-approved=true"));

        Assert.Equal(
            expected: ["text of issue-launch", "text of issue-claude-md", "feat/7-thing", "1"],
            actual: answer.Values
        );
        Assert.Equal(
            expected:
            [
                "repo-full=acme/r1",
                "board=true",
                "item=7",
                "ai-instructions=/workspace/repo/.ai-instructions",
                "repo-path=/workspace/repo",
                "plan-approved=true",
                "trusted-logins=[\"owner\"]",
                "dirty-branch=",
                "stale-branch=feat/7-thing",
                "background-stall=false",
                "precheck-section=SECTION",
            ],
            actual: this._tools.PromptRecords[1]
        );
        Assert.Null(this._tools.UnaddressedQuery);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("")]
    [InlineData("x")]
    [InlineData(null)]
    public void AStalledBranchWithAnOpenPullRequestOrAnUnreadCountIsNotResumed(string? count)
    {
        this._tools.Directories.Add(WorkRequests.CHECKOUT + "/.git");
        this._tools.Git["stale-issue-branch"] = new(Status: 0, Output: "feat/7-thing");
        this._tools.OpenCount = count;

        WorkAnswer answer = this.Decide(WorkRequests.Prompts(WorkContext.ISSUE));

        Assert.Equal(expected: string.Empty, actual: answer.Values[2]);
    }

    [Fact]
    public void AnIssueWithAFingerprintMayStillBeStartedOnTheBoard()
    {
        this._tools.Files["/s/Issue_7.fingerprint"] = "abc\n";

        Assert.Equal(expected: "1", actual: this.Decide(WorkRequests.Prompts(WorkContext.ISSUE)).Values[3]);
    }

    [Fact]
    public void AnIssueWithAnInfraFailureIsNotStartedOnTheBoard()
    {
        this._tools.Files["/s/Issue_7.infra-failures"] = "1";

        Assert.Equal(expected: "0", actual: this.Decide(WorkRequests.Prompts(WorkContext.ISSUE)).Values[3]);
    }

    [Fact]
    public void ATextThatCannotBeBuiltSkipsTheItemWithAnErrorAndNoStatus()
    {
        this._tools.Prompts["pr-claude-md"] = null;

        WorkAnswer answer = this.Decide(WorkRequests.Prompts(WorkContext.PULL_REQUEST));

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(expected: 1, actual: answer.Tally.Errors);
        Assert.Empty(answer.Tally.Statuses);
        Assert.Equal(
            expected:
            [
                "warn: Could not build the session prompt for PullRequest #5 in acme/r1 - skipping this item for now",
            ],
            actual: this._tools.Lines
        );
    }

    [Fact]
    public void AnEmptyPromptDies()
    {
        this._tools.Prompts["issue-launch"] = string.Empty;

        WorkAnswer answer = this.Decide(WorkRequests.Prompts(WorkContext.ISSUE));

        Assert.Equal(expected: WorkTally.DIED, actual: answer.Verdict);
        Assert.Equal(expected: "prompt is empty for Issue #7 in acme/r1", actual: answer.Message);
    }

    [Fact]
    public void ADependencyBranchIsPassedOnAndAMergeStateKept()
    {
        _ = this.Decide(
            WorkRequests.Prompts(
                WorkContext.PULL_REQUEST,
                "merge-state=BEHIND",
                "dependency-pr=true",
                "dependency-branch=depends/x"
            )
        );

        Assert.Contains(
            expected: "merge-state=BEHIND",
            collection: this._tools.PromptRecords[1],
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "dependency-pr=true",
            collection: this._tools.PromptRecords[1],
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "dependency-branch=depends/x",
            collection: this._tools.PromptRecords[1],
            comparer: StringComparer.Ordinal
        );
    }

    [Theory]
    [InlineData("abc", 3, "abc")]
    [InlineData("abcd", 3, "abc\n[further comments truncated: read the rest on the PR]")]
    [InlineData("\U0001F600\U0001F600", 1, "\U0001F600\n[further comments truncated: read the rest on the PR]")]
    public static void TheUnaddressedTextIsCappedInCharacters(string text, int max, string expected)
    {
        Assert.Equal(expected: expected, actual: WorkPrompts.Capped(text: text, max: max));
    }

    private WorkAnswer Decide(WorkPromptsRequest request)
    {
        return new WorkPrompts(this._tools).Decide(request);
    }
}
