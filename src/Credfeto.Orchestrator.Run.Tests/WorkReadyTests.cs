using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// run work-ready (slice 127 of 128 of #252): the owner's rate limit, the rules clone and the .ai-instructions file
public sealed class WorkReadyTests : TestBase
{
    private const string REPO_FILE = WorkRequests.CHECKOUT + "/.ai-instructions";

    private const string RULES_FILE = WorkRequests.RULES + "/.ai-instructions";

    private readonly FakeWorkTools _tools = new();

    public WorkReadyTests()
    {
        this._tools.State["rate-limit"] = new(Status: 1, Output: string.Empty);
        this._tools.Directories.Add(WorkRequests.RULES + "/.git");
    }

    [Fact]
    public void TheRepositorysOwnInstructionsComeFirst()
    {
        this._tools.Files[REPO_FILE] = "rules";
        this._tools.Files[RULES_FILE] = "rules";

        WorkAnswer answer = this.Decide();

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(expected: [REPO_FILE], actual: answer.Values);
        Assert.Equal(
            expected: ["info: Updating rules (cs-template) at " + WorkRequests.RULES + "..."],
            actual: this._tools.Lines
        );
        Assert.Contains(
            expected: "pull " + WorkRequests.RULES,
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void TheRulesCloneIsTheFallbackAndIsClonedWhenMissing()
    {
        this._tools.Directories.Clear();
        this._tools.Files[RULES_FILE] = "rules";

        WorkAnswer answer = this.Decide();

        Assert.Equal(expected: [RULES_FILE], actual: answer.Values);
        Assert.Contains(
            expected: "clone git@github.com:credfeto/cs-template.git " + WorkRequests.RULES,
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void ARulesUpdateThatFailsIsWarnedAndTheItemCarriesOn()
    {
        this._tools.Failing.Add("pull " + WorkRequests.RULES);
        this._tools.Files[REPO_FILE] = "rules";

        WorkAnswer answer = this.Decide();

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Contains(
            expected: "warn: Failed to update cs-template at " + WorkRequests.RULES,
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void NoInstructionsAnywhereBlocksTheItemWithItsReason()
    {
        WorkAnswer answer = this.Decide();

        Assert.Equal(expected: WorkReady.NO_INSTRUCTIONS, actual: answer.Verdict);
        Assert.Equal(expected: [WorkReady.NO_INSTRUCTIONS_REASON], actual: answer.Values);
        Assert.Equal(
            expected: "warn: Skipping Issue #7 in acme/r1: no .ai-instructions found - marking as blocked",
            actual: this._tools.Lines[^1]
        );
    }

    [Fact]
    public void ARateLimitedOwnerIsReportedBeforeAnythingElse()
    {
        this._tools.State["rate-limit"] = new(Status: 0, Output: string.Empty);

        WorkAnswer answer = this.Decide();

        Assert.Equal(expected: WorkReady.RATE_LIMITED, actual: answer.Verdict);
        Assert.Equal(expected: 0, actual: answer.Tally.Errors);
        Assert.Empty(this._tools.Lines);
    }

    [Fact]
    public void ARateLimitWhoseTimeHasComeIsClearedAndTheItemCarriesOn()
    {
        this._tools.State["rate-limit"] = new(Status: 4, Output: string.Empty);
        this._tools.Files[REPO_FILE] = "rules";

        WorkAnswer answer = this.Decide();

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Contains(
            expected: "clear-rate-limit --state-dir /state --owner acme",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void ARateLimitThatCannotBeReadSkipsTheItemWithAnError()
    {
        this._tools.State["rate-limit"] = null;

        WorkAnswer answer = this.Decide();

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(expected: 1, actual: answer.Tally.Errors);
        Assert.Equal(
            expected: ["could not read whether the owner is rate-limited - skipping this item for now"],
            actual: answer.Tally.Statuses
        );
        Assert.Equal(
            expected:
            [
                "warn: Skipping Issue #7 in acme/r1: could not read whether owner acme is rate-limited - retrying next tick",
            ],
            actual: this._tools.Lines
        );
    }

    private WorkAnswer Decide()
    {
        return new WorkReady(this._tools).Decide(WorkRequests.Ready(WorkContext.ISSUE));
    }
}
