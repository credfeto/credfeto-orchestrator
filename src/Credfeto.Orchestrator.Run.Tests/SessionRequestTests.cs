using System.Collections.Generic;
using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The request oneshot sends on stdin (slice 127 of 128 of #252): every name once, NAME=value, numbers plain digits;
// anything else is no request, so the tool does nothing and writes no answer
public sealed class SessionRequestTests : TestBase
{
    [Fact]
    public void EveryNameOnceIsARequest()
    {
        SessionRequest? request = SessionRequest.Read(Fields(SessionRequests.Values()));

        Assert.NotNull(request);
        Assert.Equal(expected: "Issue #7 in acme/r1", actual: request.Item);
        Assert.Equal(expected: 100000, actual: request.Number("MAX_PROMPT_CHARS"));
        Assert.True(condition: request.Flag("ORCHESTRATOR_IMAGE_PULLED_THIS_RUN"), userMessage: "flag");
    }

    [Fact]
    public void AValueMayHoldNewlinesAndEqualsSigns()
    {
        SessionRequest? request = SessionRequest.Read(Fields(SessionRequests.Values(("PROMPT", "a=b\nc"))));

        Assert.Equal(expected: "a=b\nc", actual: request?.Text("PROMPT"));
    }

    [Fact]
    public void AMissingNameIsNoRequest()
    {
        Dictionary<string, string> values = SessionRequests.Values();
        _ = values.Remove("KB_MCP_TOKEN");

        Assert.Null(SessionRequest.Read(Fields(values)));
    }

    [Fact]
    public void ANameTwiceIsNoRequest()
    {
        List<byte[]> fields = Fields(SessionRequests.Values());
        fields.Add(Encoding.UTF8.GetBytes("OWNER=other"));

        Assert.Null(SessionRequest.Read(fields));
    }

    [Fact]
    public void AnUnknownNameIsNoRequest()
    {
        List<byte[]> fields = Fields(SessionRequests.Values());
        fields.Add(Encoding.UTF8.GetBytes("SURPRISE=1"));

        Assert.Null(SessionRequest.Read(fields));
    }

    [Fact]
    public void AFieldWithNoNameIsNoRequest()
    {
        List<byte[]> fields = Fields(SessionRequests.Values());
        fields.Add(Encoding.UTF8.GetBytes("=value"));

        Assert.Null(SessionRequest.Read(fields));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("1234567890")]
    public static void ANumberThatIsNotPlainDigitsIsNoRequest(string value)
    {
        Assert.Null(SessionRequest.Read(Fields(SessionRequests.Values(("PR_INVOCATION_TOTAL", value)))));
    }

    private static List<byte[]> Fields(Dictionary<string, string> values)
    {
        return [.. values.Select(pair => Encoding.UTF8.GetBytes(pair.Key + "=" + pair.Value))];
    }
}
