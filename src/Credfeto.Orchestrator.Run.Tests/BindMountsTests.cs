using System;
using System.Collections.Generic;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// validate_bind_mounts (BindMounts): every --volume source must exist, and be a socket where its name says so
public sealed class BindMountsTests : TestBase
{
    private static readonly HashSet<string> Present = new(
        collection: ["/work", "/run/agent.sock", "/gnupg/S.gpg-agent"],
        comparer: StringComparer.Ordinal
    );

    private static readonly HashSet<string> Sockets = new(
        collection: ["/run/agent.sock", "/gnupg/S.gpg-agent"],
        comparer: StringComparer.Ordinal
    );

    [Fact]
    public void SourcesThatExistPass()
    {
        Assert.Null(
            Problem(
                "run",
                "--volume",
                "/work:/workspace:rw",
                "--volume",
                "/run/agent.sock:/tmp/ssh-agent.sock:ro",
                "--volume",
                "/gnupg/S.gpg-agent:/home/developer/.gnupg/S.gpg-agent"
            )
        );
    }

    [Fact]
    public void AMissingSourceIsTheDieMessage()
    {
        Assert.Equal(
            expected: "Bind-mount source does not exist: /missing",
            actual: Problem("--volume", "/work:/a", "--volume", "/missing:/b:ro")
        );
    }

    [Fact]
    public void ASourceNamedAsASocketThatIsNotOneIsTheDieMessage()
    {
        Assert.Equal(
            expected: "Bind-mount source must be a socket but is missing or wrong type: /work/agent.sock",
            actual: Problem("--volume", "/work/agent.sock:/tmp/ssh-agent.sock:ro")
        );
        Assert.Equal(
            expected: "Bind-mount source must be a socket but is missing or wrong type: /gnupg/S.gpg-agent.extra",
            actual: Problem("--volume", "/gnupg/S.gpg-agent.extra:/x")
        );
    }

    [Fact]
    public void OnlyTheValueAfterVolumeIsASource()
    {
        Assert.Null(Problem("--env", "/missing:/b", "/missing", "--volume", "/work"));
        Assert.Equal(
            expected: "Bind-mount source does not exist: --volume",
            actual: Problem("--volume", "--volume", "/work")
        );
    }

    [Fact]
    public void AVolumeWithoutAValueIsNotChecked()
    {
        Assert.Null(Problem("run", "--volume"));
    }

    private static string? Problem(params IReadOnlyList<string> arguments)
    {
        return BindMounts.Problem(arguments: arguments, isSocket: Sockets.Contains, exists: Present.Contains);
    }
}
