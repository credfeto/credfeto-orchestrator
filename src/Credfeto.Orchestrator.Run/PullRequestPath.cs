using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// A pull request's path through oneshot's main (slice 127 of 128 of #252), as main's lines took it before the Work
// block, on one code path for both ways in: a pull request from the work queue (direct) from its read to the Work
// block, and an Issue whose repository has an open pull request the bot owns (pivot, PullRequestPath.Pivot): the
// Issue's checks, then the same pull-request path less the stand-off check, its unchanged branch also asking whether
// the Issue changed. The read, the Blocked step and side with the Discord notice, the stand-off check (or the trusted
// logins alone) and the rest of the path; each step's lines are printed as main printed them, and its verdict becomes
// main's count, status-log entry and serialisation (PullRequestPathDecision). A step that refused, or gave a verdict
// that is not one, fails closed: the item is skipped this tick, an error counted and its repository serialised, and
// nothing is done again
public sealed partial class PullRequestPath
{
    public const string ErrorCounter = "error";

    public const string UnchangedCounter = "unchanged";

    public const string BlockedCounter = "blocked";

    public const string NotOpenCounter = "not-open";

    public const string HumanDrivenCounter = "human-driven";

    private const string SKIPPING = " - skipping this item for now";

    private const string UNUSABLE = "the tool gave no usable answer - skipping this item for now";

    private const string MARKER_UNKNOWN =
        "could not read or remove the runaway-blocked marker - skipping this item for now";

    private readonly IPullRequestPathSteps _steps;

    public PullRequestPath(IPullRequestPathSteps steps)
    {
        this._steps = steps;
    }

    public ValueTask<PullRequestPathDecision> DecideAsync(
        PullRequestPathRequest request,
        CancellationToken cancellationToken
    )
    {
        return request.Pivot
            ? this.PivotAsync(request: request, cancellationToken: cancellationToken)
            : this.DirectAsync(request: request, cancellationToken: cancellationToken);
    }

    // The direct path: the shared steps, then the stand-off check before the rest
    private async ValueTask<PullRequestPathDecision> DirectAsync(
        PullRequestPathRequest request,
        CancellationToken cancellationToken
    )
    {
        PullRequestPathDecision item = new() { LogNumber = request.NumberText };
        (PullRequestPathDecision? ended, PullRequestOpenRead? read) = await this.ToUnblockedAsync(
            request: request,
            login: request.Login,
            item: item,
            cancellationToken: cancellationToken
        );

        if (read is null)
        {
            return ended ?? this.Unusable(request: request, item: item, step: "read");
        }

        item = item with { PullRequestJson = read.Json.ToArray(), Fields = Fields(read) };
        byte[] login = request.Login.ToArray();

        if (login.Length == 0)
        {
            login = await this._steps.ResolveLoginAsync(request: request, cancellationToken: cancellationToken) ?? [];

            if (login.Length == 0)
            {
                return this.AuthorshipUnknown(request: request, item: item);
            }

            item = item with { Login = login };
        }

        return await this.StandOffAsync(
            request: request,
            read: read,
            login: login,
            item: item,
            cancellationToken: cancellationToken
        );
    }

    // The read and the Blocked step (with the side and the notice for a Blocked pull request): the decision that ends
    // the item there, or the read of an open, un-blocked one
    private async ValueTask<(PullRequestPathDecision? Ended, PullRequestOpenRead? Read)> ToUnblockedAsync(
        PullRequestPathRequest request,
        ReadOnlyMemory<byte> login,
        PullRequestPathDecision item,
        CancellationToken cancellationToken
    )
    {
        PullRequestPathRead read = await this._steps.ReadAsync(
            request: request,
            login: login,
            cancellationToken: cancellationToken
        );
        PullRequestPathDecision? ended = this.ReadEnded(request: request, item: item, verdict: read.Verdict);

        if (ended is not null || read.Open is not { } open)
        {
            return (ended ?? this.Unusable(request: request, item: item, step: "read"), null);
        }

        item = item with { PullRequestJson = open.Json.ToArray(), Fields = Fields(open) };
        PullRequestPathDecision? blocked = this.BlockedEnded(request: request, read: open, item: item);

        return blocked is null ? (null, open) : (blocked, null);
    }

    private PullRequestPathDecision? ReadEnded(
        PullRequestPathRequest request,
        PullRequestPathDecision item,
        string verdict
    )
    {
        switch (verdict)
        {
            case PullRequestRead.Open:
                return null;
            case PullRequestRead.FetchFailed:
                this._steps.Warn("Failed to fetch state for " + Prefix(request) + SKIPPING);

                return Error(item: item, status: "failed to fetch PR state" + SKIPPING);
            case PullRequestRead.FieldsFailed:
                this._steps.Warn("Failed to read the fields of " + Prefix(request) + SKIPPING);

                return Error(item: item, status: "failed to read PR fields" + SKIPPING);
            case PullRequestRead.Closed:
                this._steps.Info(Prefix(request) + " is no longer open - skipping");

                return item with
                {
                    Counter = NotOpenCounter,
                    Status = "no longer open - skipping",
                };
            default:
                return this.Unusable(request: request, item: item, step: "read");
        }
    }

