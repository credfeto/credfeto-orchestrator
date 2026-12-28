using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What every step of oneshot's Work block is given (slice 127 of 128 of #252): the item's type, number and repository,
// the repository's owner, the tool bash runs, the checkout and session directories, the locale bash's tool reads take
// and the cfwf MCP URL the GitHub reads are given
[DebuggerDisplay("{ItemType} #{Number} in {Repository}")]
public sealed record WorkContext(
    string ItemType,
    string Number,
    string Repository,
    string Owner,
    string Command,
    string CheckoutDirectory,
    string SessionDirectory,
    string CharacterType,
    string Collation,
    string McpEndpoint
)
{
    public const string PULL_REQUEST = "PullRequest";

    public const string ISSUE = "Issue";

    public bool IsPullRequest => StringComparer.Ordinal.Equals(x: this.ItemType, y: PULL_REQUEST);

    // "PR #<n>" or "Issue #<n>", as the item's own log lines name it
    public string Label => (this.IsPullRequest ? "PR #" : "Issue #") + this.Number;

    // "<type> #<n> in <repository>"
    public string Named => this.ItemType + " #" + this.Number + " in " + this.Repository;

    // The item's own file under the session directory: <type>_<number>.<suffix>
    public string SessionFile(string suffix)
    {
        return this.SessionDirectory + "/" + this.ItemType + "_" + this.Number + "." + suffix;
    }

    // The context in the records, or null when one is missing or the type is neither Issue nor PullRequest
    public static WorkContext? Read(WorkRecords records)
    {
        string? type = records.Text("type");
        string?[] texts =
        [
            records.Text("id"),
            records.Text("repo"),
            records.Text("owner"),
            records.Text("tool"),
            records.Text("checkout"),
            records.Text("sessions"),
            records.Text("ctype"),
            records.Text("collate"),
            records.Text("mcp-url"),
        ];
        bool known =
            StringComparer.Ordinal.Equals(x: type, y: ISSUE) || StringComparer.Ordinal.Equals(x: type, y: PULL_REQUEST);

        return
            known
            && texts
                is [
                    { } id,
                    { } repository,
                    { } owner,
                    { } command,
                    { } checkout,
                    { } sessions,
                    { } ctype,
                    { } collate,
                    { } mcp,
                ]
            ? new(
                ItemType: type!,
                Number: id,
                Repository: repository,
                Owner: owner,
                Command: command,
                CheckoutDirectory: checkout,
                SessionDirectory: sessions,
                CharacterType: ctype,
                Collation: collate,
                McpEndpoint: mcp
            )
            : null;
    }
}
