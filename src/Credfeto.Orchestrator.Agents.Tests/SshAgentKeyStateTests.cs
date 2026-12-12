using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

public sealed class SshAgentKeyStateTests : TestBase
{
    [Fact]
    public async Task TheAgentIsSentOnlyTheIdentitiesRequestAsync()
    {
        using TestDirectory directory = new();
        using FakeSshAgent agent = FakeSshAgent.Start(
            directory: directory.Path,
            reply: Framed(SshWire.Answer(1, SshWire.Entry(SshWire.Ed25519())))
        );

        SshKeyState state = await AskAsync(agent: agent, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SshKeyState.KEYS, actual: state);
        Assert.Equal(expected: ["000000010b"], actual: agent.Requests.ToArray());
    }

    [Theory]
    [InlineData(256)]
    [InlineData(384)]
    [InlineData(521)]
    public async Task AnAgentHoldingAnEcdsaKeyHasKeysAsync(int bits)
    {
        using TestDirectory directory = new();
        using FakeSshAgent agent = FakeSshAgent.Start(
            directory: directory.Path,
            reply: Framed(SshWire.Answer(1, SshWire.Entry(SshWire.Ecdsa(bits))))
        );

        SshKeyState state = await AskAsync(agent: agent, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SshKeyState.KEYS, actual: state);
    }

    [Fact]
    public async Task AnAgentHoldingOnlyKeysOfUnknownTypesHasKeysAsync()
    {
        using TestDirectory directory = new();
        using FakeSshAgent agent = FakeSshAgent.Start(
            directory: directory.Path,
            reply: Framed(SshWire.Answer(1, SshWire.Entry(SshWire.Ed25519(type: "ssh-dss"))))
        );

        SshKeyState state = await AskAsync(agent: agent, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SshKeyState.KEYS, actual: state);
    }