    // The Blocked step's verdict: null to go on (un-blocked and re-armed), else the decision that ends the item
    private PullRequestPathDecision? BlockedEnded(
        PullRequestPathRequest request,
        PullRequestOpenRead read,
        PullRequestPathDecision item
    )
    {
        string verdict = this._steps.Blocked(request: request, read: read);

        switch (verdict)
        {
            case PullRequestBlocked.Unblocked:
                return null;
            case PullRequestBlocked.Blocked:
            case PullRequestBlocked.StillBlocked:
                return this.Side(request: request, read: read, item: item);
            case PullRequestBlocked.Unknown:
                this._steps.Warn(
                    "Skipping "
                        + Prefix(request)
                        + ": could not read or remove its runaway-blocked marker - retrying next tick"
                );

                return Error(item: item, status: MARKER_UNKNOWN);
            case PullRequestBlocked.Died:
                return item with { Verdict = PullRequestPathDecision.Died, Reason = "pr-counters" };
            default:
                return this.Unusable(request: request, item: item, step: "Blocked step");
        }
    }

    // The Blocked side, then for a pull request that stays Blocked the notice
    private PullRequestPathDecision Side(
        PullRequestPathRequest request,
        PullRequestOpenRead read,
        PullRequestPathDecision item
    )
    {
        string side = this._steps.BlockedSide(request: request, read: read);

        switch (side)
        {
            case PullRequestBlockedSide.AutoUnblocked:
                return item with { Counter = BlockedCounter, Status = "blocked - auto-unblock attempted this tick" };
            case PullRequestBlockedSide.Blocked:
            case PullRequestBlockedSide.BlockedUnmarked:
                return this.Notice(request: request, item: item);
            case PullRequestBlockedSide.Died:
                return item with { Verdict = PullRequestPathDecision.Died, Reason = "env-unblocks" };
            default:
                return this.Unusable(request: request, item: item, step: "Blocked side");
        }
    }

    private PullRequestPathDecision Notice(PullRequestPathRequest request, PullRequestPathDecision item)
    {
        string notice = this._steps.BlockedNotice(request);
        bool sent =
            StringComparer.Ordinal.Equals(x: notice, y: PullRequestBlockedNotice.Posted)
            || StringComparer.Ordinal.Equals(x: notice, y: PullRequestBlockedNotice.Skipped)
            || StringComparer.Ordinal.Equals(x: notice, y: PullRequestBlockedNotice.Unbuilt)
            || StringComparer.Ordinal.Equals(x: notice, y: PullRequestBlockedNotice.Failed);

        return sent
            ? item with
            {
                Counter = BlockedCounter,
                Status = "blocked - skipping (not counting as active work)",
            }
            : this.Unusable(request: request, item: item, step: "Discord blocked notice");
    }

    // The stand-off check of the direct path: a pull request assigned to another user and not to the bot stands off
    // (#1745), one whose owner cannot be told is skipped and its repository serialised, any other goes on to the rest
    private async ValueTask<PullRequestPathDecision> StandOffAsync(
        PullRequestPathRequest request,
        PullRequestOpenRead read,
        byte[] login,
        PullRequestPathDecision item,
        CancellationToken cancellationToken
    )
    {
        (string verdict, byte[] logins) = this._steps.StandOff(request: request, read: read, login: login);
        item = item with { TrustedLogins = logins };

        switch (verdict)
        {
            case PullRequestStandOff.None:
                return await this.RestAsync(
                    request: request,
                    read: read,
                    login: login,
                    item: item,
                    issueChanged: null,
                    cancellationToken: cancellationToken
                );
            case PullRequestStandOff.NoTrustedLogins:
                return item with { Counter = ErrorCounter, Serialise = true };
            case PullRequestStandOff.Assigned:
                return this.StoodOff(request: request, item: item, why: "assigned to another user");
            case PullRequestStandOff.AuthorshipUnknown:
                return this.AuthorshipUnknown(request: request, item: item);
            default:
                return this.Unusable(request: request, item: item, step: "stand-off check");
        }
    }

    private PullRequestPathDecision StoodOff(PullRequestPathRequest request, PullRequestPathDecision item, string why)
    {
        string status = why + " - standing off";
        this._steps.Info(Prefix(request) + " is " + status);

        return item with
        {
            Counter = HumanDrivenCounter,
            Status = status,
        };
    }

    private PullRequestPathDecision AuthorshipUnknown(PullRequestPathRequest request, PullRequestPathDecision item)
    {
        this._steps.Warn("Failed to determine who owns " + Prefix(request) + SKIPPING);

        return Error(item: item, status: "failed to determine who owns the PR" + SKIPPING) with
        {
            Serialise = true,
        };
    }

    // A step that refused or answered what it cannot: skipped this tick, an error counted, the repository serialised
    private PullRequestPathDecision Unusable(PullRequestPathRequest request, PullRequestPathDecision item, string step)
    {
        this._steps.Warn(
            "The tool could not take the " + step + " of " + Prefix(request) + " exactly as oneshot would" + SKIPPING
        );

        return Error(item: item, status: UNUSABLE) with
        {
            Serialise = true,
        };
    }

    private static PullRequestPathDecision Error(PullRequestPathDecision item, string status)
    {
        bool serialise = item.Serialise || !StringComparer.Ordinal.Equals(x: item.LogType, y: "Issue");

        return item with
        {
            Counter = ErrorCounter,
            Status = status,
            Serialise = serialise,
        };
    }

    private static byte[][] Fields(PullRequestOpenRead read)
    {
        byte[][] fields = new byte[read.Fields.Count][];

        for (int i = 0; i < fields.Length; ++i)
        {
            fields[i] = read.Fields[i].ToArray();
        }

        return fields;
    }

    // "PR #<number> in <repository>"
    private static string Prefix(PullRequestPathRequest request)
    {
        return "PR #" + request.NumberText + " in " + Text(request.Repository);
    }

    private static string Text(ReadOnlyMemory<byte> value)
    {
        return Encoding.UTF8.GetString(value.Span);
    }
}
