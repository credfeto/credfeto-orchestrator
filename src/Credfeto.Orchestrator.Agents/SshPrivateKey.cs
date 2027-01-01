using System;

namespace Credfeto.Orchestrator.Agents;

// A private key as ssh-add holds it once its file is read: the public half (SshKeyFields), the certificate blob when the
// key is a certificate, and the private fields as the type's serialize_private writes them after any public fields (the
// ed25519 secret key; a security key's application, flags, key handle and reserved bytes; the ECDSA private exponent;
// the RSA d, iqmp, p and q; the ML-DSA-44 with ed25519 seed). Serialize writes it as sshkey_private_serialize does: the
// type's name, then for a plain key its public fields, for a certificate the certificate blob and (ed25519 and security
// key ed25519 only) the ed25519 key, then the private fields.
internal sealed class SshPrivateKey
{
    private readonly byte[]? _certificate;
    private readonly byte[] _secret;

    public SshPrivateKey(SshKeyFields fields, byte[] secret, byte[]? certificate)
    {
        this.Fields = fields;
        this._secret = secret;
        this._certificate = certificate;
    }

    public SshKeyFields Fields { get; }

    public bool IsCertificate => this._certificate is not null;

    public ReadOnlySpan<byte> Certificate => this._certificate;

    public bool IsSecurityKey => SshKeyNames.IsSecurityKey(this.Fields.Type);

    // sshkey_to_certified then sshkey_cert_copy: the plain key with the certificate's blob grafted on
    public SshPrivateKey WithCertificate(SshPublicKey certificate)
    {
        return new(fields: this.Fields, secret: this._secret, certificate: certificate.Certificate.ToArray());
    }

    // sshkey_equal: the same type, certificate or not, the same certificate blob, and the same public key
    public bool IsSameKey(SshPublicKey key)
    {
        return key.IsCertificate == this.IsCertificate
            && key.Certificate.SequenceEqual(this.Certificate)
            && key.Fields.SamePublic(this.Fields);
    }

    public byte[] Serialize()
    {
        SshWireWriter writer = new();

        if (this._certificate is null)
        {
            _ = writer.PutCString(SshKeyNames.Plain(this.Fields.Type)).PutRaw(this.Fields.Serialized);
        }
        else
        {
            _ = writer.PutCString(SshKeyNames.Certified(this.Fields.Type)).PutString(this._certificate);

            if (this.Fields.Type is SshKeyType.ED25519 or SshKeyType.ED25519_SK)
            {
                _ = writer.PutRaw(this.Fields.Serialized);
            }
        }

        return writer.PutRaw(this._secret).ToArray();
    }
}
