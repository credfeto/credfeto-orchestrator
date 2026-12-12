using System;
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Agents;

// Asks the ssh-agent at a socket for its keys as ssh-add -l does: connect, send one identities request, read the reply,
// and judge it (SshIdentitiesAnswer: every plain key and certificate, verifying each certificate's signature). Nothing
// but that one listing is ever sent. The socket is the path's bytes as SSH_AUTH_SOCK would hold them: an empty one is
// UNREACHABLE without connecting (ssh_get_authentication_socket's AGENT_NOT_PRESENT, exit 2); any other is connected
// to as ssh-add connects (SshAgentSocketEndPoint: cut to 107 bytes, a leading '@' a filesystem name). A failed
// connect is UNREACHABLE whatever the reason, as it is for ssh-add (exit 2); any failure after it (the agent closing,
// a short reply, a reply over the size limit) is NO_KEYS, as ssh-add's "communication with agent failed" is (exit 1).
// There is no timeout: an agent that never answers keeps ssh-add waiting too.
public sealed class SshAgentKeyState : ISshAgentKeyState
{
    private static readonly byte[] Request = [0, 0, 0, 1, SshIdentitiesAnswer.RequestIdentities];

    public async ValueTask<SshKeyState> KeyStateAsync(ReadOnlyMemory<byte> socket, CancellationToken cancellationToken)
    {
        // getenv gives a C string, so a path is empty when its first byte is NUL
        if (socket.IsEmpty || socket.Span[0] == 0)
        {
            return SshKeyState.UNREACHABLE;
        }

        using Socket? agent = await ConnectAsync(
            address: new SshAgentSocketEndPoint(socket.Span),
            cancellationToken: cancellationToken
        );

        if (agent is null)
        {
            return SshKeyState.UNREACHABLE;
        }

        byte[]? reply = await ExchangeAsync(agent: agent, cancellationToken: cancellationToken);

        return reply is null ? SshKeyState.NO_KEYS : SshIdentitiesAnswer.Judge(reply);
    }

    private static async ValueTask<Socket?> ConnectAsync(
        SshAgentSocketEndPoint address,
        CancellationToken cancellationToken
    )
    {
        Socket? agent = null;

        try
        {
            agent = new(
                addressFamily: AddressFamily.Unix,
                socketType: SocketType.Stream,
                protocolType: ProtocolType.Unspecified
            );
            await agent.ConnectAsync(remoteEP: address, cancellationToken: cancellationToken);

            Socket connected = agent;
            agent = null;

            return connected;
        }
        catch (SocketException)
        {
            return null;
        }
        finally
        {
            agent?.Dispose();
        }
    }

    private static async ValueTask<byte[]?> ExchangeAsync(Socket agent, CancellationToken cancellationToken)
    {
        try
        {
            await SendAsync(agent: agent, cancellationToken: cancellationToken);

            byte[] header = new byte[sizeof(uint)];

            if (!await ReceiveAsync(agent: agent, buffer: header, cancellationToken: cancellationToken))
            {
                return null;
            }

            uint length = BinaryPrimitives.ReadUInt32BigEndian(header);

            if (length > SshIdentitiesAnswer.MaxReplyLength)
            {
                return null;
            }

            byte[] reply = new byte[length];

            return await ReceiveAsync(agent: agent, buffer: reply, cancellationToken: cancellationToken) ? reply : null;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    private static async ValueTask SendAsync(Socket agent, CancellationToken cancellationToken)
    {
        int sent = 0;

        while (sent < Request.Length)
        {
            sent += await agent.SendAsync(
                buffer: Request.AsMemory(sent),
                socketFlags: SocketFlags.None,
                cancellationToken: cancellationToken
            );
        }
    }

    // Fills the buffer, or returns false when the agent closes the connection first
    private static async ValueTask<bool> ReceiveAsync(Socket agent, byte[] buffer, CancellationToken cancellationToken)
    {
        int received = 0;

        while (received < buffer.Length)
        {
            int read = await agent.ReceiveAsync(
                buffer: buffer.AsMemory(received),
                socketFlags: SocketFlags.None,
                cancellationToken: cancellationToken
            );

            if (read == 0)
            {
                return false;
            }

            received += read;
        }

        return true;
    }
}
