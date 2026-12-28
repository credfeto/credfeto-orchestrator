using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// remove_podman_secrets' warning: only when the tool gave no answer (an exit other than 0 or 1)
public sealed class SecretsRemovalTests : TestBase
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public static void AnAnswerIsNoWarning(int status)
    {
        Assert.Null(SecretsRemoval.Warning(command: "/bin/tool", status: status));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(125)]
    [InlineData(127)]
    public static void NoAnswerIsTheWarning(int status)
    {
        Assert.Equal(
            expected: "/bin/tool podman remove-secrets failed (exit "
                + status.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "); the secrets' removal not done",
            actual: SecretsRemoval.Warning(command: "/bin/tool", status: status)
        );
    }
}
