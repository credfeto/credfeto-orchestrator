using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/state's report_unparseable_rate_limit (slice 128 of 128 of #252): a Claude 429 message whose reset time the tool
// could not parse goes to a tracking issue in the orchestrator repository, so the parser can be taught the new format:
// a comment on the open tracker with that title, unless it already quotes the message, or a new tracker when none is
// open (found by its title alone, and filed with its Medium priority through the cfwf MCP server's issue_create, which
// also puts it on the board as Not Started, slice 139 of 140). A tracker that cannot be looked up or read is left
// alone, so a retry never files a duplicate. GitHub failures only warn: the session's die still follows
public sealed partial class TickNotices
{
    private const int UNPARSEABLE_RATE_LIMIT = 12;

    private async ValueTask ReportUnparseableRateLimitAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string message,
        CancellationToken cancellationToken
    )
    {
        string repo = this._settings.RateLimitIssueRepo;
        string title = this._settings.RateLimitIssueTitle;
        string body = RateLimitBody(
            repository: repository,
            itemType: itemType,
            itemId: itemId,
            now: DateTimeOffset.FromUnixTimeSeconds(this._tools.Now()),
            message: message
        );
        string? existing = await this.RateLimitTrackerAsync(repo: repo, title: title, cancellationToken);

        if (existing is null)
        {
            await this._tools.WarnAsync(
                message: "Failed to look up the unparseable rate-limit tracking issue; not reporting this message now",
                cancellationToken: cancellationToken
            );

            return;
        }

        if (existing.Length == 0)
        {
            await this.CreateRateLimitTrackerAsync(repo: repo, title: title, body: body, cancellationToken);

            return;
        }

        await this.AppendRateLimitReportAsync(
            repo: repo,
            issue: existing,
            body: body,
            message: message,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask CreateRateLimitTrackerAsync(
        string repo,
        string title,
        string body,
        CancellationToken cancellationToken
    )
    {
        TickToolOutput created = await this._tools.ToolAsync(
            call: TickGitHub.Call([
                "issue",
                "create",
                "--repo",
                repo,
                "--title",
                title,
                "--label",
                "AI-Work",
                "--priority",
                "Medium",
                "--body",
                body,
            ]),
            cancellationToken: cancellationToken
        );

        if (created.Status != 0)
        {
            await this._tools.WarnAsync(
                message: "Failed to create unparseable rate-limit tracking issue: "
                    + created.Trimmed.Replace(oldChar: '\n', newChar: ' '),
                cancellationToken: cancellationToken
            );
        }
    }

    // The open tracker's number, empty for none, or null when it could not be looked up
    private async ValueTask<string?> RateLimitTrackerAsync(
        string repo,
        string title,
        CancellationToken cancellationToken
    )
    {
        TickToolOutput listed = await this._tools.ToolAsync(
            call: TickGitHub.Call([
                "issue",
                "list",
                "--repo",
                repo,
                "--state",
                "open",
                "--search",
                title,
                "--limit",
                "100",
                "--json",
                "number,title",
            ]),
            cancellationToken: cancellationToken
        );

        if (listed.Status != 0)
        {
            return null;
        }

        TickToolOutput number = await this._tools.ToolAsync(
            new(["discovery", "issue-number-by-title", "--title", title]) { Input = listed.Output, Quiet = true },
            cancellationToken
        );

        string answer = number.Trimmed;

        return number.Status == 0 && (answer.Length == 0 || IsDigits(answer)) ? answer : null;
    }

    private async ValueTask AppendRateLimitReportAsync(
        string repo,
        string issue,
        string body,
        string message,
        CancellationToken cancellationToken
    )
    {
        TickToolOutput viewed = await this._tools.ToolAsync(
            call: TickGitHub.Call(["issue", "view", issue, "--repo", repo, "--json", "body,comments"]),
            cancellationToken: cancellationToken
        );
        TickToolOutput texts =
            viewed.Status == 0
                ? await this._tools.ToolAsync(
                    new(["discovery", "github-response-field", "--field", "issue-texts"])
                    {
                        Input = viewed.Output,
                        Quiet = true,
                    },
                    cancellationToken
                )
                : viewed;

        if (texts.Status != 0)
        {
            await this._tools.WarnAsync(
                message: $"Failed to read issue #{issue} to check for an existing report of this rate-limit message; "
                    + "not appending",
                cancellationToken: cancellationToken
            );

            return;
        }

        if (texts.Output.Contains(value: message, comparisonType: StringComparison.Ordinal))
        {
            await this._tools.InfoAsync(
                message: $"Rate-limit message already reported in issue #{issue}",
                cancellationToken: cancellationToken
            );

            return;
        }

        TickToolOutput commented = await this._tools.ToolAsync(
            call: TickGitHub.Call(["issue", "comment", issue, "--repo", repo, "--body", body]),
            cancellationToken: cancellationToken
        );

        if (commented.Status != 0)
        {
            await this._tools.WarnAsync(
                message: $"Failed to append unparseable rate-limit message to issue #{issue}",
                cancellationToken: cancellationToken
            );
        }
    }

    // The tracker's comment or body: the context and the verbatim message
    public static string RateLimitBody(
        TickRepository repository,
        string itemType,
        string itemId,
        DateTimeOffset now,
        string message
    )
    {
        string timestamp = now.UtcDateTime.ToString(
            format: "yyyy-MM-ddTHH:mm:ssZ",
            provider: CultureInfo.InvariantCulture
        );

        return "parse_reset_time could not parse this Claude 429 rate-limit message. The verbatim message is included "
            + "below so the parser regex can be extended.\n\n"
            + $"- Owner: `{repository.Owner}`\n"
            + $"- Repo: `{repository.RepoFull}`\n"
            + $"- Item: `{itemType} #{itemId}`\n"
            + $"- Timestamp (UTC): `{timestamp}`\n\n"
            + "Raw rate-limit message:\n\n```\n"
            + message
            + "\n```\n";
    }

    private static bool IsDigits(string text)
    {
        return text.All(static c => c is >= '0' and <= '9');
    }
}
