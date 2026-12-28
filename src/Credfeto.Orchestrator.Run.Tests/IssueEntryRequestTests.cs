using System;
using System.Collections.Generic;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// What oneshot sends run issue-path (slice 127 of 128 of #252): 28 NUL-ended values, numbers plain digits and the
// listing flag 1 or 0, then as many option names and ids as the last of them counts
public sealed class IssueEntryRequestTests : TestBase
{
    private static readonly string[] Values =
    [
        "7",
        "acme/r1",
        "/opt/tool",
        "/w",
        "/s",
        "C.UTF-8",
        "C",
        "3",
        "4",
        "10",
        "bot",
        "https://mcp.example/mcp",
        "creator-bot",
        "bot@example.com",
        "5",
        "2",
        "acme",
        "alice, bob",
        "extra-app",
        "6",
        "1",
        """["owner"]""",
        """["helper-app"]""",
        "P1",
        "1",
        "o2",
        "present",
        "2",
        "Planning",
        "o2",
        "Approved",
        "o3",
    ];

    [Fact]
    public void TheValuesAreReadInOrder()
    {
        IssueEntryRequest? request = IssueEntryRequest.Read(Fields(Values));

        Assert.NotNull(request);
        Assert.Equal(
            expected: IssueEntries.Request().Path with
            {
                Collation = "C",
                MaxIdle = 4,
                FetchAttempts = 5,
                FetchDelaySeconds = 2,
            },
            actual: request.Path
        );
        Assert.Equal(expected: "acme", actual: request.Owner);
        Assert.Equal(expected: "alice, bob", actual: request.Whitelist);
        Assert.Equal(expected: "extra-app", actual: request.TrustedApps);
        Assert.Equal(expected: 6, actual: request.CollaboratorAttempts);
        Assert.Equal(expected: 1, actual: request.CollaboratorDelaySeconds);
        Assert.Equal(expected: """["owner"]""", actual: request.CachedTrustedLogins);
        Assert.Equal(expected: """["helper-app"]""", actual: request.TrustedAppsJson);
        Assert.Equal(expected: "P1", actual: request.ProjectId);
        Assert.True(condition: request.ListingFetched, userMessage: "the listing was fetched");
        Assert.Equal(expected: "o2", actual: request.CachedOptionId);
        Assert.Equal(expected: "present", actual: request.CachedPresence);
        Assert.Equal(expected: [("Planning", "o2"), ("Approved", "o3")], actual: request.Options);
    }

    [Fact]
    public void NoProjectIdIsNoBoard()
    {
        string[] values = [.. Values];
        values[23] = string.Empty;

        IssueEntryRequest? request = IssueEntryRequest.Read(Fields(values));

        Assert.NotNull(request);
        Assert.False(condition: request.Path.HasBoard, userMessage: "no board");
    }

    [Fact]
    public void AFlagOrNumberThatIsNotOneOrOptionsNotMatchingTheirCountIsNoRequest()
    {
        (int Index, string Value)[] bad = [(7, "-1"), (8, "x"), (9, ""), (14, "1234567890"), (24, "true"), (27, "3")];

        foreach ((int index, string value) in bad)
        {
            string[] values = [.. Values];
            values[index] = value;

            Assert.Null(IssueEntryRequest.Read(Fields(values)));
        }

        Assert.Null(IssueEntryRequest.Read(Fields(Values[..^1])));
        Assert.Null(IssueEntryRequest.Read(Fields(Values[..20])));
    }

    [Fact]
    public void StdinIsSplitAtEachNulAndWhatFollowsTheLastIsDropped()
    {
        IReadOnlyList<byte[]> fields = IssuePathCommand.Fields("a\0\0b\0rest"u8);

        Assert.Equal(
            expected: ["a", string.Empty, "b"],
            actual: Array.ConvertAll([.. fields], Encoding.UTF8.GetString)
        );
    }

    [Fact]
    public void OnlyRunIssuePathIsTheCommand()
    {
        Assert.True(
            condition: IssuePathCommand.Matches(["run", "issue-path", "--answer", "f"]),
            userMessage: "matches"
        );
        Assert.False(condition: IssuePathCommand.Matches(["run", "exec"]), userMessage: "run exec");
    }

    private static List<byte[]> Fields(IReadOnlyList<string> values)
    {
        List<byte[]> fields = [];

        foreach (string value in values)
        {
            fields.Add(Encoding.UTF8.GetBytes(value));
        }

        return fields;
    }
}
