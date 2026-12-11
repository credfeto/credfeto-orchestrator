using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// Certificates from ed25519 CAs as ssh-add -l from OpenSSH 10.6p2 (OpenSSL 4.1.1's ossl_ed25519_verify) checks them.
// The vectors were made on a box with OpenSSH 10.6p2: two ssh-keygen certificates, and signatures built by hand over
// the default SshTestCertificate from the CA keys named; every expected answer was checked against the real ssh-add
// serving the same certificate from a fake agent.
public sealed class SshCertificateEd25519Tests : TestBase
{
    // ssh-keygen -s with an ed25519 CA for an ECDSA P-256 key, and with an ECDSA P-384 CA for an ed25519 key
    private const string SSH_KEYGEN_ED25519_CA =
        "0000002865636473612d736861322d6e697374703235362d636572742d763031406f70656e7373682e636f6d000000204549"
        + "d27a2a67e7d2fa11f51d7bb6eed1aa1de040d307f64ef0543db67609ffd2000000086e697374703235360000004104d539b7"
        + "00f8108dec3b1852d84d6e3943b5247cea7f35f583f4ce6c4e3c9012cddd7fb37bec7c51da54bf3947c284c2917994fdf9a5"
        + "1e10b99619cd92c270231e0000000000000000000000010000000869642d65642d6563000000080000000475736572000000"
        + "0000000000ffffffffffffffff0000000000000082000000157065726d69742d5831312d666f7277617264696e6700000000"
        + "000000177065726d69742d6167656e742d666f7277617264696e6700000000000000167065726d69742d706f72742d666f72"
        + "77617264696e67000000000000000a7065726d69742d707479000000000000000e7065726d69742d757365722d7263000000"
        + "0000000000000000330000000b7373682d6564323535313900000020d5e65908cf335b6c685cf2dc99642cfe83fc1a357fcd"
        + "46a4c5887bc002a6f85b000000530000000b7373682d65643235353139000000402655a43596312b1d8c42f3e9ff0b1f1e8f"
        + "fcd15e076855de65a346a76ab04405994ad85a73b97f040be8a86f49fdb14398b60404c03b3ac6611bc87a303b2c0c";

    private const string SSH_KEYGEN_ECDSA_CA =
        "000000207373682d656432353531392d636572742d763031406f70656e7373682e636f6d00000020b67df571954150d596be"
        + "52097fcbbf26c72e00a0990cdd9dd36df1cce95754990000002036ca3c5b39fa369f7eea100eedf37274598d0766f3f7aff7"
        + "e60555b7e11f86580000000000000000000000010000000869642d65632d6564000000080000000475736572000000000000"
        + "0000ffffffffffffffff0000000000000082000000157065726d69742d5831312d666f7277617264696e6700000000000000"
        + "177065726d69742d6167656e742d666f7277617264696e6700000000000000167065726d69742d706f72742d666f72776172"
        + "64696e67000000000000000a7065726d69742d707479000000000000000e7065726d69742d757365722d7263000000000000"
        + "0000000000880000001365636473612d736861322d6e69737470333834000000086e697374703338340000006104e88506f7"
        + "980c155b7164cab64f77d8b39f620bc20cb94367e3f6cdd0b99042b44f4a500342efb4466560f0d66ed45fd185aa40d08332"
        + "bbfaac86369d4af202323eb3b920547dc2d52d74b61345c26f7720eded55c9a5eebdd3021740847009e30000008400000013"
        + "65636473612d736861322d6e69737470333834000000690000003100fdbd506673ab6f422a434c042dd25ab2b93c74d55f79"
        + "d5c3aa9f5fb31288408569e73169f9873ebfda3e9344e38089b2000000302829413959eddb49ad80998b9e6aab1d2bf3592a"
        + "3d311e2cdb4db7ca995b0f78690558e6bcaa03ae2bf4623023f21276";

    // An ed25519 CA key and its signature R || S over the default certificate
    private const string CA = "3d5ec51c746dd038abe7649d70cbc80cffb33ff0937effcae72c9ac29dff0347";
    private const string CA_R = "04389a4049a3bb879c71eb508656f43533db92842a0c7184f8bb2b0df12bcf10";
    private const string CA_S = "bfe1c813113e07f688d55134298dea98d008f9fc2082207a7fc381696195f202";
    private const string CA_S_PLUS_L = "acb5be702ba1194e5f7249d70787c9add008f9fc2082207a7fc381696195f212";

