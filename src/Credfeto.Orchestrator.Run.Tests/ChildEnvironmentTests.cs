using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class ChildEnvironmentTests : TestBase
{
    [Fact]
    public static void TheMarkTheWebhooksAndTheKbTokenAreGoneAndTheRestKeepTheirOrderAsTheyCame()
    {
        IReadOnlyList<string> environment = For(
            inherited:
            [
                "A=1",
                "ORCHESTRATOR_RUN_EXEC=42",
                "DISCORD_WEBHOOK_URL=https://a",
                "DISCORD_WEBHOOK_URL_SLOW_PULL=https://b",
                "DISCORD_WEBHOOK_URL_OTHER=kept",
                "KB_MCP_TOKEN=t",
                "B=2",
            ],
            settings: EnvSettings.None
        );

        Assert.Equal(expected: ["A=1", "DISCORD_WEBHOOK_URL_OTHER=kept", "B=2", "_=/usr/bin/gpg"], actual: environment);
    }

    [Fact]
    public static void AnExportedSettingHoldsItsLastSetValueAndTheEmptiedOnesAreEmptyWithoutOne()
    {
        IReadOnlyList<string> environment = For(
            inherited: ["GIT_USER_NAME=old", "GIT_SIGNING_KEY=old", "TRUSTED_APPS=old", "OTHER=old", "_=/bin/bash"],
            settings: new(
                WebhookUrl: ReadOnlyMemory<byte>.Empty,
                Exports: [],
                Sets:
                [
                    new(Name: "GIT_USER_NAME", Value: "first"u8.ToArray()),
                    new(Name: "OTHER", Value: "new"u8.ToArray()),
                    new(Name: "GIT_USER_NAME", Value: "last"u8.ToArray()),
                ]
            )
        );

        Assert.Equal(
            expected: ["GIT_USER_NAME=last", "GIT_SIGNING_KEY=", "TRUSTED_APPS=", "OTHER=new", "_=/usr/bin/gpg"],
            actual: environment
        );
    }

    [Fact]
    public static void ExportsReplaceTheirVariableInPlaceOrAreAddedInTheOrderTheyCame()
    {
        IReadOnlyList<string> environment = For(
            inherited: ["GH_HOST=old", "A=1"],
            settings: new(
                WebhookUrl: ReadOnlyMemory<byte>.Empty,
                Exports: [new(Name: "GH_TOKEN", Value: "t"u8.ToArray()), new(Name: "GH_HOST", Value: "h"u8.ToArray())],
                Sets: []
            )
        );

        Assert.Equal(expected: ["GH_HOST=h", "A=1", "GH_TOKEN=t", "_=/usr/bin/gpg"], actual: environment);
    }

    [Fact]
    public static void BytesThatAreNotUtf8AndEntriesWithoutANameGoThroughUnchanged()
    {
        byte[] notUtf8 = [0x58, 0x3d, 0xff, 0xfe];
        byte[] noEquals = [0x4e, 0x4f];
        byte[] badName = [0xff, 0x3d, 0x31];

        IReadOnlyList<ReadOnlyMemory<byte>> environment = ChildEnvironment.For(
            inherited: [notUtf8, noEquals, badName],
            settings: EnvSettings.None,
            commandPath: "/g"u8.ToArray()
        );

        Assert.Equal(
            expected:
            [
                Convert.ToHexString(notUtf8),
                Convert.ToHexString(noEquals),
                Convert.ToHexString(badName),
                "5F3D2F67",
            ],
            actual: environment.Select(static e => Convert.ToHexString(e.Span)).ToList()
        );
    }

    [Theory]
    [InlineData("0", "1")]
    [InlineData("1", "2")]
    [InlineData("41", "42")]
    [InlineData("999999999", "1000000000")]
    [InlineData("", "")]
    [InlineData("-1", "-1")]
    [InlineData("x", "x")]
    [InlineData("1000000000", "1000000000")]
    public static void TheShellLevelIsTheOneBashsChildrenGetAboveTheOneItsExecLeft(string exec, string child)
    {
        IReadOnlyList<string> environment = For(inherited: ["A=1", "SHLVL=" + exec], settings: EnvSettings.None);

        Assert.Equal(expected: ["A=1", "SHLVL=" + child, "_=/usr/bin/gpg"], actual: environment);
    }

    [Fact]
    public static void AnAssignedVariableChangesOnlyWhenItWasExported()
    {
        IReadOnlyList<string> environment =
        [
            .. ChildEnvironment
                .Assigned(
                    inherited: ["A=1"u8.ToArray(), "PODMAN_CGROUP_PARENT="u8.ToArray(), "B=2"u8.ToArray()],
                    assigned: new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal)
                    {
                        ["PODMAN_CGROUP_PARENT"] = "/system.slice/my svc.service"u8.ToArray(),
                        ["NOT_EXPORTED"] = "x"u8.ToArray(),
                    }
                )
                .Select(static e => Encoding.UTF8.GetString(e.Span)),
        ];

        Assert.Equal(
            expected: ["A=1", "PODMAN_CGROUP_PARENT=/system.slice/my svc.service", "B=2"],
            actual: environment
        );
    }

    // bash puts a temporary assignment (NAME=value command) first, the variable's exported entry gone from its place
    // (after the entries it does not take as variables, which come first)
    [Theory]
    [InlineData("A=1,M=old,B=2,_=/bin/x", "M=new,A=1,B=2,_=/bin/x")]
    [InlineData("A=1,B=2,_=/bin/x", "M=new,A=1,B=2,_=/bin/x")]
    [InlineData("", "M=new")]
    // bash passes on the entries it could not take as variables first, before the assignment
    [InlineData("B C=2,1A=4,X=1,M=old,_=/bin/x", "B C=2,1A=4,M=new,X=1,_=/bin/x")]
    [InlineData("B C=2,NOEQUALS,X=1", "B C=2,NOEQUALS,M=new,X=1")]
    [InlineData("X=1,B C=2", "M=new,X=1,B C=2")]
    public static void ATemporaryAssignmentComesFirst(string environment, string expected)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> given =
        [
            .. environment
                .Split(separator: ',', options: StringSplitOptions.RemoveEmptyEntries)
                .Select(static e => new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(e))),
        ];

        Assert.Equal(
            expected: expected,
            actual: string.Join(
                separator: ',',
                values: ChildEnvironment
                    .WithTemporaryAssignment(environment: given, name: "M", value: "new"u8)
                    .Select(static e => Encoding.UTF8.GetString(e.Span))
            )
        );
    }

    private static IReadOnlyList<string> For(IReadOnlyList<string> inherited, EnvSettings settings)
    {
        return
        [
            .. ChildEnvironment
                .For(
                    inherited: [.. inherited.Select(static e => new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(e)))],
                    settings: settings,
                    commandPath: "/usr/bin/gpg"u8.ToArray()
                )
                .Select(static e => Encoding.UTF8.GetString(e.Span)),
        ];
    }
}
