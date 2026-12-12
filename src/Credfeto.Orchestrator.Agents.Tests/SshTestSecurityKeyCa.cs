using System;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Credfeto.Orchestrator.Agents.Tests;

// Security key CAs as a FIDO token and ssh-keygen sign: an sk-ed25519 CA (SshTestEd25519) or an sk-ecdsa P-256 CA
// (.NET ECDsa) with an application, signing SHA-256(application) || flags || counter || extensions || message hash.
// The wire forms are left to the tests, which break them field by field.
internal sealed class SshTestSecurityKeyCa : IDisposable
{
    public const string Ed25519Type = "sk-ssh-ed25519@openssh.com";
    public const string EcdsaType = "sk-ecdsa-sha2-nistp256@openssh.com";
    public const string WebauthnType = "webauthn-sk-ecdsa-sha2-nistp256@openssh.com";

    private readonly SshTestEd25519 _ed25519 = new(7);
    private readonly SshTestEcdsaCa _ecdsa = new(256);

    public BigInteger Order => this._ecdsa.Order;

    public void Dispose()
    {
        this._ecdsa.Dispose();
    }

    // The sk-ed25519 CA key's blob: its type, its 32 bytes and its application (a C string, written as given)
    public byte[] Ed25519Key(byte[] application, string type = Ed25519Type)
    {
        return [.. SshWire.Str(type), .. SshWire.Str(this._ed25519.PublicKey), .. SshWire.Str(application)];
    }

    // The sk-ecdsa CA key's blob: its type, its curve, its point and its application
    public byte[] EcdsaKey(byte[] application, string type = EcdsaType)
    {
        byte[] plain = this._ecdsa.PublicKey();
        int typeLength = SshWire.Str(this._ecdsa.Type).Length;

        return [.. SshWire.Str(type), .. plain[typeLength..], .. SshWire.Str(application)];
    }

    // What the token signs
    public static byte[] Message(string application, byte flags, uint counter, byte[] extensions, byte[] messageHash)
    {
        return
        [
            .. SHA256.HashData(Encoding.UTF8.GetBytes(application)),
            flags,
            .. SshWire.U32(counter),
            .. extensions,
            .. messageHash,
        ];
    }

    public byte[] SignEd25519(byte[] message)
    {
        return this._ed25519.Sign(message);
    }

    // The r and s mpints over the message, hashed with SHA-256
    public byte[] SignEcdsa(byte[] message)
    {
        return this._ecdsa.Mpints(message);
    }

    // r and s over the message with s changed
    public byte[] SignEcdsa(byte[] message, Func<BigInteger, BigInteger> changeS)
    {
        (BigInteger r, BigInteger s) = this._ecdsa.Numbers(message);

        return [.. SshWire.Mpint(SshWire.Magnitude(r)), .. SshWire.Mpint(SshWire.Magnitude(changeS(s)))];
    }
}
