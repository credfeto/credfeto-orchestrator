using System;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Agents;

// Preloads the default keys into the agent as ssh-add -q from OpenSSH 10.6p2 (built with OpenSSL and the internal
// security key provider) does when given no files, over the ssh-agent protocol in this process.
//
// It connects once (an empty socket, or a failed connect, is exit 2), then looks up the real user's home directory (no
// passwd entry is exit 1) and takes each of its .ssh/id_rsa, id_ecdsa, id_ecdsa_sk, id_ed25519, id_ed25519_sk and
// id_mldsa44_ed25519 in turn (the path cut to 4095 bytes, as snprintf into PATH_MAX cuts it); one that stat cannot find
// is skipped. A file that is found is read (ISshKeyFiles.ReadPrivateKey) and parsed (SshPrivateKeyFile) with the empty
// passphrase; a key that needs a passphrase fails, as it does for ssh-add with no terminal and an empty answer on its
// input. The key is sent with its comment (SSH2_AGENTC_ADD_IDENTITY, or SSH2_AGENTC_ADD_ID_CONSTRAINED with the
// sk-provider@openssh.com extension for a security key). Then the file's "-cert.pub" is looked for as
// sshkey_load_public looks (that file's text, then the same name with ".pub" added, then the public key inside it read
// as an openssh-key-v1 private key file); a certificate of the same public key as a plain key, not expired (its valid
// before plus five minutes' grace still ahead, with OpenSSH's unsigned arithmetic), is added too, the key with the
// certificate grafted on and, unless it never expires, the seconds it has left as a lifetime constraint. The
// certificate's outcome does not count. The exit status is 1 when any file found failed to be added or none was, else
// 0; a write to an agent that has closed the connection ends it there with 141, as SIGPIPE ends ssh-add.
public sealed class SshKeyPreloader : ISshKeyPreloader
{
    private const int PATH_MAX = 4096;
    private const ulong CERT_EXPIRY_GRACE = 5 * 60;
    private const ulong FOREVER = ulong.MaxValue;
    private const int KILLED_BY_SIGPIPE = 128 + 13;
    private const byte ADD_IDENTITY = 17;
    private const byte ADD_ID_CONSTRAINED = 25;
    private const byte CONSTRAIN_LIFETIME = 1;
    private const byte CONSTRAIN_EXTENSION = 255;

    private static readonly byte[][] DefaultFiles =
    [
        "/.ssh/id_rsa"u8.ToArray(),
        "/.ssh/id_ecdsa"u8.ToArray(),
        "/.ssh/id_ecdsa_sk"u8.ToArray(),
        "/.ssh/id_ed25519"u8.ToArray(),
        "/.ssh/id_ed25519_sk"u8.ToArray(),
        "/.ssh/id_mldsa44_ed25519"u8.ToArray(),
    ];

    private readonly ISshKeyFiles _files;

    public SshKeyPreloader(ISshKeyFiles files)
    {
        this._files = files;
    }

    public async ValueTask<int> PreloadAsync(
        ReadOnlyMemory<byte> socket,
        ReadOnlyMemory<byte> provider,
        CancellationToken cancellationToken
    )
    {
        // getenv gives a C string, so a path is empty when its first byte is NUL
        if (socket.IsEmpty || socket.Span[0] == 0)
        {
            return 2;
        }

        using SshAgentSession? agent = await SshAgentSession.ConnectAsync(
            socket: socket,
            cancellationToken: cancellationToken
        );

        if (agent is null)
        {
            return 2;
        }

        byte[]? home = this._files.HomeDirectory();

        if (home is null)
        {
            return 1;
        }

        int status = 0;
        int count = 0;

        foreach (byte[] file in DefaultFiles)
        {
            byte[] path = DefaultPath(home: home, file: file);

            if (!this._files.Exists(path))
            {
                continue;
            }

            SshAgentReply added = await this.AddFileAsync(
                agent: agent,
                path: path,
                provider: provider,
                cancellationToken: cancellationToken
            );

            switch (added)
            {
                case SshAgentReply.KILLED:
                    return KILLED_BY_SIGPIPE;
                case SshAgentReply.SUCCESS:
                    count++;

                    break;
                default:
                    status = 1;

                    break;
            }
        }

        return count == 0 ? 1 : status;
    }

