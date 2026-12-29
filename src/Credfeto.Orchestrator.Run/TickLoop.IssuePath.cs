using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/github's issue_path_for_item and _issue_path_steps (slice 128 of 128 of #252): run issue-path's request built as
// bash built it, its 16-field answer taken as bash took it
public sealed partial class TickLoop
{
    private const int ISSUE_ANSWER_FIELDS = 16;

    // The GitHub Apps whose comments are always trusted (lib/github's _BUILTIN_TRUSTED_APPS)
    private static readonly HashSet<string> IssueSkipCounters = new(
        ["unchanged", "human-driven", "error", "not-open", "blocked"],
        StringComparer.Ordinal
    );

    private static readonly string[] BuiltInTrustedApps =
    [
        "copilot-pull-request-reviewer",
        "github-advanced-security[bot]",
    ];

    private async ValueTask<bool> IssuePathAsync(
        TickItem item,
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        if (this.Run.GhMe.Length == 0)
        {
            this.Run.GhMe = await this._parts.Steps.ResolveLoginAsync(cancellationToken);
        }

        IReadOnlyList<string> fields = await this._parts.Steps.IssuePathAnswerAsync(
            request: this.IssuePathRequest(item: item, repository: repository),
            cancellationToken: cancellationToken
        ) ?? [];

        if (
            fields.Count != ISSUE_ANSWER_FIELDS
            || !StringComparer.Ordinal.Equals(x: fields[0], y: "issue")
            || fields[3] is not ("0" or "1")
        )
        {
            return await this.IssuePathUnusableAsync(item: item, cancellationToken: cancellationToken);
        }

        string verdict = fields[1];
        string counter = fields[4];

        if (StringComparer.Ordinal.Equals(x: verdict, y: "work") && counter.Length == 0)
        {
            await this.IssuePathStepsAsync(
                item: item,
                repository: repository,
                fields: fields,
                cancellationToken: cancellationToken
            );
            item.TrustedLogins = fields[10];
            item.PlanApprovedOrLater = fields[12];
            item.IssueIdleAdvance = StringComparer.Ordinal.Equals(x: fields[3], y: "1") ? "1" : item.IssueIdleAdvance;
            item.IssueFields = [fields[8], fields[9]];

            return true;
        }

        if (!StringComparer.Ordinal.Equals(x: fields[3], y: "0") || !IsIssueSkip(verdict: verdict, counter: counter))
        {
            return await this.IssuePathUnusableAsync(item: item, cancellationToken: cancellationToken);
        }

        if (StringComparer.Ordinal.Equals(x: verdict, y: "died"))
        {
            throw new TickDiedException(fields[7]);
        }

        await this.IssuePathSkipAsync(
            item: item,
            repository: repository,
            fields: fields,
            cancellationToken: cancellationToken
        );

        return false;
    }

    // A skip: the counter counted, the steps the answer asks for, its notice and its record
    private async ValueTask IssuePathSkipAsync(
        TickItem item,
        TickRepository repository,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        this.Count(fields[4]);
        await this.IssuePathStepsAsync(
            item: item,
            repository: repository,
            fields: fields,
            cancellationToken: cancellationToken
        );

        if (fields[6].Length != 0)
        {
            await this._parts.Notices.BlockedItemAsync(
                repository: repository,
                itemType: ISSUE,
                itemId: item.Id,
                reason: fields[6],
                cancellationToken: cancellationToken
            );
        }

        if (fields[5].Length != 0)
        {
            this.Record(item: item, reason: fields[5]);
        }
    }

    // died with no counter, or skip with one of the counters
    private static bool IsIssueSkip(string verdict, string counter)
    {
        return verdict switch
        {
            "died" => counter.Length == 0,
            "skip" => IssueSkipCounters.Contains(counter),
            _ => false,
        };
    }

