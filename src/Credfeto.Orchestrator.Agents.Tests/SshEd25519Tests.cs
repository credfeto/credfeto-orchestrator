using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// The ed25519 verifier against the RFC 8032 section 7.1 vectors (tests 1 to 3, each re-made with OpenSSL from its
// secret key), and the checks OpenSSL makes before the curve arithmetic
public sealed class SshEd25519Tests : TestBase
{
    private const string KEY_1 = "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a";

    private const string SIGNATURE_1 =
        "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe"
        + "24655141438e7a100b";

    private const string KEY_2 = "3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c";

    private const string SIGNATURE_2 =
        "92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da085ac1e43e15996e458f3613d0f11d8c387b2eaeb430"
        + "2aeeb00d291612bb0c00";

    private const string KEY_3 = "fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025";

    private const string SIGNATURE_3 =
        "6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac18ff9b538d16f290ae67f760984dc6594a7c15e9716e"
        + "d28dc027beceea1ec40a";

    [Theory]
    [InlineData(KEY_1, "", SIGNATURE_1)]
    [InlineData(KEY_2, "72", SIGNATURE_2)]
    [InlineData(KEY_3, "af82", SIGNATURE_3)]
    public static void AnRfc8032VectorVerifies(string key, string message, string signature)
    {
        Assert.True(Verify(key: key, message: message, signature: signature), userMessage: "Should verify");
    }

    [Theory]
    [InlineData(KEY_1, "00", SIGNATURE_1)]
    [InlineData(KEY_2, "73", SIGNATURE_2)]
    [InlineData(KEY_2, "", SIGNATURE_1)]
    [InlineData(KEY_1, "", SIGNATURE_2)]
    public static void AnRfc8032VectorWithAnotherMessageOrKeyDoesNotVerify(string key, string message, string signature)
    {
        Assert.False(Verify(key: key, message: message, signature: signature), userMessage: "Should not verify");
    }

    [Fact]
    public static void AFlippedBitInSDoesNotVerify()
    {
        byte[] signature = Convert.FromHexString(SIGNATURE_3);
        signature[40] ^= 0x10;

        Assert.False(
            SshEd25519.Verify(publicKey: Convert.FromHexString(KEY_3), signature: signature, message: [0xaf, 0x82]),
            userMessage: "Should not verify"
        );
    }

    [Theory]
    [InlineData(31, 64)]
    [InlineData(33, 64)]
    [InlineData(32, 63)]
    [InlineData(32, 65)]
    public static void AKeyOrSignatureOfTheWrongLengthDoesNotVerify(int keyBytes, int signatureBytes)
    {
        byte[] key = new byte[keyBytes];
        byte[] signature = new byte[signatureBytes];
        key[0] = 1;
        signature[0] = 1;

        Assert.False(
            SshEd25519.Verify(publicKey: key, signature: signature, message: []),
            userMessage: "Should not verify"
        );
    }

    private static bool Verify(string key, string message, string signature)
    {
        return SshEd25519.Verify(
            publicKey: Convert.FromHexString(key),
            signature: Convert.FromHexString(signature),
            message: Convert.FromHexString(message)
        );
    }
}
