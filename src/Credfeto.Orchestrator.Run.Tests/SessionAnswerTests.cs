using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The answer oneshot reads back (slice 127 of 128 of #252): 21 NUL-ended fields in a fixed order, or "started" alone
// while the container may be running
public sealed class SessionAnswerTests : TestBase
{
    [Fact]
    public void TheAnswerIsTwentyOneFieldsInOrder()
    {
        SessionAnswer answer = new()
        {
            Verdict = SessionAnswer.Infra,
            ImagePulled = true,
            Memory = "6g",
            InfraKind = SessionAnswer.Blocked,
            StatusReason = "reason",
            BlockedReason = "why",
            Outage = true,
            Stalled = true,
            StalledText = "text",
        };

        string[] fields = Encoding.UTF8.GetString(answer.Bytes()).Split('\0');

        Assert.Equal(expected: SessionAnswer.FieldCount + 1, actual: fields.Length);
        Assert.Equal(expected: string.Empty, actual: fields[^1]);
        Assert.Equal(
            expected: ["session", "infra", "1", "6g", "blocked", "reason", "why", "1", string.Empty],
            actual: fields[..9]
        );
        Assert.Equal(expected: "0", actual: fields[12]);
        Assert.Equal(expected: "1", actual: fields[17]);
        Assert.Equal(expected: "text", actual: fields[20]);
    }

    [Fact]
    public void TheStartedMarkIsTheVerdictAlone()
    {
        Assert.Equal(expected: "session\0started\0", actual: Encoding.UTF8.GetString(SessionAnswer.StartedBytes));
    }
}
