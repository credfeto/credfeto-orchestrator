using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// What ssh-add -q does before and around the keys the parity fixture cannot show: no agent, no user, no files, an agent
// that hangs up, the path cut at PATH_MAX and the certificate's lifetime arithmetic
public sealed class SshKeyPreloaderTests : TestBase
{
    private const string HOME = "/home/someone";
    private const long NOW = 1_767_000_000;

    private static readonly byte[] Internal = "internal"u8.ToArray();

    private static readonly string[] DefaultOrder =
    [
        "id_rsa",
        "id_ecdsa",
        "id_ecdsa_sk",
        "id_ed25519",
        "id_ed25519_sk",
        "id_mldsa44_ed25519",
    ];

    [Fact]
    public async Task AnEmptySocketIsUnreachableAsync()
    {
        FakeSshKeyFiles files = new(home: HOME, now: NOW);

        Assert.Equal(
            expected: 2,
            actual: await new SshKeyPreloader(files).PreloadAsync(
                socket: ReadOnlyMemory<byte>.Empty,
                provider: Internal,
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Equal(
            expected: 2,
            actual: await new SshKeyPreloader(files).PreloadAsync(
                socket: "\0/tmp/x"u8.ToArray(),
                provider: Internal,
                cancellationToken: this.CancellationToken()
            )
        );
    }

    [Fact]
    public async Task NothingListeningIsUnreachableAsync()
    {
        using TestDirectory directory = new();
        FakeSshKeyFiles files = new(home: HOME, now: NOW);

        int status = await new SshKeyPreloader(files).PreloadAsync(
            socket: Encoding.UTF8.GetBytes(Path.Combine(path1: directory.Path, path2: "missing.sock")),
            provider: Internal,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 2, actual: status);
    }

    [Fact]
    public async Task NoPasswdEntryAddsNothingAsync()
    {
        SshKeyPreloadParityCase parity = await SshKeyPreloadParityFixture.CaseAsync(
            index: 0,
            cancellationToken: this.CancellationToken()
        );
        FakeSshKeyFiles files = new(home: null, now: NOW);
        files.Add(path: HOME + "/.ssh/id_ed25519", content: parity.Files[0].Content);

        (int status, string[] requests) = await this.RunAsync(files: files, close: false);

        Assert.Equal(expected: 1, actual: status);
        Assert.Empty(requests);
    }

    [Fact]
    public async Task NoDefaultFilesIsAFailureAsync()
    {
        FakeSshKeyFiles files = new(home: HOME, now: NOW);
        files.Add(path: HOME + "/.ssh/id_dsa", content: [1, 2, 3]);

        (int status, string[] requests) = await this.RunAsync(files: files, close: false);

        Assert.Equal(expected: 1, actual: status);
        Assert.Empty(requests);
        Assert.Empty(files.Read);
    }

    [Fact]
    public async Task TheDefaultFilesAreTriedInOrderAsync()
    {
        FakeSshKeyFiles files = new(home: HOME, now: NOW);

        foreach (string name in DefaultOrder.Reverse())
        {
            files.Add(path: HOME + "/.ssh/" + name, content: [1, 2, 3]);
        }

        (int status, _) = await this.RunAsync(files: files, close: false);

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(
            expected: [.. DefaultOrder.Select(name => HOME + "/.ssh/" + name)],
            actual: files.Read,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AnAgentThatHangsUpEndsThePreloadAsSigpipeDoesAsync()
    {
        SshKeyPreloadParityCase parity = await SshKeyPreloadParityFixture.CaseAsync(
            index: 0,
            cancellationToken: this.CancellationToken()
        );
        CancellationToken cancellationToken = this.CancellationToken();
        using TestDirectory directory = new();
        using RecordingSshAgent agent = new(
            path: Path.Combine(path1: directory.Path, path2: "agent.sock"),
            reply: [6],
            close: true
        );
        FakeSshKeyFiles files = new(home: HOME, now: NOW)
        {
            OnLookup = () => agent.Closed.Wait(timeout: TimeSpan.FromSeconds(10), cancellationToken: cancellationToken),
        };
        files.Add(path: HOME + "/.ssh/id_rsa", content: parity.Files[0].Content);
        files.Add(path: HOME + "/.ssh/id_ed25519", content: parity.Files[0].Content);

        int status = await agent.WhileServingAsync(async () =>
            await new SshKeyPreloader(files).PreloadAsync(
                socket: Encoding.UTF8.GetBytes(agent.Path),
                provider: Internal,
                cancellationToken: cancellationToken
            )
        );

        Assert.Equal(expected: 141, actual: status);
        Assert.Equal(expected: [HOME + "/.ssh/id_rsa"], actual: files.Read);
    }

    [Fact]
    public static void ThePathIsCutAtPathMax()
    {
        byte[] home = Encoding.ASCII.GetBytes(new string(c: 'h', count: 4090));

        byte[] path = SshKeyPreloader.DefaultPath(home: home, file: "/.ssh/id_ed25519"u8.ToArray());

        Assert.Equal(expected: 4095, actual: path.Length);
        Assert.Equal(expected: "/.ssh", actual: Encoding.ASCII.GetString(path.AsSpan(4090)));
    }

    [Fact]
    public static void AHomeIsACString()
    {
        byte[] path = SshKeyPreloader.DefaultPath(home: "/h\0ome"u8.ToArray(), file: "/.ssh/id_rsa"u8.ToArray());

        Assert.Equal(expected: "/h/.ssh/id_rsa", actual: Encoding.ASCII.GetString(path));
    }

    [Theory]
    [InlineData(ulong.MaxValue, NOW, 0L)]
    [InlineData(1_767_000_100UL, NOW, 400L)]
    [InlineData(1_766_999_700UL, NOW, 0L)]
    [InlineData(1_766_999_699UL, NOW, null)]
    [InlineData(ulong.MaxValue - 100, NOW, null)]
    [InlineData(ulong.MaxValue - 299, NOW, null)]
    [InlineData(ulong.MaxValue - 300, NOW, 2_147_483_647L)]
    [InlineData(ulong.MaxValue - 301, NOW, 2_147_483_647L)]
    public static void TheCertificateLifetimeIsOpenSshArithmetic(ulong validBefore, long now, long? lifetime)
    {
        Assert.Equal(
            expected: lifetime,
            actual: SshKeyPreloader.CertificateLifetime(validBefore: validBefore, now: now)
        );
    }

    private async Task<(int Status, string[] Requests)> RunAsync(FakeSshKeyFiles files, bool close)
    {
        using TestDirectory directory = new();
        using RecordingSshAgent agent = new(
            path: Path.Combine(path1: directory.Path, path2: "agent.sock"),
            reply: [6],
            close: close
        );
        CancellationToken cancellationToken = this.CancellationToken();

        int status = await agent.WhileServingAsync(async () =>
            await new SshKeyPreloader(files).PreloadAsync(
                socket: Encoding.UTF8.GetBytes(agent.Path),
                provider: Internal,
                cancellationToken: cancellationToken
            )
        );

        return (status, [.. agent.Requests]);
    }
}
