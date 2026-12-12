using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Security.Cryptography;

namespace Credfeto.Orchestrator.Agents.Tests;

// An RSA CA for the tests: a key .NET makes, signing with its private exponent so any encoded message can be signed,
// or (FromModulus) a modulus with no private key, for an exponent of 1, under which a signature is its own message
internal sealed class SshTestRsaCa
{
    private static readonly byte[] Sha1DigestInfo = Convert.FromHexString("3021300906052b0e03021a05000414");
    private static readonly byte[] Sha256DigestInfo = Convert.FromHexString("3031300d060960864801650304020105000420");
    private static readonly byte[] Sha512DigestInfo = Convert.FromHexString("3051300d060960864801650304020305000440");

    private readonly BigInteger _d;

    private SshTestRsaCa(BigInteger n, BigInteger e, BigInteger d, BigInteger phi)
    {
        this.Modulus = n;
        this.Exponent = e;
        this._d = d;
        this.Phi = phi;
    }

    public BigInteger Modulus { get; }

    public BigInteger Exponent { get; }

    // (p - 1)(q - 1): adding it to the exponent changes nothing a signature checks against
    public BigInteger Phi { get; }

    public int ModulusBytes => SshWire.Magnitude(this.Modulus).Length;

    public static SshTestRsaCa Create(int bits)
    {
        using RSA rsa = RSA.Create(bits);
        RSAParameters key = rsa.ExportParameters(true);

        return new(
            n: Unsigned(key.Modulus!),
            e: Unsigned(key.Exponent!),
            d: Unsigned(key.D!),
            phi: (Unsigned(key.P!) - 1) * (Unsigned(key.Q!) - 1)
        );
    }

    public static SshTestRsaCa FromModulus(byte[] modulus)
    {
        return new(n: Unsigned(modulus), e: BigInteger.One, d: BigInteger.One, phi: BigInteger.Zero);
    }

    public byte[] PublicKey(BigInteger? exponent = null)
    {
        return
        [
            .. SshWire.Str("ssh-rsa"),
            .. SshWire.Mpint(SshWire.Magnitude(exponent ?? this.Exponent)),
            .. SshWire.Mpint(SshWire.Magnitude(this.Modulus)),
        ];
    }

    public byte[] Sign(byte[] data, string algorithm = "rsa-sha2-512")
    {
        return Signature(type: algorithm, blob: this.Raw(this.Encode(algorithm: algorithm, data: data)));
    }

    // The signature blob for an encoded message, in the modulus's length
    public byte[] Raw(byte[] encoded)
    {
        BigInteger s = BigInteger.ModPow(value: Unsigned(encoded), exponent: this._d, modulus: this.Modulus);
        byte[] magnitude = SshWire.Magnitude(s);
        byte[] blob = new byte[this.ModulusBytes];
        magnitude.CopyTo(blob.AsSpan(blob.Length - magnitude.Length));

        return blob;
    }

    // 00 01 FF..FF 00 DigestInfo in the modulus's length
    public byte[] Encode(string algorithm, byte[] data)
    {
        byte[] digestInfo = DigestInfo(algorithm: algorithm, data: data);
        byte[] encoded = new byte[this.ModulusBytes];
        encoded[1] = 1;
        encoded.AsSpan(start: 2, length: encoded.Length - 3 - digestInfo.Length).Fill(0xff);
        digestInfo.CopyTo(encoded.AsSpan(encoded.Length - digestInfo.Length));

        return encoded;
    }

    public static byte[] Signature(string type, byte[] blob)
    {
        return [.. SshWire.Str(type), .. SshWire.Str(blob)];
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
    private static byte[] DigestInfo(string algorithm, byte[] data)
    {
        return algorithm switch
        {
            "ssh-rsa" => [.. Sha1DigestInfo, .. SHA1.HashData(data)],
            "rsa-sha2-256" => [.. Sha256DigestInfo, .. SHA256.HashData(data)],
            _ => [.. Sha512DigestInfo, .. SHA512.HashData(data)],
        };
    }

    private static BigInteger Unsigned(byte[] bytes)
    {
        return new(value: bytes, isUnsigned: true, isBigEndian: true);
    }
}
