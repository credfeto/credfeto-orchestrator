using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// The socket address ssh-add builds from SSH_AUTH_SOCK: AF_UNIX, the path's bytes strlcpy'd into the 108-byte sun_path,
// and the whole 110-byte structure's length
public sealed class SshAgentSocketEndPointTests : TestBase
{
    private const int FAMILY_BYTES = 2;

    [Theory]
    [InlineData("/run/agent.sock")]
    [InlineData("@agent")]
    [InlineData("agent")]
    public static void APathIsCopiedAsItIs(string path)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(path);

        SocketAddress address = new SshAgentSocketEndPoint(bytes).Serialize();

        Assert.Equal(expected: AddressFamily.Unix, actual: address.Family);
        Assert.Equal(expected: SshAgentSocketEndPoint.AddressBytes, actual: address.Size);
        Assert.Equal(expected: [.. bytes, .. new byte[108 - bytes.Length]], actual: PathBytes(address));
    }

    [Fact]
    public static void APathOf107BytesIsCopiedWhole()
    {
        byte[] bytes = [.. Enumerable.Repeat(element: (byte)'x', count: 107)];

        Assert.Equal(expected: [.. bytes, 0], actual: PathBytes(new SshAgentSocketEndPoint(bytes).Serialize()));
    }

    [Fact]
    public static void ALongerPathIsCutTo107Bytes()
    {
        byte[] bytes = [.. Enumerable.Repeat(element: (byte)'x', count: 107), .. "yyyy"u8];

        Assert.Equal(expected: [.. bytes[..107], 0], actual: PathBytes(new SshAgentSocketEndPoint(bytes).Serialize()));
    }

    // Two bytes of é: the first is byte 107, the last kept
    [Fact]
    public static void APathIsCutEvenInsideAUtf8Character()
    {
        byte[] bytes = [.. Enumerable.Repeat(element: (byte)'x', count: 106), .. "é.sock"u8];

        SshAgentSocketEndPoint endPoint = new(bytes);

        Assert.Equal(expected: [.. bytes[..106], 0xc3], actual: endPoint.Path.ToArray());
        Assert.Equal(expected: [.. bytes[..107], 0], actual: PathBytes(endPoint.Serialize()));
    }

    [Fact]
    public static void APathStopsAtANulByte()
    {
        SshAgentSocketEndPoint endPoint = new("/run/a\0b"u8);

        Assert.Equal(expected: "/run/a"u8.ToArray(), actual: endPoint.Path.ToArray());
    }

    [Fact]
    public static void ItIsAUnixEndPoint()
    {
        EndPoint endPoint = new SshAgentSocketEndPoint("/run/a"u8);

        Assert.Equal(expected: AddressFamily.Unix, actual: endPoint.AddressFamily);
        Assert.Same(expected: endPoint, actual: endPoint.Create(endPoint.Serialize()));
    }

    private static byte[] PathBytes(SocketAddress address)
    {
        return [.. Enumerable.Range(start: FAMILY_BYTES, count: address.Size - FAMILY_BYTES).Select(i => address[i])];
    }
}
