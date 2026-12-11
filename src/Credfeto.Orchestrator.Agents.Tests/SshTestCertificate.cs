using System.Linq;

namespace Credfeto.Orchestrator.Agents.Tests;

// A certificate blob for the tests, field by field in the ssh wire format (each field holds its own framing, so a test
// can break it): by default an ed25519 user certificate for the key of 32 0x01 bytes, nonce "nonce", serial 1, key id
// "id", the one principal "user", valid from 0 to the largest uint64, no options or extensions, from the CA given
internal sealed class SshTestCertificate
{
    public const int Type = 0;
    public const int Nonce = 1;
    public const int Key = 2;
    public const int Serial = 3;
    public const int CertificateType = 4;
    public const int KeyId = 5;
    public const int Principals = 6;
    public const int Validity = 7;
    public const int Options = 8;
    public const int Extensions = 9;
    public const int Reserved = 10;
    public const int Authority = 11;

    private readonly byte[][] _fields;

    public SshTestCertificate(byte[] authority)
        : this([
            SshWire.Str("ssh-ed25519-cert-v01@openssh.com"),
            SshWire.Str("nonce"),
            SshWire.Str([.. Enumerable.Repeat(element: (byte)1, count: 32)]),
            SshWire.U64(1),
            SshWire.U32(1),
            SshWire.Str("id"),
            SshWire.Str(SshWire.Str("user")),
            [.. SshWire.U64(0), .. SshWire.U64(ulong.MaxValue)],
            SshWire.Str([]),
            SshWire.Str([]),
            SshWire.Str([]),
            SshWire.Str(authority),
        ]) { }

    private SshTestCertificate(byte[][] fields)
    {
        this._fields = fields;
    }

    public SshTestCertificate With(int field, byte[] value)
    {
        byte[][] fields = [.. this._fields];
        fields[field] = value;

        return new(fields);
    }

    // A certificate of the type given, for the plain key's fields given
    public SshTestCertificate Of(string type, byte[] key)
    {
        return this.With(field: Type, value: SshWire.Str(type)).With(field: Key, value: key);
    }

    // Where a field starts in the signed bytes
    public int Offset(int field)
    {
        return this._fields.Take(field).Sum(before => before.Length);
    }

    // Everything the CA signs: every field but the signature
    public byte[] Signed()
    {
        return [.. this._fields.SelectMany(field => field)];
    }

    public byte[] Blob(byte[] signature)
    {
        return [.. this.Signed(), .. SshWire.Str(signature)];
    }
}
