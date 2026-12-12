using System;

namespace Credfeto.Orchestrator.Agents;

// An RSA public key as ssh_rsa_deserialize_public reads it: the exponent then the modulus, each an mpint that
// sshbuf_get_bignum2 accepts (SshBignum), and a modulus of at least 1024 bits. OpenSSL takes any exponent (0, 1, even,
// longer than the modulus) and any modulus that long (even included).
internal static class SshRsaKey
{
    private const int MIN_MODULUS_BITS = 1024;

    public static bool TryRead(ref ReadOnlySpan<byte> data)
    {
        return TryRead(data: ref data, exponent: out _, modulus: out _);
    }

    // The exponent and the modulus with their leading zero bytes dropped
    public static bool TryRead(
        ref ReadOnlySpan<byte> data,
        out ReadOnlySpan<byte> exponent,
        out ReadOnlySpan<byte> modulus
    )
    {
        modulus = default;

        return SshBignum.TryRead(data: ref data, magnitude: out exponent)
            && SshBignum.TryRead(data: ref data, magnitude: out modulus)
            && SshBignum.BitLength(modulus) >= MIN_MODULUS_BITS;
    }
}