    // The default file's path under the home directory (a C string), cut as snprintf into PATH_MAX bytes cuts it
    public static byte[] DefaultPath(ReadOnlySpan<byte> home, ReadOnlySpan<byte> file)
    {
        int nul = home.IndexOf((byte)0);
        byte[] path = [.. nul < 0 ? home : home[..nul], .. file];

        return path.Length < PATH_MAX ? path : path[..(PATH_MAX - 1)];
    }

    // add_file: SUCCESS when the key itself was added
    private async ValueTask<SshAgentReply> AddFileAsync(
        SshAgentSession agent,
        byte[] path,
        ReadOnlyMemory<byte> provider,
        CancellationToken cancellationToken
    )
    {
        byte[]? blob = this._files.ReadPrivateKey(path);

        if (
            blob is null
            || !SshPrivateKeyFile.TryRead(
                blob: blob,
                fileName: path,
                key: out SshPrivateKey? key,
                comment: out byte[] comment
            )
        )
        {
            return SshAgentReply.FAILED;
        }

        ReadOnlyMemory<byte>? skProvider = key.IsSecurityKey ? provider : (ReadOnlyMemory<byte>?)null;

        byte[] request = AddRequest(key: key, comment: comment, lifetime: 0, provider: skProvider);
        SshAgentReply added = await agent.RequestAsync(request: request, cancellationToken: cancellationToken);

        if (added == SshAgentReply.KILLED)
        {
            return added;
        }

        SshPublicKey? certificate = this.LoadPublicKey([.. path, .. "-cert.pub"u8]);

        if (
            certificate is null
            || !certificate.IsCertificate
            || key.IsCertificate
            || !certificate.Fields.SamePublic(key.Fields)
        )
        {
            return added;
        }

        long? lifetime = CertificateLifetime(validBefore: certificate.ValidBefore, now: this._files.Now());

        if (lifetime is null)
        {
            return added;
        }

        SshPrivateKey withCertificate = key.WithCertificate(certificate);
        byte[] certifiedRequest = AddRequest(
            key: withCertificate,
            comment: comment,
            lifetime: (uint)lifetime.Value,
            provider: skProvider
        );
        SshAgentReply certified = await agent.RequestAsync(
            request: certifiedRequest,
            cancellationToken: cancellationToken
        );

        return certified == SshAgentReply.KILLED ? certified : added;
    }

    // sshkey_load_public: the file's text, the file's name with ".pub" added, then the key in an openssh-key-v1 file
    private SshPublicKey? LoadPublicKey(byte[] path)
    {
        byte[]? text = this._files.ReadPublicKey(path);
        SshPublicKey? key = text is null ? null : SshPublicKeyFile.Read(text);

        if (key is not null)
        {
            return key;
        }

        text = this._files.ReadPublicKey([.. path, .. ".pub"u8]);
        key = text is null ? null : SshPublicKeyFile.Read(text);

        if (key is not null)
        {
            return key;
        }

        byte[]? blob = this._files.ReadFile(path);

        return blob is null ? null : SshOpenSshKeyFile.PublicKey(blob);
    }

    // check_cert_lifetime with no lifetime asked for: 0 for a certificate that never expires, null for an expired one,
    // else the seconds left with the grace, at most INT_MAX
    public static long? CertificateLifetime(ulong validBefore, long now)
    {
        if (validBefore == FOREVER)
        {
            return 0;
        }

        ulong clock = unchecked((ulong)now);
        ulong end = unchecked(validBefore + CERT_EXPIRY_GRACE);

        return clock > end ? null : (long)Math.Min(val1: end - clock, val2: int.MaxValue);
    }

    // ssh_add_identity_constrained: the key, its comment, then the lifetime and the provider when there are any
    private static byte[] AddRequest(SshPrivateKey key, byte[] comment, uint lifetime, ReadOnlyMemory<byte>? provider)
    {
        bool constrained = lifetime != 0 || provider is not null;
        byte kind = constrained ? ADD_ID_CONSTRAINED : ADD_IDENTITY;
        byte[] serialized = key.Serialize();
        SshWireWriter writer = new SshWireWriter().PutByte(kind).PutRaw(serialized).PutCString(comment);

        if (lifetime != 0)
        {
            _ = writer.PutByte(CONSTRAIN_LIFETIME).PutUInt32(lifetime);
        }

        if (provider is not null)
        {
            _ = writer
                .PutByte(CONSTRAIN_EXTENSION)
                .PutCString("sk-provider@openssh.com"u8)
                .PutCString(provider.Value.Span);
        }

        return writer.ToArray();
    }
}
