using System;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The preload's reads of real files (slice 138 of 140): a private key the user owns must give the group and others
// nothing, as sshkey_perm_ok asks; the public key and the key read for its public half have no such check
[SupportedOSPlatform("linux")]
public sealed class UnixSshKeyFilesTests : TestBase, IDisposable
{
    private static readonly byte[] Content = "key bytes\n"u8.ToArray();

    private readonly UnixSshKeyFiles _files = new(TimeProvider.System);
    private readonly string _root;

    public UnixSshKeyFilesTests()
    {
        this._root = Directory.CreateTempSubdirectory("s138-").FullName;
    }

    public void Dispose()
    {
        Directory.Delete(path: this._root, recursive: true);
    }

    [Fact]
    public async Task AKeyOnlyItsOwnerCanReadIsReadAsync()
    {
        byte[] path = await this.WriteAsync(name: "id_ed25519", mode: UnixFileMode.UserRead | UnixFileMode.UserWrite);

        Assert.Equal(expected: Content, actual: this._files.ReadPrivateKey(path));
        Assert.True(condition: this._files.Exists(path), userMessage: "the key is there");
    }

    [Fact]
    public async Task AKeyTheGroupCanReadIsNotReadAsync()
    {
        byte[] path = await this.WriteAsync(name: "id_ed25519", mode: UnixFileMode.UserRead | UnixFileMode.GroupRead);

        Assert.Null(this._files.ReadPrivateKey(path));
        Assert.Equal(expected: Content, actual: this._files.ReadFile(path));
        Assert.Equal(expected: Content, actual: this._files.ReadPublicKey(path));
    }

    [Fact]
    public void AMissingFileIsNotThere()
    {
        byte[] path = Encoding.UTF8.GetBytes(Path.Combine(path1: this._root, path2: "missing"));

        Assert.False(condition: this._files.Exists(path), userMessage: "nothing is there");
        Assert.Null(this._files.ReadPrivateKey(path));
        Assert.Null(this._files.ReadFile(path));
        Assert.Null(this._files.ReadPublicKey(path));
    }

    [Fact]
    public void ADirectoryIsNoKey()
    {
        byte[] path = Encoding.UTF8.GetBytes(this._root);

        Assert.True(condition: this._files.Exists(path), userMessage: "the directory is there");
        Assert.Null(this._files.ReadFile(path));
        Assert.Equal(expected: [], actual: this._files.ReadPublicKey(path));
    }

    [Fact]
    public void TheRealUserHasAHome()
    {
        byte[]? home = this._files.HomeDirectory();

        Assert.NotNull(home);
        Assert.True(
            condition: Directory.Exists(Encoding.UTF8.GetString(home)),
            userMessage: "the home directory exists"
        );
    }

    private async Task<byte[]> WriteAsync(string name, UnixFileMode mode)
    {
        string path = Path.Combine(path1: this._root, path2: name);
        await File.WriteAllBytesAsync(path: path, bytes: Content, cancellationToken: this.CancellationToken());
        File.SetUnixFileMode(path: path, mode: mode);

        return Encoding.UTF8.GetBytes(path);
    }
}
