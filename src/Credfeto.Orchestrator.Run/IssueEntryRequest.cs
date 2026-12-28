using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// What oneshot sends run issue-path for an Issue with no bot-driven pull request (slice 127 of 128 of #252): the Issue
// path's values before anything is read (Path: its Issue JSON, board answers and trusted logins left empty), then what
// get_trusted_logins asks the collaborators with (OWNER, WHITELISTED_USERS, TRUSTED_APPS and the collaborators read's
// retries and delay) and the list it has cached for the repository (empty for none), the trusted Apps as
// get_trusted_apps prints them, the Workflow board's project id (empty for no board), whether the board's item
// listing was fetched in the shell for the repository, the Issue's option id and card presence the shell has cached,
// and _WF_OPTION_IDS's names and ids in the shell's order
[DebuggerDisplay("Issue={Path.Number} Repository={Path.Repository}")]
public sealed record IssueEntryRequest(
    IssuePathRequest Path,
    string Owner,
    string Whitelist,
    string TrustedApps,
    int CollaboratorAttempts,
    int CollaboratorDelaySeconds,
    string CachedTrustedLogins,
    string TrustedAppsJson,
    string ProjectId,
    bool ListingFetched,
    string CachedOptionId,
    string CachedPresence,
    IReadOnlyList<(string Name, string Id)> Options
)
{
    // How many NUL-ended values oneshot sends before the options: then the option count and a name and an id each
    public const int FieldCount = 28;

    // The request in the values oneshot sent, or null when a number or a flag is not one, or the options do not match
    // their count
    public static IssueEntryRequest? Read(IReadOnlyList<byte[]> fields)
    {
        if (fields.Count < FieldCount)
        {
            return null;
        }

        int?[] numbers =
        [
            ReadNumber(fields[7]),
            ReadNumber(fields[8]),
            ReadNumber(fields[9]),
            ReadNumber(fields[14]),
            ReadNumber(fields[15]),
            ReadNumber(fields[19]),
            ReadNumber(fields[20]),
            ReadNumber(fields[27]),
        ];

        return
            numbers is [{ } schema, { } maxIdle, { } maxTotal, { } attempts, { } delay, { } tries, { } wait, { } count]
            && fields.Count == FieldCount + 2 * count
            && ReadFlag(fields[24]) is { } fetched
            ? new(
                Path: ReadPath(
                    fields: fields,
                    limits: (schema, maxIdle, maxTotal),
                    fetch: (attempts, delay),
                    board: Text(fields[23]).Length > 0
                ),
                Owner: Text(fields[16]),
                Whitelist: Text(fields[17]),
                TrustedApps: Text(fields[18]),
                CollaboratorAttempts: tries,
                CollaboratorDelaySeconds: wait,
                CachedTrustedLogins: Text(fields[21]),
                TrustedAppsJson: Text(fields[22]),
                ProjectId: Text(fields[23]),
                ListingFetched: fetched,
                CachedOptionId: Text(fields[25]),
                CachedPresence: Text(fields[26]),
                Options: ReadOptions(fields: fields, count: count)
            )
            : null;
    }

    private static IssuePathRequest ReadPath(
        IReadOnlyList<byte[]> fields,
        (int Schema, int MaxIdle, int MaxTotal) limits,
        (int Attempts, int Delay) fetch,
        bool board
    )
    {
        return new(
            Number: Text(fields[0]),
            Repository: Text(fields[1]),
            Command: Text(fields[2]),
            CheckoutDirectory: Text(fields[3]),
            SessionDirectory: Text(fields[4]),
            CharacterType: Text(fields[5]),
            Collation: Text(fields[6]),
            SchemaVersion: limits.Schema,
            MaxIdle: limits.MaxIdle,
            MaxTotal: limits.MaxTotal,
            Me: Text(fields[10]),
            PlanApproved: false,
            PlanApprovedOrLater: false,
            HasBoard: board,
            TrustedLogins: string.Empty,
            TrustedUsers: string.Empty,
            McpEndpoint: Text(fields[11]),
            Creator: Text(fields[12]),
            GitEmail: Text(fields[13]),
            FetchAttempts: fetch.Attempts,
            FetchDelaySeconds: fetch.Delay,
            IssueJson: string.Empty
        );
    }

    private static IReadOnlyList<(string Name, string Id)> ReadOptions(IReadOnlyList<byte[]> fields, int count)
    {
        List<(string Name, string Id)> options = [];

        for (int index = 0; index < count; ++index)
        {
            int at = FieldCount + 2 * index;
            options.Add((Text(fields[at]), Text(fields[at + 1])));
        }

        return options;
    }

    private static string Text(byte[] value)
    {
        return Encoding.UTF8.GetString(value);
    }

    private static int? ReadNumber(byte[] value)
    {
        return
            value.Length is > 0 and < 10
            && int.TryParse(
                s: Text(value),
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out int number
            )
            ? number
            : null;
    }

    // "1" or "0", as the shell sends whether the listing was fetched
    private static bool? ReadFlag(byte[] value)
    {
        ReadOnlySpan<byte> text = value;

        if (text.SequenceEqual("1"u8))
        {
            return true;
        }

        return text.SequenceEqual("0"u8) ? false : null;
    }
}
