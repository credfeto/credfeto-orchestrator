using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// What oneshot sends for an Issue's path from its fingerprint on (slices 125 and 126 of 128 of #252): its number and
// repository, the tool bash runs, the checkout and session directories, the locale bash's tool reads take, the
// fingerprint schema and the idle and total budgets, the GitHub login, the board's two answers (exactly Approved, and at
// or past it) and whether the repository has a Workflow board, the trusted logins and the trusted people among them,
// the cfwf MCP URL, the pull request creator's login, the bot's commit email, the commit-author read's retries and
// delay, and the Issue JSON bash read
[DebuggerDisplay("Issue={Number} Repository={Repository}")]
public sealed record IssuePathRequest(
    string Number,
    string Repository,
    string Command,
    string CheckoutDirectory,
    string SessionDirectory,
    string CharacterType,
    string Collation,
    int SchemaVersion,
    int MaxIdle,
    int MaxTotal,
    string Me,
    bool PlanApproved,
    bool PlanApprovedOrLater,
    bool HasBoard,
    string TrustedLogins,
    string TrustedUsers,
    string McpEndpoint,
    string Creator,
    string GitEmail,
    int FetchAttempts,
    int FetchDelaySeconds,
    string IssueJson
)
{
    // How many NUL-ended values oneshot sends, in the order above
    public const int FieldCount = 22;

    // The request in the values oneshot sent, or null when there are not exactly FieldCount, or a number or a flag is not
    // one
    public static IssuePathRequest? Read(IReadOnlyList<byte[]> fields)
    {
        if (fields.Count != FieldCount)
        {
            return null;
        }

        int?[] numbers =
        [
            ReadNumber(fields[7]),
            ReadNumber(fields[8]),
            ReadNumber(fields[9]),
            ReadNumber(fields[19]),
            ReadNumber(fields[20]),
        ];
        bool?[] flags = [ReadFlag(fields[11]), ReadFlag(fields[12]), ReadFlag(fields[13])];

        return
            numbers is [{ } schema, { } maxIdle, { } maxTotal, { } attempts, { } delay]
            && flags is [{ } approved, { } orLater, { } board]
            ? new(
                Number: Text(fields[0]),
                Repository: Text(fields[1]),
                Command: Text(fields[2]),
                CheckoutDirectory: Text(fields[3]),
                SessionDirectory: Text(fields[4]),
                CharacterType: Text(fields[5]),
                Collation: Text(fields[6]),
                SchemaVersion: schema,
                MaxIdle: maxIdle,
                MaxTotal: maxTotal,
                Me: Text(fields[10]),
                PlanApproved: approved,
                PlanApprovedOrLater: orLater,
                HasBoard: board,
                TrustedLogins: Text(fields[14]),
                TrustedUsers: Text(fields[15]),
                McpEndpoint: Text(fields[16]),
                Creator: Text(fields[17]),
                GitEmail: Text(fields[18]),
                FetchAttempts: attempts,
                FetchDelaySeconds: delay,
                IssueJson: Text(fields[21])
            )
            : null;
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

    // "true" or "false" as the board reads print them, "1" or "0" for whether there is a board
    private static bool? ReadFlag(byte[] value)
    {
        string text = Text(value);

        if (StringComparer.Ordinal.Equals(x: text, y: "true") || StringComparer.Ordinal.Equals(x: text, y: "1"))
        {
            return true;
        }

        return StringComparer.Ordinal.Equals(x: text, y: "false") || StringComparer.Ordinal.Equals(x: text, y: "0")
            ? false
            : null;
    }
}
