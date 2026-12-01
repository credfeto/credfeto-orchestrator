using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

public sealed class PodmanRunArgumentsTests : TestBase
{
    [Theory]
    [InlineData("72756E00", "run")]
    [InlineData("72756E002D2D726D00696D61676500", "run|--rm|image")]
    [InlineData("00", "")]
    [InlineData("0000", "|")]
    [InlineData("610A620009630000", "a\nb|\tc|")]
    [InlineData("636166C3A900F09F9A8000", "café|🚀")]
    public async Task EachNulEndedArgumentIsReadAsync(string hex, string expected)
    {
        await using MemoryStream input = new(Convert.FromHexString(hex));

        IReadOnlyList<string> arguments = await PodmanRunArguments.ReadAsync(
            input: input,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: expected.Split('|'), actual: arguments);
    }

    [Theory]
    [InlineData("", "no podman arguments were given on stdin")]
    [InlineData("72756E", "the podman arguments on stdin do not end with a NUL")]
    [InlineData("72756E0061", "the podman arguments on stdin do not end with a NUL")]
    [InlineData("72756E00FF00", "a podman argument on stdin is not UTF-8")]
    [InlineData("C32800", "a podman argument on stdin is not UTF-8")]
    [InlineData("EDA08000", "a podman argument on stdin is not UTF-8")]
    [InlineData("C0AF00", "a podman argument on stdin is not UTF-8")]
    public static void AnythingElseIsRefused(string hex, string expected)
    {
        PodmanRefusedException exception = Assert.Throws<PodmanRefusedException>(() =>
            PodmanRunArguments.Split(Convert.FromHexString(hex))
        );

        Assert.Equal(expected: expected, actual: exception.Message);
    }
}
