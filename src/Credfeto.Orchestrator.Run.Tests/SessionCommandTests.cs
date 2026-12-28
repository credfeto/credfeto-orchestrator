using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// run session --answer <file> (slice 127 of 128 of #252): a usage error or a request that is not one does nothing
// and writes no answer, so oneshot counts the item's error and goes on
[SupportedOSPlatform("linux")]
public sealed class SessionCommandTests : TestBase
{
    [Fact]
    public async Task AnAnswerFileIsRequiredAsync()
    {
        await using StringWriter error = new();
        using MemoryStream input = new();

        int status = await SessionCommand.RunAsync(
            args: ["run", "session"],
            input: input,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: RunCommandRunner.Usage, actual: status);
        Assert.Contains(
            expectedSubstring: "run session --answer <file>",
            actualString: error.ToString(),
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ARequestThatIsNotOneWritesNoAnswerAsync()
    {
        string answer = Path.Combine(
            path1: Path.GetTempPath(),
            path2: "session-answer-" + System.Guid.NewGuid().ToString("N")
        );
        await using StringWriter error = new();
        using MemoryStream input = new(Encoding.UTF8.GetBytes("OWNER=acme\0"));

        int status = await SessionCommand.RunAsync(
            args: ["run", "session", "--answer", answer],
            input: input,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: RunCommandRunner.Usage, actual: status);
        Assert.False(condition: File.Exists(answer), userMessage: "no answer written");
    }

    [Fact]
    public void OnlyRunSessionMatches()
    {
        Assert.True(condition: SessionCommand.Matches(["run", "session", "--answer", "f"]), userMessage: "run session");
        Assert.False(condition: SessionCommand.Matches(["run", "issue-path"]), userMessage: "another run verb");
    }
}
