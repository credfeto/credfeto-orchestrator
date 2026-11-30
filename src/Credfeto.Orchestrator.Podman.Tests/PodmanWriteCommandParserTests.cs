using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

public sealed class PodmanWriteCommandParserTests : TestBase
{
    [Theory]
    [InlineData("podman|remove-container|--name|orchestrator-org", "orchestrator-org", false, false)]
    [InlineData("podman|remove-container|--name|a name|--hide-output", "a name", true, false)]
    [InlineData("podman|remove-container|--dry-run|--name|--hide-output", "--hide-output", false, true)]
    [InlineData("podman|remove-container|--hide-output|--dry-run|--name|", "", true, true)]
    public static void RemoveContainerTakesItsNameAndFlagsInAnyOrder(
        string args,
        string name,
        bool hideOutput,
        bool dryRun
    )
    {
        PodmanWriteCommand? command = PodmanWriteCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Equal(
            expected: new PodmanWriteCommand(
                Write: PodmanWrite.REMOVE_CONTAINER,
                Name: name,
                HideOutput: hideOutput,
                DryRun: dryRun
            ),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Theory]
    [InlineData("podman|image-sha|--image|i", "expected: podman <write> [options]")]
    [InlineData("git|remove-container|--name|c", "expected: podman <write> [options]")]
    [InlineData("podman|remove-container", "podman remove-container needs --name")]
    [InlineData("podman|remove-container|--hide-output", "podman remove-container needs --name")]
    [InlineData("podman|remove-container|--name", "--name needs a value")]
    [InlineData("podman|remove-container|--name|a|--name|b", "--name given twice")]
    [InlineData("podman|remove-container|--name|a|--dry-run|--dry-run", "--dry-run given twice")]
    [InlineData("podman|remove-container|--name|a|--force", "unknown option '--force'")]
    [InlineData("podman|remove-container|c", "unknown option 'c'")]
    public static void AnythingElseIsAUsageError(string args, string expected)
    {
        PodmanWriteCommand? command = PodmanWriteCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Null(command);
        Assert.StartsWith(expectedStartString: expected, actualString: error, comparisonType: StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("podman|remove-container", true)]
    [InlineData("podman|remove-container|--name|c", true)]
    [InlineData("podman|container-exists|--name|c", false)]
    [InlineData("podman", false)]
    [InlineData("git|remove-container", false)]
    public static void OnlyAWriteNameIsAWrite(string args, bool expected)
    {
        Assert.Equal(expected: expected, actual: PodmanWriteCommandParser.IsWrite(args.Split('|')));
    }

    [Fact]
    public static void TheWritesAreListedByName()
    {
        Assert.Equal(expected: ["remove-container"], actual: PodmanWriteCommandParser.Names);
    }
}