    private async ValueTask<bool> IssuePathUnusableAsync(TickItem item, CancellationToken cancellationToken)
    {
        await this.Log.WarnAsync(
            message: this.Settings.OrchestratorCmd
                + " run issue-path gave no usable answer for Issue #"
                + item.Id
                + " in "
                + item.Repo
                + " - skipping this item for now",
            cancellationToken: cancellationToken
        );
        ++this.Counters.Error;
        this.Record(item: item, reason: "the tool gave no usable answer - skipping this item for now");

        return false;
    }

    // _issue_path_steps: the trusted logins cached, the re-plan and blocked notices, the missing-board report
    private async ValueTask IssuePathStepsAsync(
        TickItem item,
        TickRepository repository,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        if (fields[11].Length != 0)
        {
            this.Run.TrustedLoginsJson = fields[11];
        }

        if (StringComparer.Ordinal.Equals(x: fields[13], y: "1"))
        {
            await this._parts.Notices.BlockedIssueReplanningAsync(
                repository: repository,
                itemId: item.Id,
                cancellationToken: cancellationToken
            );
        }

        if (StringComparer.Ordinal.Equals(x: fields[14], y: "1"))
        {
            await this._parts.Notices.BlockedItemAsync(
                repository: repository,
                itemType: ISSUE,
                itemId: item.Id,
                reason: "",
                cancellationToken: cancellationToken
            );
        }

        if (StringComparer.Ordinal.Equals(x: fields[15], y: "1") && this._parts.Board.State.CreationFailed)
        {
            await this._parts.Board.ReportMissingAsync(repository: repository, cancellationToken: cancellationToken);
        }
    }

    // issue_path_for_item's request, in its printf's order
    private IReadOnlyList<string> IssuePathRequest(TickItem item, TickRepository repository)
    {
        TickSettings s = this.Settings;
        TickBoardState board = this._parts.Board.State;
        string key = item.Repo + "/" + item.Id;

        return
        [
            item.Id,
            item.Repo,
            s.OrchestratorCmd,
            repository.RepoWorkDir,
            repository.SessionBaseDir,
            this.Ctype,
            this.Collate,
            s.FingerprintSchemaVersion,
            s.MaxIssueIdleInvocations,
            s.MaxIssueTotalInvocations,
            this.Run.GhMe,
            s.OrchestratorCfwfMcpEndpoint,
            s.PrCreatorLogin,
            s.GhItemFetchRetryAttempts,
            s.GhItemFetchRetryDelaySecs,
            repository.Owner,
            s.WhitelistedUsers,
            s.TrustedApps,
            s.GhCollaboratorsRetryAttempts,
            s.GhCollaboratorsRetryDelaySecs,
            this.Run.TrustedLoginsJson,
            TrustedAppsJson(s),
            board.ProjectId,
            StringComparer.Ordinal.Equals(x: board.ItemStatusFetched.GetValueOrDefault(item.Repo), y: "1") ? "1" : "0",
            board.ItemStatusOptionId.GetValueOrDefault(key) ?? "",
            board.ItemBoardPresence.GetValueOrDefault(key) ?? "",
            Number(board.OptionIds.Count),
            .. board.OptionIds.SelectMany(static option => (string[])[option.Key, option.Value]),
        ];
    }

    // get_trusted_apps: the built-in Apps and TRUSTED_APPS (comma-separated, each trimmed of spaces, empty ones
    // skipped), less the PR create bot, sorted and unique, as a JSON array
    public static string TrustedAppsJson(TickSettings settings)
    {
        IEnumerable<string> listed = settings
            .TrustedApps.Split(',')
            .Select(static entry => entry.Trim(' '))
            .Where(static entry => entry.Length != 0);
        string[] apps =
        [
            .. BuiltInTrustedApps
                .Concat(listed)
                .Where(app => !StringComparer.Ordinal.Equals(x: app, y: settings.PrCreatorLogin))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (string app in apps)
            {
                writer.WriteStringValue(app);
            }

            writer.WriteEndArray();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
