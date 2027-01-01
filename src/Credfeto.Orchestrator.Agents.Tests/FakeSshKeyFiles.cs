using System;
using System.Collections.Generic;
using System.Text;

namespace Credfeto.Orchestrator.Agents.Tests;

// Files by path, each with its mode, owned by the real user: a private key whose mode gives the group or others
// anything cannot be read, as sshkey_perm_ok refuses it. Home is null for a user with no passwd entry. OnLookup runs
// when the home directory is looked up, after the agent is connected.
internal sealed class FakeSshKeyFiles : ISshKeyFiles
{
    private const int GROUP_AND_OTHER_BITS = 0x3F;

    private readonly Dictionary<string, (byte[] Content, int Mode)> _files = [with(StringComparer.Ordinal)];

    public FakeSshKeyFiles(string? home, long now)
    {
        this.Home = home;
        this.Clock = now;
    }

    public string? Home { get; }

    public long Clock { get; set; }

    public Action? OnLookup { get; init; }

    public List<string> Read { get; } = [];

    public void Add(string path, byte[] content, int mode = 0x180)
    {
        this._files[path] = (content, mode);
    }

    public byte[]? HomeDirectory()
    {
        this.OnLookup?.Invoke();

        return this.Home is null ? null : Encoding.UTF8.GetBytes(this.Home);
    }

    public bool Exists(ReadOnlySpan<byte> path)
    {
        return this._files.ContainsKey(Encoding.UTF8.GetString(path));
    }

    public byte[]? ReadPrivateKey(ReadOnlySpan<byte> path)
    {
        string name = Encoding.UTF8.GetString(path);
        this.Read.Add(name);

        return
            this._files.TryGetValue(key: name, value: out (byte[] Content, int Mode) file)
            && (file.Mode & GROUP_AND_OTHER_BITS) == 0
            ? file.Content
            : null;
    }

    public byte[]? ReadFile(ReadOnlySpan<byte> path)
    {
        return this._files.TryGetValue(key: Encoding.UTF8.GetString(path), value: out (byte[] Content, int Mode) file)
            ? file.Content
            : null;
    }

    public byte[]? ReadPublicKey(ReadOnlySpan<byte> path)
    {
        return this.ReadFile(path);
    }

    public long Now()
    {
        return this.Clock;
    }
}
