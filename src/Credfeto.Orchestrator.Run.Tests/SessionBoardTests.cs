using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The session's Workflow board reads and writes through the cfwf MCP server (slice 139 of 140 of #252): the pull
// request put on the board and its own card read by name before and after an idle advance, and a clean review that
// left the board where it was moved on by name; nothing read without a board
public sealed class SessionBoardTests : TestBase
{
    private const string ADD = "gh board add --repo acme/r1 --pr 9";

    private const string CARD = "github board-item-status --repo acme/r1 --pr 9";

    private const string SET = "gh board set --repo acme/r1 --pr 9 --status ";

    private readonly FakeSessionTools _tools = new();

    public SessionBoardTests()
    {
        this._tools.Answer(
            words: "discovery pr-fields-for",
            status: 0,
            output: SessionRequests.PullRequestFields(head: "head1", assignedToAnother: false)
        );
        this._tools.Answer(words: ADD, status: 0, output: "PVTI_9\n");
    }

    [Fact]
    public async Task TheCardIsReadByNameBeforeAndAfterTheSessionAsync()
    {
        this._tools.Answer(words: CARD, status: 0, output: "present\tDevelopment\n");

        _ = await this.RunAsync(Board(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 2, actual: this._tools.Count(ADD));
        Assert.Equal(expected: 2, actual: this._tools.Count(CARD));
        Assert.DoesNotContain(this._tools.Calls, static call => call.StartsWith(SET, StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutABoardNothingIsReadAsync()
    {
        _ = await this.RunAsync(
            SessionRequests.PullRequest(("PR_IDLE_ADVANCE", "1")),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: this._tools.Count("gh board"));
        Assert.Equal(expected: 0, actual: this._tools.Count(CARD));
    }

    [Fact]
    public async Task AnItemThatCannotBePutOnTheBoardIsNotReadAsync()
    {
        this._tools.Answer(words: ADD, status: 1, output: string.Empty);

        _ = await this.RunAsync(Board(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 2, actual: this._tools.Count(ADD));
        Assert.Equal(expected: 0, actual: this._tools.Count(CARD));
    }

    // A pull request the board left at AI Review after a clean review moves on to AI Security Review by name
    [Fact]
    public async Task ACleanReviewMovesTheBoardOnByNameAsync()
    {
        this._tools.Answer(words: CARD, status: 0, output: "present\tAI Review\n");
        this._tools.Answer(words: "podman clean-review", status: 0, output: string.Empty);

        _ = await this.RunAsync(Board(), cancellationToken: this.CancellationToken());

        string[] writes =
        [
            .. this._tools.Calls.Where(static call => call.StartsWith("gh board set", StringComparison.Ordinal)),
        ];
        Assert.Equal(expected: [SET + "AI Security Review"], actual: writes);
    }

    // The board's options as the discovery sends them: each workflow state named by itself
    private static SessionRequest Board()
    {
        string options = string.Concat(TickBoards.States.Select(static state => state + "\u001f" + state + "\u001e"));

        return SessionRequests.PullRequest(
            ("PR_IDLE_ADVANCE", "1"),
            ("WF_PROJECT_ID", "P1"),
            ("WF_OPTION_IDS", options)
        );
    }

    private ValueTask<SessionAnswer> RunAsync(SessionRequest request, CancellationToken cancellationToken)
    {
        return new Session(tools: this._tools, fingerprints: new FakeFingerprints()).RunAsync(
            request,
            cancellationToken: cancellationToken
        );
    }
}
