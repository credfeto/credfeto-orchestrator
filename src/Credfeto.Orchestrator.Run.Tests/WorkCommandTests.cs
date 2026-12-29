using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// run work-prepare|work-ready|work-start|work-prompts (slice 127 of 128 of #252): the records read, the step chosen and
// the answer's fields, NUL-ended, in the order lib/work-item reads them
public sealed class WorkCommandTests : TestBase
{
    [Theory]
    [InlineData("work-prepare", true)]
    [InlineData("work-ready", true)]
    [InlineData("work-start", true)]
    [InlineData("work-prompts", true)]
    [InlineData("work-session", false)]
    [InlineData("issue-path", false)]
    public static void OnlyTheWorkStepsMatch(string step, bool matches)
    {
        Assert.Equal(expected: matches, actual: WorkCommand.Matches([RunCommandParser.Verb, step, "--answer", "/a"]));
    }

    [Fact]
    public static void RecordsKeepNewlinesAndEqualsInValuesAndListRepeatedNames()
    {
        WorkRecords records = WorkRequests.Records(["text=a=b\nc", "list=1", "list=2", "count=12"]);

        Assert.Equal(expected: "a=b\nc", actual: records.Text("text"));
        Assert.Null(records.Text("list"));
        Assert.Equal(expected: ["1", "2"], actual: records.All("list"));
        Assert.Empty(records.All("missing"));
        Assert.Equal(expected: 12, actual: records.Number("count"));
    }

    [Theory]
    [InlineData("count=")]
    [InlineData("count=-1")]
    [InlineData("count=1x")]
    [InlineData("count=1234567890")]
    public static void ANumberHoldsOnlyDigits(string record)
    {
        Assert.Null(WorkRequests.Records([record]).Number("count"));
    }

    [Theory]
    [InlineData("no-separator")]
    [InlineData("=value")]
    public static void AFieldThatIsNotARecordIsNoRequest(string field)
    {
        Assert.Null(WorkRecords.Read([Encoding.UTF8.GetBytes(field)]));
    }

    [Fact]
    public static void TheAnswerIsTheHeadThenTheValuesThenTheStatuses()
    {
        WorkTally tally = new("work-start");
        tally.Error("first");
        tally.CountBlocked("second");
        tally.Unmark = WorkTally.UNMARK_NEW;

        byte[] bytes = tally.Answer(verdict: "runaway", values: ["v1", string.Empty], message: "said").Bytes();

        Assert.Equal(
            expected: "work-start\0runaway\01\00\01\0new\0said\0v1\0\0first\0second\0",
            actual: Encoding.UTF8.GetString(bytes)
        );
    }

    [Fact]
    public static void ADeathHasItsMessageAndEmptyValues()
    {
        WorkAnswer answer = new WorkTally("work-prompts").Death(message: "gone", valueCount: 4);

        Assert.Equal(
            expected: "work-prompts\0died\00\00\00\0\0gone\0\0\0\0\0",
            actual: Encoding.UTF8.GetString(answer.Bytes())
        );
    }

    [Theory]
    [InlineData("work-prepare")]
    [InlineData("work-ready")]
    [InlineData("work-start")]
    [InlineData("work-prompts")]
    public async Task RecordsMissingTheContextAreNoRequestAsync(string step)
    {
        List<string> records = [.. WorkRequests.Common(WorkContext.ISSUE)];
        records.RemoveAll(record => record.StartsWith("checkout=", StringComparison.Ordinal));

        Assert.Null(
            await WorkCommand.AnswerAsync(
                step: step,
                records: WorkRequests.Records(records),
                tools: new FakeWorkTools(),
                cancellationToken: this.CancellationToken()
            )
        );
    }

    [Fact]
    public async Task AnItemTypeThatIsNeitherIsNoRequestAsync()
    {
        List<string> records = [.. WorkRequests.Common("Discussion"), "state-dir=/state", "rules=/rules"];

        Assert.Null(
            await WorkCommand.AnswerAsync(
                step: WorkReady.Step,
                records: WorkRequests.Records(records),
                tools: new FakeWorkTools(),
                cancellationToken: this.CancellationToken()
            )
        );
    }

    [Fact]
    public async Task TheReadyStepAnswersItsRequestAsync()
    {
        FakeWorkTools tools = new();
        tools.State["rate-limit"] = new(Status: 0, Output: string.Empty);
        List<string> records = [.. WorkRequests.Common(WorkContext.ISSUE), "state-dir=/state", "rules=/rules"];

        WorkAnswer? answer = await WorkCommand.AnswerAsync(
            step: WorkReady.Step,
            records: WorkRequests.Records(records),
            tools: tools,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkReady.RATE_LIMITED, actual: answer?.Verdict);
    }
}