    [Fact]
    public async Task AnAgentHoldingACertificateWithAGarbageSecurityKeySignatureHasNoKeysAsync()
    {
        byte[] authority = [.. SshWire.Ed25519(type: "sk-ssh-ed25519@openssh.com"), .. SshWire.Str("ssh:")];
        byte[] certificate = new SshTestCertificate(authority).Blob(SshWire.Str("sk-ssh-ed25519@openssh.com"));
        using TestDirectory directory = new();
        using FakeSshAgent agent = FakeSshAgent.Start(
            directory: directory.Path,
            reply: Framed(SshWire.Answer(1, SshWire.Entry(certificate)))
        );

        SshKeyState state = await AskAsync(agent: agent, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: state);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0000")]
    [InlineData("00000000")]
    [InlineData("0000000a0c0000")]
    [InlineData("00040001")]
    [InlineData("ffffffff")]
    [InlineData("0000000100")]
    public async Task AnAgentThatClosesEarlyOrSendsTooMuchHasNoKeysAsync(string reply)
    {
        using TestDirectory directory = new();
        using FakeSshAgent agent = FakeSshAgent.Start(directory: directory.Path, reply: Convert.FromHexString(reply));

        SshKeyState state = await AskAsync(agent: agent, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: state);
    }

    [Fact]
    public async Task AReplyOfExactlyTheLimitIsReadAsync()
    {
        using TestDirectory directory = new();
        byte[] answer = SshWire.Answer(1, SshWire.Entry(SshWire.Ed25519()));
        byte[] reply = [.. answer, .. new byte[(int)SshIdentitiesAnswer.MaxReplyLength - answer.Length]];
        using FakeSshAgent agent = FakeSshAgent.Start(directory: directory.Path, reply: Framed(reply));

        SshKeyState state = await AskAsync(agent: agent, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SshKeyState.KEYS, actual: state);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("file")]
    [InlineData("directory")]
    [InlineData("stale")]
    public async Task NothingToConnectToIsUnreachableAsync(string kind)
    {
        using TestDirectory directory = new();
        string socket = Path.Combine(path1: directory.Path, path2: "agent.sock");

        switch (kind)
        {
            case "file":
                await File.WriteAllTextAsync(
                    path: socket,
                    contents: string.Empty,
                    cancellationToken: this.CancellationToken()
                );

                break;
            case "directory":
                Directory.CreateDirectory(socket);

                break;
            case "stale":
                using (
                    Socket bound = new(
                        addressFamily: AddressFamily.Unix,
                        socketType: SocketType.Stream,
                        protocolType: ProtocolType.Unspecified
                    )
                )
                {
                    bound.Bind(new UnixDomainSocketEndPoint(socket));
                }

                break;
        }

        SshKeyState state = await AskAsync(socket: socket, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SshKeyState.UNREACHABLE, actual: state);
    }

    [Theory]
    [InlineData("")]
    [InlineData("00")]
    [InlineData("002f746d70")]
    public async Task AnEmptyPathIsUnreachableAsync(string hex)
    {
        SshKeyState state = await new SshAgentKeyState().KeyStateAsync(
            socket: Convert.FromHexString(hex),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: SshKeyState.UNREACHABLE, actual: state);
    }

    [Fact]
    public async Task APathOfExactlyTheLimitIsTriedAsync()
    {
        string socket = "/tmp/" + new string(c: 'x', count: 102);

        SshKeyState state = await AskAsync(socket: socket, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SshKeyState.UNREACHABLE, actual: state);
    }

    // ssh-add copies only 107 bytes of the path into the socket address, so a longer path reaches the agent there
    [Fact]
    public async Task APathLongerThanASocketAddressReachesTheAgentAtItsFirst107BytesAsync()
    {
        using TestDirectory directory = new();
        string prefix = Path.Combine(
            path1: directory.Path,
            path2: new string(c: 'x', count: SshAgentSocketEndPoint.MaxPathBytes - directory.Path.Length - 1)
        );
        using FakeSshAgent agent = FakeSshAgent.StartAt(
            path: prefix,
            reply: Framed(SshWire.Answer(1, SshWire.Entry(SshWire.Ed25519())))
        );

        SshKeyState state = await agent.WhileServingAsync(
            client: () => AskAsync(socket: prefix + "yyyyyyyyyyyyy", cancellationToken: this.CancellationToken()),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: SshKeyState.KEYS, actual: state);
        Assert.Equal(expected: ["000000010b"], actual: agent.Requests.ToArray());
    }

    // A leading @ makes UnixDomainSocketEndPoint name an abstract socket; for ssh-add it is a file in the current
    // directory, so the agent is put there for the test (under a name no other test uses) and removed after
    [Fact]
    public async Task APathStartingWithAtIsAFileInTheCurrentDirectoryAsync()
    {
        string name = "@agent-" + Guid.NewGuid().ToString("N") + ".sock";
        string path = Path.Combine(path1: Environment.CurrentDirectory, path2: name);

        try
        {
            using FakeSshAgent agent = FakeSshAgent.StartAsSshAddConnects(
                path: name,
                reply: Framed(SshWire.Answer(1, SshWire.Entry(SshWire.Ed25519())))
            );

            SshKeyState state = await agent.WhileServingAsync(
                client: () => AskAsync(socket: name, cancellationToken: this.CancellationToken()),
                cancellationToken: this.CancellationToken()
            );

            Assert.Equal(expected: SshKeyState.KEYS, actual: state);
            Assert.True(File.Exists(path), userMessage: "The agent's socket should be a file");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task APathStartingWithAtNeverReachesAnAbstractSocketAsync()
    {
        string name = "agent-" + Guid.NewGuid().ToString("N");
        using FakeSshAgent agent = FakeSshAgent.StartAbstract(
            name: name,
            reply: Framed(SshWire.Answer(1, SshWire.Entry(SshWire.Ed25519())))
        );

        SshKeyState state = await agent.WhileServingAsync(
            client: () => AskAsync(socket: "@" + name, cancellationToken: this.CancellationToken()),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: SshKeyState.UNREACHABLE, actual: state);
        Assert.Empty(agent.Requests);
    }

    [Fact]
    public async Task ACancelledQueryStopsAsync()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        using TestDirectory directory = new();
        using FakeSshAgent agent = FakeSshAgent.Start(directory: directory.Path, reply: []);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AskAsync(agent: agent, cancellationToken: cancelled.Token)
        );
    }

    private static Task<SshKeyState> AskAsync(FakeSshAgent agent, CancellationToken cancellationToken)
    {
        return agent.WhileServingAsync(
            client: () => AskAsync(socket: agent.Path, cancellationToken: cancellationToken),
            cancellationToken: cancellationToken
        );
    }

    private static async Task<SshKeyState> AskAsync(string socket, CancellationToken cancellationToken)
    {
        return await new SshAgentKeyState().KeyStateAsync(
            socket: Encoding.UTF8.GetBytes(socket),
            cancellationToken: cancellationToken
        );
    }

    private static byte[] Framed(byte[] reply)
    {
        return [.. SshWire.U32((uint)reply.Length), .. reply];
    }
}
