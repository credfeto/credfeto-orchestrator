using System;

namespace Credfeto.Orchestrator.Agents;

// The public half of a key as OpenSSH holds it once read: its plain type, what sshkey_equal_public compares (the
// ed25519 or ML-DSA-44 with ed25519 key bytes, the ECDSA point on the type's curve, the RSA exponent and modulus, and a
// security key's application too), and the public fields as sshkey_private_serialize writes them for a plain key (the
// key bytes; the curve's name and the point; the modulus then the exponent). Ed25519Key is the ed25519 key of an
// ed25519 or security key ed25519 key, Application a security key's, Modulus an RSA key's without its leading zero bytes.
internal sealed class SshKeyFields
{
    private readonly byte[] _identity;
    private readonly byte[] _serialized;

    private SshKeyFields(SshKeyType type, byte[] identity, byte[] serialized)
    {
        this.Type = type;
        this._identity = identity;
        this._serialized = serialized;
    }

    public SshKeyType Type { get; }

    public byte[]? Ed25519Key { get; private init; }

    public byte[]? Application { get; private init; }

    public byte[]? Modulus { get; private init; }

    public ReadOnlySpan<byte> Serialized => this._serialized;

    public static SshKeyFields Ed25519(SshKeyType type, ReadOnlySpan<byte> key, ReadOnlySpan<byte> application)
    {
        byte[] serialized = new SshWireWriter().PutString(key).ToArray();

        return type == SshKeyType.ED25519_SK
            ? new(
                type: type,
                identity: new SshWireWriter().PutString(key).PutString(application).ToArray(),
                serialized: serialized
            )
            {
                Ed25519Key = key.ToArray(),
                Application = application.ToArray(),
            }
            : new(type: type, identity: key.ToArray(), serialized: serialized) { Ed25519Key = key.ToArray() };
    }

    public static SshKeyFields MlDsa(ReadOnlySpan<byte> key)
    {
        return new(
            type: SshKeyType.MLDSA44_ED25519,
            identity: key.ToArray(),
            serialized: new SshWireWriter().PutString(key).ToArray()
        );
    }

    public static SshKeyFields Ecdsa(SshKeyType type, ReadOnlySpan<byte> point, ReadOnlySpan<byte> application)
    {
        SshEcdsaCurve curve = SshKeyNames.Curve(type) ?? throw new ArgumentOutOfRangeException(nameof(type));
        byte[] serialized = new SshWireWriter().PutCString(curve.Name).PutString(point).ToArray();

        return type == SshKeyType.ECDSA_SK_P256
            ? new(
                type: type,
                identity: new SshWireWriter().PutString(point).PutString(application).ToArray(),
                serialized: serialized
            )
            {
                Application = application.ToArray(),
            }
            : new(type: type, identity: point.ToArray(), serialized: serialized);
    }

    public static SshKeyFields Rsa(ReadOnlySpan<byte> exponent, ReadOnlySpan<byte> modulus)
    {
        return new(
            type: SshKeyType.RSA,
            identity: new SshWireWriter().PutBignum(exponent).PutBignum(modulus).ToArray(),
            serialized: new SshWireWriter().PutBignum(modulus).PutBignum(exponent).ToArray()
        )
        {
            Modulus = Trimmed(modulus),
        };
    }

    // sshkey_equal_public: the same type (the same curve for ECDSA) and the same public key
    public bool SamePublic(SshKeyFields other)
    {
        return this.Type == other.Type && this._identity.AsSpan().SequenceEqual(other._identity);
    }

    private static byte[] Trimmed(ReadOnlySpan<byte> magnitude)
    {
        int first = magnitude.IndexOfAnyExcept((byte)0);

        return first < 0 ? [] : magnitude[first..].ToArray();
    }
}
