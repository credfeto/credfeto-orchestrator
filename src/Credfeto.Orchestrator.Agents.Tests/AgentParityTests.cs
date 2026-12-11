using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// Every case of the fixture files, put at a socket path as the bats file puts it: the tool must exit with the status
// the shell function returned (4 for its 2) and send only the identities request (none when nothing listens where
// ssh-add connects), or refuse the cases marked "refuses". Where the platform has no ML-DSA, a reply holding an
// ML-DSA-44 with ed25519 key (a CA's included) may be refused too
public sealed class AgentParityTests : TestBase
{
    private const int LONG_PATH_BYTES = 120;

    public static Task<TheoryData<string, int, string>> CasesAsync()
    {
        return AgentParityFixture.CaseNamesAsync();
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task TheQueryMatchesTheShellFunctionAsync(string file, int index, string name)
    {
        Assert.NotEmpty(name);
        CancellationToken cancellationToken = this.CancellationToken();
        AgentParityCase parity = await AgentParityFixture.CaseAsync(
            file: file,
            index: index,
            cancellationToken: cancellationToken
        );
        using TestDirectory directory = new();
        string socket = Path.Combine(path1: directory.Path, path2: "agent.sock");
        using FakeSshAgent? agent = StartAgent(parity: parity, directory: directory.Path, socket: ref socket);
        await using StringWriter error = new();
        string[] args = ["agent", "ssh-key-state", "--socket", socket];

        int status = agent is null
            ? await RunAsync(args: args, error: error, cancellationToken: cancellationToken)
            : await agent.WhileServingAsync(
                client: () => RunAsync(args: args, error: error, cancellationToken: cancellationToken),
                cancellationToken: cancellationToken
            );

        if (
            StringComparer.Ordinal.Equals(x: parity.Tool, y: "refuses")
            || status == AgentCommandRunner.Refused && !MLDsa.IsSupported && HoldsMlDsa(parity.Reply)
        )
        {
            Assert.Equal(expected: AgentCommandRunner.Refused, actual: status);

            return;
        }

        Assert.Equal(expected: parity.Status == 2 ? AgentCommandRunner.Unreachable : parity.Status, actual: status);
        Assert.Equal(expected: string.Empty, actual: error.ToString());

        if (agent is not null)
        {
            Assert.Equal(expected: parity.Status == 2 ? [] : ["000000010b"], actual: agent.Requests.ToArray());
        }
    }

    // The type name ssh-mldsa44-ed25519 then a 1344-byte key, as a plain key's or a CA's blob holds them
    private static bool HoldsMlDsa(string reply)
    {
        return reply.Contains(
            value: "000000137373682d6d6c64736134342d65643235353139" + "00000540",
            comparisonType: StringComparison.OrdinalIgnoreCase
        );
    }

    private static async Task<int> RunAsync(string[] args, StringWriter error, CancellationToken cancellationToken)
    {
        return await AgentCommandRunner
            .CreateDefault(rawArguments: static () => null)
            .RunAsync(args: args, error: error, cancellationToken: cancellationToken);
    }

    // A path of 120 bytes, the agent listening at its first 107, where ssh-add connects
    private static FakeSshAgent LongPathAgent(AgentParityCase parity, string directory, out string socket)
    {
        socket = Path.Combine(
            path1: directory,
            path2: new string(c: 'x', count: LONG_PATH_BYTES - directory.Length - 1)
        );

        return FakeSshAgent.StartAt(
            path: socket[..SshAgentSocketEndPoint.MaxPathBytes],
            reply: Convert.FromHexString(parity.Reply)
        );
    }

    private static FakeSshAgent? StartAgent(AgentParityCase parity, string directory, ref string socket)
    {
        switch (parity.Agent)
        {
            case "reply":
                return FakeSshAgent.Start(directory: directory, reply: Convert.FromHexString(parity.Reply));
            case "file":
                File.WriteAllBytes(path: socket, bytes: []);

                return null;
            case "directory":
                Directory.CreateDirectory(socket);

                return null;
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

                return null;
            case "long-path":
                socket = Path.Combine(path1: directory, path2: new string(c: 'x', count: 120));

                return null;
            case "long-path-agent":
                return LongPathAgent(parity: parity, directory: directory, socket: out socket);
            case "at-name":
                socket = "@agent-" + Guid.NewGuid().ToString("N") + ".sock";

                return FakeSshAgent.StartAsSshAddConnects(path: socket, reply: Convert.FromHexString(parity.Reply));
            case "at-abstract":
                string name = "agent-" + Guid.NewGuid().ToString("N");
                socket = "@" + name;

                return FakeSshAgent.StartAbstract(name: name, reply: Convert.FromHexString(parity.Reply));
            case "empty":
                socket = string.Empty;

                return null;
            case "missing":
                return null;
            default:
                throw new InvalidOperationException("Unknown agent kind " + parity.Agent);
        }
    }
}
