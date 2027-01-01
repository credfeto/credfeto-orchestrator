using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The Issue entry's Workflow-board reads through the cfwf MCP server (slice 135 of 140 of #252), on a real child: a
// script standing in for the tool answers github board-items and github board-item-status as the tool prints them,
// and logs the words it was run with
[SupportedOSPlatform("linux")]
[Collection(ScriptSerial.Name)]
public sealed class IssuePathToolsBoardTests : TestBase, IDisposable
{
    private const string LISTING =
        "Issue\\tacme/r1/7\\tPlanning\\nPullRequest\\tacme/r1/7\\tApproved\\nIssue\\tacme/r1/7\\tApproved\\n"
        + "Issue\\tacme/r1/8\\tDevelopment\\nIssue\\tacme/r1/9\\tNowhere\\n";

    private readonly string _root;

    public IssuePathToolsBoardTests()
    {
        this._root = Directory.CreateTempSubdirectory("s135-").FullName;
    }

    public void Dispose()
    {
        Directory.Delete(path: this._root, recursive: true);
    }

    // The listing: each card's key with the option id of its Status name, in order; a name no option has sets nothing
    [Fact]
    public async Task TheListingMapsEachStatusToItsOptionIdAsync()
    {
        IssueEntryRequest entry = await this.EntryAsync(items: LISTING, itemsStatus: 0, card: "absent", cardStatus: 0);

        IReadOnlyList<(string Key, string OptionId)> listing = new IssuePathTools(TimeProvider.System).BoardListing(
            entry
        );

        Assert.Equal(
            expected: [("acme/r1/7", "o2"), ("acme/r1/7", "o3"), ("acme/r1/7", "o3"), ("acme/r1/8", "o4")],
            actual: listing
        );
        Assert.Equal(
            expected: ["github board-items --repo acme/r1"],
            actual: await this.CallsAsync(),
            comparer: StringComparer.Ordinal
        );
    }

    // A listing that fails or cannot be read lists nothing
    [Theory]
    [InlineData(LISTING, 1)]
    [InlineData("Issue\\tacme/r1/7\\n", 0)]
    [InlineData("Card\\tacme/r1/7\\tApproved\\n", 0)]
    public async Task AListingThatCannotBeReadListsNothingAsync(string items, int status)
    {
        IssueEntryRequest entry = await this.EntryAsync(
            items: items,
            itemsStatus: status,
            card: "absent",
            cardStatus: 0
        );

        Assert.Empty(new IssuePathTools(TimeProvider.System).BoardListing(entry));
    }

    // Approved: the Issue's card in the listing has the Status whose option is Approved's; unknown (null) when the
    // listing fails or cannot be read
    [Theory]
    [InlineData(LISTING, 0, "o3", true)]
    [InlineData(LISTING, 0, "o2", true)]
    [InlineData(LISTING, 0, "o4", false)]
    [InlineData("PullRequest\\tacme/r1/7\\tApproved\\n", 0, "o3", false)]
    [InlineData("", 0, "o3", false)]
    [InlineData(LISTING, 1, "o3", null)]
    [InlineData("Issue\\tacme/r1/7\\tApproved\\tx\\n", 0, "o3", null)]
    public async Task ApprovedIsReadFromTheListingAsync(string items, int status, string optionId, bool? approved)
    {
        IssueEntryRequest entry = await this.EntryAsync(
            items: items,
            itemsStatus: status,
            card: "absent",
            cardStatus: 0
        );

        Assert.Equal(
            expected: approved,
            actual: new IssuePathTools(TimeProvider.System).ApprovedOnBoard(entry: entry, optionId: optionId)
        );
    }

    // The Issue's own card: present with the option id of its Status (none for no Status or a name no option has),
    // absent, or unknown when the read fails or cannot be read
    [Theory]
    [InlineData("present\\tDevelopment\\n", 0, "present", "o4")]
    [InlineData("present\\t\\n", 0, "present", "")]
    [InlineData("present\\tNowhere\\n", 0, "present", "")]
    [InlineData("absent\\n", 0, "absent", "")]
    [InlineData("present\\tDevelopment\\n", 1, "unknown", "")]
    [InlineData("present\\n", 0, "unknown", "")]
    [InlineData("unknown\\n", 0, "unknown", "")]
    public async Task TheCardIsReadThroughTheToolAsync(string card, int status, string presence, string optionId)
    {
        IssueEntryRequest entry = await this.EntryAsync(
            items: string.Empty,
            itemsStatus: 0,
            card: card,
            cardStatus: status
        );

        Assert.Equal(expected: (presence, optionId), actual: new IssuePathTools(TimeProvider.System).BoardCard(entry));
        Assert.Equal(
            expected: ["github board-item-status --repo acme/r1 --issue 7"],
            actual: await this.CallsAsync(),
            comparer: StringComparer.Ordinal
        );
    }

    // The entry for Issue 7 of acme/r1 with its tool a script printing these answers (printf formats) and exiting
    // with these statuses
    private async ValueTask<IssueEntryRequest> EntryAsync(string items, int itemsStatus, string card, int cardStatus)
    {
        string log = System.IO.Path.Combine(path1: this._root, path2: "calls");
        string script = System.IO.Path.Combine(path1: this._root, path2: "tool");
        string content =
            "#!/bin/sh\n"
            + "printf '%s\\n' \"$*\" >> '"
            + log
            + "'\n"
            + "case \"$2\" in\n"
            + "board-items) printf '"
            + items
            + "'; exit "
            + Number(itemsStatus)
            + " ;;\n"
            + "board-item-status) printf '"
            + card
            + "'; exit "
            + Number(cardStatus)
            + " ;;\n"
            + "esac\n"
            + "exit 9\n";
        await File.WriteAllTextAsync(
            path: script,
            contents: content,
            encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            cancellationToken: this.CancellationToken()
        );
        File.SetUnixFileMode(
            path: script,
            mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        );
        IssueEntryRequest entry = IssueEntries.Request();

        return entry with
        {
            Path = entry.Path with { Command = script },
        };
    }

    private async ValueTask<IReadOnlyList<string>> CallsAsync()
    {
        string log = System.IO.Path.Combine(path1: this._root, path2: "calls");
        string text = await File.ReadAllTextAsync(path: log, cancellationToken: this.CancellationToken());

        return text.TrimEnd('\n').Split('\n');
    }

    private static string Number(int value)
    {
        return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
