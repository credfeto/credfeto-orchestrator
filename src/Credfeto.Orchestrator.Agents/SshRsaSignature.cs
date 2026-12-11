using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Credfeto.Orchestrator.Agents;

// An RSA CA's signature as OpenSSH 10.6p2's ssh_rsa_verify reads it with no algorithm asked for: a C string, ssh-rsa
// (SHA-1), rsa-sha2-256 or rsa-sha2-512 whatever the certificate's type, then a string no longer than the modulus
// (a shorter one is padded with zero bytes in front), and nothing after them. OpenSSL 4.1.1's RSA_verify then checks
// it (rsa_ossl_public_decrypt, RSA_padding_check_PKCS1_type_1, ossl_rsa_verify): the modulus must be more than the
// exponent; over 3072 bits it takes an exponent of at most 64 bits; the signature must be less than the modulus; the
// modulus must be odd (BN_mod_exp_mont); and signature^exponent mod modulus, in the modulus's length, must be exactly
// 00 01, at least eight FF bytes, 00, then the DigestInfo of the certificate's digest.
internal static class SshRsaSignature
{
    private const int SMALL_MODULUS_BITS = 3072;
    private const int MAX_PUBLIC_EXPONENT_BITS = 64;
    private const int MIN_PADDING_BYTES = 8;

    private static readonly byte[] Sha1DigestInfo = Convert.FromHexString("3021300906052b0e03021a05000414");
    private static readonly byte[] Sha256DigestInfo = Convert.FromHexString("3031300d060960864801650304020105000420");
    private static readonly byte[] Sha512DigestInfo = Convert.FromHexString("3051300d060960864801650304020305000440");

    public static bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> signed)
    {
        if (
            !SshRsaKey.TryRead(
                data: ref key,
                exponent: out ReadOnlySpan<byte> exponent,
                modulus: out ReadOnlySpan<byte> modulus
            )
            || !SshWireReader.TryReadCString(data: ref signature, value: out ReadOnlySpan<byte> type)
            || !SshWireReader.TryReadString(data: ref signature, value: out ReadOnlySpan<byte> blob)
            || !signature.IsEmpty
            || blob.Length > modulus.Length
        )
        {
            return false;
        }

        byte[]? digestInfo = DigestInfo(type: type, signed: signed);

        return digestInfo is not null
            && IsAcceptable(exponent: exponent, modulus: modulus)
            && Recover(exponent: exponent, modulus: modulus, blob: blob) is { } recovered
            && recovered.AsSpan().SequenceEqual(Padded(length: modulus.Length, digestInfo: digestInfo));
    }

    [SuppressMessage(
        category: "Microsoft.Security",
        checkId: "CA5350: Do Not Use Weak Cryptographic Algorithms",
        Justification = "ssh-rsa signatures are SHA-1, and ssh-add still accepts them on certificates"
    )]
    [SuppressMessage(
        category: "SonarAnalyzer.CSharp",
        checkId: "S4790: Use a stronger hashing algorithm",
        Justification = "ssh-rsa signatures are SHA-1, and ssh-add still accepts them on certificates"
    )]
    private static byte[]? DigestInfo(ReadOnlySpan<byte> type, ReadOnlySpan<byte> signed)
    {
        return Encoding.Latin1.GetString(type) switch
        {
            "ssh-rsa" => [.. Sha1DigestInfo, .. SHA1.HashData(signed)],
            "rsa-sha2-256" => [.. Sha256DigestInfo, .. SHA256.HashData(signed)],
            "rsa-sha2-512" => [.. Sha512DigestInfo, .. SHA512.HashData(signed)],
            _ => null,
        };
    }

    // OpenSSL's checks on the key before it decrypts (a modulus over 16384 bits never reads as a key)
    private static bool IsAcceptable(ReadOnlySpan<byte> exponent, ReadOnlySpan<byte> modulus)
    {
        return Unsigned(modulus) > Unsigned(exponent)
            && (
                SshBignum.BitLength(modulus) <= SMALL_MODULUS_BITS
                || SshBignum.BitLength(exponent) <= MAX_PUBLIC_EXPONENT_BITS
            )
            && (modulus[^1] & 1) != 0;
    }

    // signature^exponent mod modulus in the modulus's length, or null when the signature is not less than the modulus
    private static byte[]? Recover(ReadOnlySpan<byte> exponent, ReadOnlySpan<byte> modulus, ReadOnlySpan<byte> blob)
    {
        BigInteger n = Unsigned(modulus);
        BigInteger s = Unsigned(blob);

        if (s >= n)
        {
            return null;
        }

        BigInteger m = BigInteger.ModPow(value: s, exponent: Unsigned(exponent), modulus: n);
        byte[] recovered = new byte[modulus.Length];
        int length = m.GetByteCount(isUnsigned: true);

        return m.TryWriteBytes(
            destination: recovered.AsSpan(recovered.Length - length),
            bytesWritten: out _,
            isUnsigned: true,
            isBigEndian: true
        )
            ? recovered
            : null;
    }

    // 00 01 FF..FF 00 DigestInfo, or nothing when the modulus leaves room for fewer than eight FF bytes
    private static byte[] Padded(int length, byte[] digestInfo)
    {
        int padding = length - 3 - digestInfo.Length;

        if (padding < MIN_PADDING_BYTES)
        {
            return [];
        }

        byte[] padded = new byte[length];
        padded[1] = 1;
        padded.AsSpan(start: 2, length: padding).Fill(0xff);
        digestInfo.CopyTo(padded.AsSpan(3 + padding));

        return padded;
    }

    private static BigInteger Unsigned(ReadOnlySpan<byte> bytes)
    {
        return new(value: bytes, isUnsigned: true, isBigEndian: true);
    }
}