    // Encodings: the identity (canonical, with y + p, with the sign bit), the order-2 point (0, -1) with the sign
    // bit, the order-4 point with y = p (so y = 0), and y = 2, which has no x
    private const string IDENTITY = "0100000000000000000000000000000000000000000000000000000000000000";
    private const string IDENTITY_PLUS_P = "eeffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff7f";
    private const string IDENTITY_SIGNED = "0100000000000000000000000000000000000000000000000000000000000080";
    private const string ORDER_2_SIGNED = "ecffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff";
    private const string ORDER_4_Y_P = "edffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff7f";
    private const string NO_X = "0200000000000000000000000000000000000000000000000000000000000000";

    // Scalars, little endian: 0, 1, 2, L, L - 1 and s1 = 0x1234567890abcdef; and the encodings of -B and [s1]B
    private const string ZERO = "0000000000000000000000000000000000000000000000000000000000000000";
    private const string ONE = "0100000000000000000000000000000000000000000000000000000000000000";
    private const string TWO = "0200000000000000000000000000000000000000000000000000000000000000";
    private const string L = "edd3f55c1a631258d69cf7a2def9de1400000000000000000000000000000010";
    private const string L_MINUS_1 = "ecd3f55c1a631258d69cf7a2def9de1400000000000000000000000000000010";
    private const string S1 = "efcdab9078563412000000000000000000000000000000000000000000000000";
    private const string MINUS_B = "58666666666666666666666666666666666666666666666666666666666666e6";
    private const string S1_B = "c4c1227d7fff941a976049ecefad7b663fa5121d769cbbd79a53d344e4773e98";

    // R for the small-order CAs, found by trying s and [k](-A) until h mod the order is k (k not 0), the last over a
    // hash of the canonical encoding of A (y = 0) rather than the bytes given
    private const string ORDER_2_R = "9599999999999999999999999999999999999999999999999999999999999999";
    private const string ORDER_4_R = "245c079551b9a0f1a9aec79baef0c668a9e05d3617a15de23dd6dcf60c329fdd";
    private const string ORDER_4_CANONICAL_R = "9bad33f580df7ecc49df5342bac8145d5bedc40f573d1b067f3c4ce449689a15";

    [Theory]
    [InlineData("an ssh-keygen certificate from an ed25519 CA")]
    [InlineData("an ssh-keygen certificate from an ECDSA P-384 CA")]
    [InlineData("the CA's signature")]
    [InlineData("a signature typed ssh-ed25519 with a NUL byte at the end")]
    [InlineData("the identity as the CA, S = L - 1")]
    [InlineData("the identity as the CA, S = 0")]
    [InlineData("the identity with y + p as the CA")]
    [InlineData("the identity with the sign bit as the CA")]
    [InlineData("the order-2 point with the sign bit as the CA")]
    [InlineData("the order-4 point with y = p as the CA, hashed as given")]
    public static void ASignatureOpenSslAcceptsHasKeys(string name)
    {
        Assert.Equal(expected: SshKeyState.KEYS, actual: SshIdentitiesAnswer.Judge(Reply(name)));
    }

