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
                Target: name,
                HideOutput: hideOutput,
                DryRun: dryRun
            ),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Theory]
    [InlineData("podman|pull-image|--image|ghcr.io/credfeto/agent:latest", "ghcr.io/credfeto/agent:latest", false)]
    [InlineData("podman|pull-image|--dry-run|--image|--dry-run", "--dry-run", true)]
    [InlineData("podman|pull-image|--image||--dry-run", "", true)]
    public static void PullImageTakesItsImageAndDryRun(string args, string image, bool dryRun)
    {
        PodmanWriteCommand? command = PodmanWriteCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Equal(
            expected: new PodmanWriteCommand(
                Write: PodmanWrite.PULL_IMAGE,
                Target: image,
                HideOutput: false,
                DryRun: dryRun
            ),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Theory]
    [InlineData("podman|prune-images", false)]
    [InlineData("podman|prune-images|--dry-run", true)]
    public static void PruneImagesTakesOnlyDryRun(string args, bool dryRun)
    {
        PodmanWriteCommand? command = PodmanWriteCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Equal(
            expected: new PodmanWriteCommand(
                Write: PodmanWrite.PRUNE_IMAGES,
                Target: string.Empty,
                HideOutput: false,
                DryRun: dryRun
            ),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Theory]
    [InlineData("podman|remove-secrets|--name|claude-oauth-org", "claude-oauth-org", false)]
    [InlineData("podman|remove-secrets|--name|a|--name|b|--dry-run", "a|b", true)]
    [InlineData("podman|remove-secrets|--dry-run|--name|--name|--name|", "--name|", true)]
    [InlineData("podman|remove-secrets|--name|--dry-run|--name|x|--name|y", "--dry-run|x|y", false)]
    public static void RemoveSecretsTakesEveryNameInOrderAndDryRun(string args, string names, bool dryRun)
    {
        PodmanWriteCommand? command = PodmanWriteCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.NotNull(command);
        Assert.Equal(expected: PodmanWrite.REMOVE_SECRETS, actual: command.Write);
        Assert.Equal(expected: string.Empty, actual: command.Target);
        Assert.Equal(expected: names.Split('|'), actual: command.Names);
        Assert.False(condition: command.HideOutput, userMessage: "remove-secrets always hides podman's output");
        Assert.Equal(expected: dryRun, actual: command.DryRun);
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Theory]
    [InlineData("podman|create-secret|--name|claude-oauth-org", "claude-oauth-org", false)]
    [InlineData("podman|create-secret|--dry-run|--name|--dry-run", "--dry-run", true)]
    [InlineData("podman|create-secret|--name||--dry-run", "", true)]
    public static void CreateSecretTakesItsNameAndDryRun(string args, string name, bool dryRun)
    {
        PodmanWriteCommand? command = PodmanWriteCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Equal(
            expected: new PodmanWriteCommand(
                Write: PodmanWrite.CREATE_SECRET,
                Target: name,
                HideOutput: false,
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
    [InlineData("podman|remove-container|--image|i", "unknown option '--image'")]
    [InlineData("podman|pull-image", "podman pull-image needs --image")]
    [InlineData("podman|pull-image|--dry-run", "podman pull-image needs --image")]
    [InlineData("podman|pull-image|--image", "--image needs a value")]
    [InlineData("podman|pull-image|--image|a|--image|b", "--image given twice")]
    [InlineData("podman|pull-image|--name|a", "unknown option '--name'")]
    [InlineData("podman|pull-image|--image|a|--hide-output", "unknown option '--hide-output'")]
    [InlineData("podman|prune-images|--hide-output", "unknown option '--hide-output'")]
    [InlineData("podman|prune-images|--image|a", "unknown option '--image'")]
    [InlineData("podman|prune-images|--dry-run|--dry-run", "--dry-run given twice")]
    [InlineData("podman|prune-images|--force", "unknown option '--force'")]
    [InlineData("podman|remove-secrets", "podman remove-secrets needs --name")]
    [InlineData("podman|remove-secrets|--dry-run", "podman remove-secrets needs --name")]
    [InlineData("podman|remove-secrets|--name|a|--name", "--name needs a value")]
    [InlineData("podman|remove-secrets|--name|a|--hide-output", "unknown option '--hide-output'")]
    [InlineData("podman|remove-secrets|--name|a|--dry-run|--dry-run", "--dry-run given twice")]
    [InlineData("podman|remove-secrets|a", "unknown option 'a'")]
    [InlineData("podman|create-secret", "podman create-secret needs --name")]
    [InlineData("podman|create-secret|--name", "--name needs a value")]
    [InlineData("podman|create-secret|--name|a|--name|b", "--name given twice")]
    [InlineData("podman|create-secret|--name|a|--hide-output", "unknown option '--hide-output'")]
    [InlineData("podman|create-secret|--name|a|-", "unknown option '-'")]
    public static void AnythingElseIsAUsageError(string args, string expected)
    {
        PodmanWriteCommand? command = PodmanWriteCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Null(command);
        Assert.StartsWith(expectedStartString: expected, actualString: error, comparisonType: StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("podman|remove-container", true)]
    [InlineData("podman|remove-container|--name|c", true)]
    [InlineData("podman|pull-image", true)]
    [InlineData("podman|prune-images", true)]
    [InlineData("podman|run-container", true)]
    [InlineData("podman|remove-secrets", true)]
    [InlineData("podman|create-secret", true)]
    [InlineData("podman|has-container|--name|c", false)]
    [InlineData("podman|image-exists|--image|i", false)]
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
        Assert.Equal(
            expected:
            [
                "create-secret",
                "prune-images",
                "pull-image",
                "remove-container",
                "remove-secrets",
                "run-container",
            ],
            actual: PodmanWriteCommandParser.Names
        );
    }
}
