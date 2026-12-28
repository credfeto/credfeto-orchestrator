using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// summarise_precheck_log and precheck_log_tail (slice 128 of 128 of #252)
public sealed class PrecheckLogTests : TestBase
{
    [Fact]
    public void AFailedFrameworkHookIsListedWithItsOutput()
    {
        const string log =
            "\u001b[1mtrim whitespace\u001b[0m........Passed\r\n"
            + "dotnet format............Failed\n"
            + "- hook id: dotnet-format\n"
            + "- exit code: 1\n"
            + "\n"
            + "one\ntwo\nthree\n";

        Assert.Equal(
            expected: "  - dotnet format\n      one\n      two\n      (1 more line(s) in the log)",
            actual: PrecheckLog.Summarise(log: log, maxLines: 2, maxHooks: 3)
        );
    }

    [Fact]
    public void ADieLineListsTheLinesBeforeItSinceItsStep()
    {
        const string log = "→ build\nearly\nerror CS1\nerror CS2\n✗ build failed\n✗ pre-commit hook failed\n";

        Assert.Equal(
            expected: "  - build failed\n      error CS1\n      error CS2\n      (1 earlier line(s) in the log)",
            actual: PrecheckLog.Summarise(log: log, maxLines: 2, maxHooks: 3)
        );
    }

    [Fact]
    public void HooksPastTheMaximumAreCounted()
    {
        const string log = "a....Failed\nb....Failed\nc....Failed\n";

        Assert.Equal(
            expected: "  - a\n  - ... and 2 more failing hook(s); see the log",
            actual: PrecheckLog.Summarise(log: log, maxLines: 2, maxHooks: 1)
        );
    }

    [Fact]
    public void NoFailingHookIsNoSummary()
    {
        Assert.Null(PrecheckLog.Summarise(log: "all good\nx....Passed\n", maxLines: 2, maxHooks: 3));
    }

    [Fact]
    public void TheTailIsTheLastLinesThatAreNotBlank()
    {
        Assert.Equal(
            expected: "      b\n      c",
            actual: PrecheckLog.Tail(log: "a\n\nb\n  \n\u001b[31mc\u001b[0m\r\n", maxLines: 2)
        );
    }
}