    [Theory]
    [InlineData("an ssh-keygen certificate from an ed25519 CA with a byte of its nonce changed")]
    [InlineData("an ssh-keygen certificate from an ECDSA P-384 CA with a byte of its nonce changed")]
    [InlineData("the CA's signature over another key id")]
    [InlineData("the CA's signature with S + L")]
    [InlineData("the CA's signature with a bit of R flipped")]
    [InlineData("a signature typed ssh-ed448")]
    [InlineData("a signature typed rsa-sha2-512")]
    [InlineData("a signature of 63 bytes")]
    [InlineData("a signature of 65 bytes")]
    [InlineData("a signature with a byte after it")]
    [InlineData("the identity as the CA, S = L")]
    [InlineData("the identity as the CA, S = 0, R non-canonical")]
    [InlineData("the identity as the CA, S = 0, R with the sign bit")]
    [InlineData("the order-4 point with y = p as the CA, hashed as canonical")]
    [InlineData("a CA with no x")]
    public static void ASignatureOpenSslRejectsHasNoKeys(string name)
    {
        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: SshIdentitiesAnswer.Judge(Reply(name)));
    }

    private static byte[] Reply(string name)
    {
        return SshWire.One(
            SshKeygen(name)
                ?? CaSignatures(name)
                ?? SmallOrder(name)
                ?? Wrappings(name)
                ?? throw new ArgumentOutOfRangeException(
                    paramName: nameof(name),
                    actualValue: name,
                    message: "No such reply"
                )
        );
    }

    private static byte[]? SshKeygen(string name)
    {
        return name switch
        {
            "an ssh-keygen certificate from an ed25519 CA" => Convert.FromHexString(SSH_KEYGEN_ED25519_CA),
            "an ssh-keygen certificate from an ECDSA P-384 CA" => Convert.FromHexString(SSH_KEYGEN_ECDSA_CA),
            "an ssh-keygen certificate from an ed25519 CA with a byte of its nonce changed" => Changed(
                SSH_KEYGEN_ED25519_CA
            ),
            "an ssh-keygen certificate from an ECDSA P-384 CA with a byte of its nonce changed" => Changed(
                SSH_KEYGEN_ECDSA_CA
            ),
            _ => null,
        };
    }

    // Byte 50 lies inside the nonce of both ssh-keygen certificates
    private static byte[] Changed(string hex)
    {
        byte[] blob = Convert.FromHexString(hex);
        blob[50] ^= 1;

        return blob;
    }

    private static byte[]? CaSignatures(string name)
    {
        return name switch
        {
            "the CA's signature" => Certificate(key: CA, r: CA_R, s: CA_S),
            "the CA's signature over another key id" => Certificate(key: CA, r: CA_R, s: CA_S, keyId: "iX"),
            "the CA's signature with S + L" => Certificate(key: CA, r: CA_R, s: CA_S_PLUS_L),
            "the CA's signature with a bit of R flipped" => Certificate(key: CA, r: "05" + CA_R[2..], s: CA_S),
            _ => null,
        };
    }

    private static byte[]? SmallOrder(string name)
    {
        return name switch
        {
            "the identity as the CA, S = L" => Certificate(key: IDENTITY, r: IDENTITY, s: L),
            "the identity as the CA, S = L - 1" => Certificate(key: IDENTITY, r: MINUS_B, s: L_MINUS_1),
            "the identity as the CA, S = 0" => Certificate(key: IDENTITY, r: IDENTITY, s: ZERO),
            "the identity as the CA, S = 0, R non-canonical" => Certificate(key: IDENTITY, r: IDENTITY_PLUS_P, s: ZERO),
            "the identity as the CA, S = 0, R with the sign bit" => Certificate(
                key: IDENTITY,
                r: IDENTITY_SIGNED,
                s: ZERO
            ),
            "the identity with y + p as the CA" => Certificate(key: IDENTITY_PLUS_P, r: S1_B, s: S1),
            "the identity with the sign bit as the CA" => Certificate(key: IDENTITY_SIGNED, r: S1_B, s: S1),
            "the order-2 point with the sign bit as the CA" => Certificate(key: ORDER_2_SIGNED, r: ORDER_2_R, s: ONE),
            "the order-4 point with y = p as the CA, hashed as given" => Certificate(
                key: ORDER_4_Y_P,
                r: ORDER_4_R,
                s: TWO
            ),
            "the order-4 point with y = p as the CA, hashed as canonical" => Certificate(
                key: ORDER_4_Y_P,
                r: ORDER_4_CANONICAL_R,
                s: ONE
            ),
            "a CA with no x" => Certificate(key: NO_X, r: IDENTITY, s: ZERO),
            _ => null,
        };
    }

    // The CA's own signature in other wrappings
    private static byte[]? Wrappings(string name)
    {
        byte[] signature = Convert.FromHexString(CA_R + CA_S);

        byte[]? wrapped = name switch
        {
            "a signature typed ssh-ed25519 with a NUL byte at the end" => Wrapped(
                type: "ssh-ed25519 ",
                signature: signature
            ),
            "a signature typed ssh-ed448" => Wrapped(type: "ssh-ed448", signature: signature),
            "a signature typed rsa-sha2-512" => Wrapped(type: "rsa-sha2-512", signature: signature),
            "a signature of 63 bytes" => Wrapped(type: "ssh-ed25519", signature: signature[..63]),
            "a signature of 65 bytes" => Wrapped(type: "ssh-ed25519", signature: [.. signature, 0]),
            "a signature with a byte after it" => [.. Wrapped(type: "ssh-ed25519", signature: signature), 0],
            _ => null,
        };

        return wrapped is null ? null : new SshTestCertificate(Authority(CA)).Blob(wrapped);
    }

    // The default certificate (with the key id given) from the CA key given, with the signature R || S given
    private static byte[] Certificate(string key, string r, string s, string keyId = "id")
    {
        return new SshTestCertificate(Authority(key))
            .With(field: SshTestCertificate.KeyId, value: SshWire.Str(keyId))
            .Blob(Wrapped(type: "ssh-ed25519", signature: Convert.FromHexString(r + s)));
    }

    private static byte[] Authority(string key)
    {
        return [.. SshWire.Str("ssh-ed25519"), .. SshWire.Str(Convert.FromHexString(key))];
    }

    private static byte[] Wrapped(string type, byte[] signature)
    {
        return [.. SshWire.Str(type), .. SshWire.Str(signature)];
    }
}
