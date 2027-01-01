using System;
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Agents;

// One connection to an ssh-agent, as ssh-add holds one for all its requests (ssh_request_reply_decode): each request
// is sent with its length in front, then the reply's length is read (over 256 KiB fails without reading the body, as
// OpenSSH leaves it) and the reply; a reply of SSH_AGENT_SUCCESS succeeds, any other (a failure, an empty or short reply,
// the agent closing) fails that request. Writing to an agent that has closed its end kills ssh-add with SIGPIPE, which
// ends the whole run: that answer is KILLED.
internal sealed class SshAgentSession : IDisposable
{
    private const byte AGENT_SUCCESS = 6;

    private readonly Socket _socket;

    private SshAgentSession(Socket socket)
    {
        this._socket = socket;
    }

    public static async ValueTask<SshAgentSession?> ConnectAsync(
        ReadOnlyMemory<byte> socket,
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
            await agent.ConnectAsync(
                remoteEP: new SshAgentSocketEndPoint(socket.Span),
                cancellationToken: cancellationToken
            );

            SshAgentSession connected = new(agent);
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

    public async ValueTask<SshAgentReply> RequestAsync(byte[] request, CancellationToken cancellationToken)
    {
        byte[] message = new byte[sizeof(uint) + request.Length];
        BinaryPrimitives.WriteUInt32BigEndian(destination: message, value: (uint)request.Length);
        request.CopyTo(message.AsSpan(sizeof(uint)));

        try
        {
            await this.SendAsync(message: message, cancellationToken: cancellationToken);
        }
        catch (SocketException exception) when (exception.SocketErrorCode == SocketError.Shutdown)
        {
            return SshAgentReply.KILLED;
        }
        catch (SocketException)
        {
            return SshAgentReply.FAILED;
        }

        try
        {
            return await this.ReceiveAsync(cancellationToken) ? SshAgentReply.SUCCESS : SshAgentReply.FAILED;
        }
        catch (SocketException)
        {
            return SshAgentReply.FAILED;
        }
    }

    public void Dispose()
    {
        this._socket.Dispose();
    }

    private async ValueTask SendAsync(byte[] message, CancellationToken cancellationToken)
    {
        int sent = 0;

        while (sent < message.Length)
        {
            sent += await this._socket.SendAsync(
                buffer: message.AsMemory(sent),
                socketFlags: SocketFlags.None,
                cancellationToken: cancellationToken
            );
        }
    }

    private async ValueTask<bool> ReceiveAsync(CancellationToken cancellationToken)
    {
        byte[] header = new byte[sizeof(uint)];

        if (!await this.FillAsync(buffer: header, cancellationToken: cancellationToken))
        {
            return false;
        }

        uint length = BinaryPrimitives.ReadUInt32BigEndian(header);

        if (length > SshIdentitiesAnswer.MaxReplyLength)
        {
            return false;
        }

        byte[] reply = new byte[length];

        return await this.FillAsync(buffer: reply, cancellationToken: cancellationToken)
            && reply.Length > 0
            && reply[0] == AGENT_SUCCESS;
    }

    private async ValueTask<bool> FillAsync(byte[] buffer, CancellationToken cancellationToken)
    {
        int received = 0;

        while (received < buffer.Length)
        {
            int read = await this._socket.ReceiveAsync(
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
