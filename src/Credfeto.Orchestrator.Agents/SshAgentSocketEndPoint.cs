using System;
using System.Net;
using System.Net.Sockets;

namespace Credfeto.Orchestrator.Agents;

// The address ssh-add connects to (ssh_get_authentication_socket_path): a sockaddr_un zeroed, AF_UNIX, the path's
// bytes copied with strlcpy into the 108-byte sun_path (so at most 107 bytes, cut wherever that falls, even inside a
// UTF-8 character, and stopping at a NUL), connected with the whole structure's length. A path is a filesystem name
// whatever its first byte: unlike UnixDomainSocketEndPoint, a leading '@' does not make an abstract socket.
public sealed class SshAgentSocketEndPoint : EndPoint
{
    // sizeof(struct sockaddr_un) on Linux: the 2-byte family, then sun_path
    public const int AddressBytes = FAMILY_BYTES + PATH_BYTES;

    // strlcpy leaves room for the NUL
    public const int MaxPathBytes = PATH_BYTES - 1;

    private const int FAMILY_BYTES = 2;
    private const int PATH_BYTES = 108;

    private readonly byte[] _path;

    public SshAgentSocketEndPoint(ReadOnlySpan<byte> path)
    {
        int nul = path.IndexOf((byte)0);
        ReadOnlySpan<byte> copied = nul < 0 ? path : path[..nul];

        this._path = copied[..Math.Min(val1: copied.Length, val2: MaxPathBytes)].ToArray();
    }

    public override AddressFamily AddressFamily => AddressFamily.Unix;

    // The bytes of sun_path before its first NUL
    public ReadOnlySpan<byte> Path => this._path;

    public override SocketAddress Serialize()
    {
        SocketAddress address = new(family: AddressFamily.Unix, size: AddressBytes);

        for (int index = 0; index < this._path.Length; index++)
        {
            address[FAMILY_BYTES + index] = this._path[index];
        }

        return address;
    }

    public override EndPoint Create(SocketAddress socketAddress)
    {
        return this;
    }
}
