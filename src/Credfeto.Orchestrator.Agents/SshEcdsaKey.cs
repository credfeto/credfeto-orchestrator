using System;

namespace Credfeto.Orchestrator.Agents;

// An ECDSA public key as ssh_ecdsa_deserialize_public reads it: the curve's name as a C string, which must be the
// type's own curve, then the point as a string in the uncompressed form (sshbuf_get_eckey refuses an empty point, one
// over 133 bytes, and any other form; OpenSSL then checks its length, its coordinates and that it is on the curve)
internal static class SshEcdsaKey
{
    public static bool TryRead(ref ReadOnlySpan<byte> data, SshEcdsaCurve curve)
    {
        return TryRead(data: ref data, curve: curve, point: out _);
    }

    public static bool TryRead(ref ReadOnlySpan<byte> data, SshEcdsaCurve curve, out ReadOnlySpan<byte> point)
    {
        point = default;

        return SshWireReader.TryReadCString(data: ref data, value: out ReadOnlySpan<byte> name)
            && curve.IsNamed(name)
            && SshWireReader.TryReadString(data: ref data, value: out point)
            && curve.IsUncompressedPoint(point);
    }
}
