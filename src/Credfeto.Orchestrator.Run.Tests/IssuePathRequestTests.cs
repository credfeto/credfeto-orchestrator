using System;
using System.Collections.Generic;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// What oneshot sends run issue-path (slice 126 of 128 of #252): exactly 22 NUL-ended values, numbers plain digits and
// the flags as the board reads print them
public sealed class IssuePathRequestTests : TestBase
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
        "false",
        "true",
        "1",
        """["owner","app"]""",
        """["owner"]""",
        "https://mcp.example/mcp",
        "creator-bot",
        "bot@example.com",
        "5",
        "2",
        """{"title":"T"}""",
    ];

    [Fact]
    public void TheValuesAreReadInOrder()
    {
        IssuePathRequest? request = IssuePathRequest.Read(Fields(Values));

        Assert.NotNull(request);
        Assert.Equal(
            expected: IssuePaths.Request(json: """{"title":"T"}""", approved: false, orLater: true) with
            {
                Collation = "C",
                MaxIdle = 4,
                TrustedLogins = """["owner","app"]""",
                FetchAttempts = 5,
                FetchDelaySeconds = 2,
            },
            actual: request
        );
    }

    [Fact]
    public void AFlagOrNumberThatIsNotOneOrAMissingValueIsNoRequest()
    {
        (int Index, string Value)[] bad = [(7, "-1"), (8, "x"), (9, ""), (11, "no"), (13, "2"), (19, "1234567890")];

        foreach ((int index, string value) in bad)
        {
            string[] values = [.. Values];
            values[index] = value;

            Assert.Null(IssuePathRequest.Read(Fields(values)));
        }

        Assert.Null(IssuePathRequest.Read(Fields(Values[..^1])));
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
