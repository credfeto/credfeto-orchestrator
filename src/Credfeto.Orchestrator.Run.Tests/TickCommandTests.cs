using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class TickCommandTests : TestBase
{
    [Fact]
    public void TheOptionsAreTaken()
    {
        TickCommand command = TickCommand.Parse([
            "run",
            "tick",
            "--owner",
            "acme",
            "--checkout-dir",
            "/c",
            "--oneshot-dir",
            "/o",
        ]);

        Assert.Equal(
            expected: new(Owner: "acme", CheckoutDirectory: "/c", OneshotDirectory: "/o", Problem: null),
            actual: command
        );
    }

    [Fact]
    public void TheOneshotDirectoryIsTheCheckoutWhenNotGiven()
    {
        TickCommand command = TickCommand.Parse(["run", "tick", "--checkout-dir", "/c"]);

        Assert.Equal(
            expected: new(Owner: "", CheckoutDirectory: "/c", OneshotDirectory: "/c", Problem: null),
            actual: command
        );
    }

    [Fact]
    public void TheLaunchersSignalsAndLimitAreTaken()
    {
        TickCommand command = TickCommand.Parse([
            "run",
            "tick",
            "--checkout-dir",
            "/c",
            "--ignored-signals",
            "0000000000001000",
            "--open-files",
            "unlimited",
        ]);

        Assert.Null(command.Problem);
        Assert.Equal(expected: 0x1000UL, actual: command.IgnoredSignals);
        Assert.Equal(expected: ulong.MaxValue, actual: command.OpenFiles);
    }

    [Fact]
    public void WithoutTheLaunchersSignalsAndLimitNeitherIsSet()
    {
        TickCommand command = TickCommand.Parse(["run", "tick", "--checkout-dir", "/c"]);

        Assert.Null(command.IgnoredSignals);
        Assert.Null(command.OpenFiles);
    }

    [Theory]
    [InlineData("--checkout-dir /c --ignored-signals 00G0", "--ignored-signals value is not a signal set: 00G0")]
    [InlineData("--checkout-dir /c --open-files -1", "--open-files value is not an open-files limit: -1")]
    [InlineData("--checkout-dir /c --colour red", "Unknown argument: --colour")]
    [InlineData("--checkout-dir", "--checkout-dir requires a value")]
    [InlineData("--owner acme", "--checkout-dir requires a value")]
    [InlineData("--owner a;b --checkout-dir /c", "--owner value contains invalid characters: a;b")]
    public static void UnusableArgumentsGiveMainsDieMessage(string arguments, string problem)
    {
        TickCommand command = TickCommand.Parse(["run", "tick", .. arguments.Split(' ')]);

        Assert.Equal(expected: problem, actual: command.Problem);
    }

    [Theory]
    [InlineData("run tick", true)]
    [InlineData("run tick --owner acme", true)]
    [InlineData("run session", false)]
    [InlineData("tick", false)]
    public static void OnlyRunTickMatches(string arguments, bool matches)
    {
        Assert.Equal(expected: matches, actual: TickCommand.Matches(arguments.Split(' ')));
    }
}
