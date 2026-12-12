using System;
using System.Linq;
using System.Security.Cryptography;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// Certificates from ML-DSA-44 with ed25519 CAs as ssh-add -l from OpenSSH 10.6p2 (ssh_mldsa44_ed25519_verify) checks
// them: both halves sign M', which is the composite prefix, the label, a zero byte and the SHA-512 of the
// certificate, the ML-DSA-44 half with the label as its context. The CA keys are made by .NET's MLDsa (the
// cases that sign skip where the platform has none) and SshTestEd25519; one certificate is ssh-keygen's. Where the
// platform has no ML-DSA, a certificate whose ed25519 half holds is refused. The expected answers were checked
// against the real ssh-add serving the same certificates from a fake agent.
public sealed class SshCertificateMlDsaTests : TestBase
{
    // ssh-keygen -t mldsa44-ed25519 as the CA, signing an ed25519 key with ssh-keygen -s (OpenSSH 10.6p2)
    private const string SSH_KEYGEN_CERTIFICATE =
        "000000207373682d656432353531392d636572742d763031406f70656e7373682e636f6d00000020fed149eb2495bd4ae0a4"
        + "3d67abe49206fbdccd9f1ba55bc552b559e7ec9bf67f0000002055764131d30a6a5fb65440b3eab9e26bbad22a848c826ac5"
        + "d5c72d8d45c33c0d0000000000000000000000010000000869642d6d6c647361000000080000000475736572000000000000"
        + "0000ffffffffffffffff0000000000000082000000157065726d69742d5831312d666f7277617264696e6700000000000000"
        + "177065726d69742d6167656e742d666f7277617264696e6700000000000000167065726d69742d706f72742d666f72776172"
        + "64696e67000000000000000a7065726d69742d707479000000000000000e7065726d69742d757365722d7263000000000000"
        + "00000000055b000000137373682d6d6c64736134342d65643235353139000005409ca73c5eb884240a5648c7ea853775c607"
        + "cd7434df8a9d05ba8db181f94825cdf1464cb903442bbfce09ba0d0a67a131b2f2900bfbd1a7dc5c9b60737e1fb3df1d9c60"
        + "23d3621a3fb63f7068ca0e7aa2246946cc95f5e5665373878f6ce8fe0ed9ac3b5b941be41a33319a1d44d98bd2e4afd2e364"
        + "e4a39529f2039a75c8d231895861766283506e85198277cf3a002cf87e9eb0a801469e6df562eb3af5ef97a6af610a340148"
        + "bc0e52a9367a3a32113498bd46c25693fa877753663685104b49f6687ee93e037819667d0481557e1890e54dd78d06bf10eb"
        + "079f3a77a9494f6e867db596591e9bd2fb1cd7f4d13f58ebc6afb3beee08667978e213be01c6b5b98828368387a0bc4154aa"
        + "b1cce8bdb8047ddd945994635d2995eb92df1b2ee2b24c2d912297b6ecce8c79512e7062ce65b6377f3c3f75c0141d1b244a"
        + "0b4a4c5794ec5b5c125afd5c94b1e6a807f083dcb792d7b9fe342b672626569bd8f605f65806599cfa640cf812f03ec1330f"
        + "2e65bbf4fd1466db4e4ce4f8eb89286440fb74b93ce85c1abc3b48be87d8a39f2784e94fd4f588acbb8421524b5bc8d9f3d0"
        + "af8f4fa433b978323ca1e1fd13406e0da0077af2042919eaf56c09f6eeda0c10f6676cd2774d35a35fabbbf097a13c82d8e8"
        + "fe87199a5974efefbbd7897a20cb6e663c801a1776469580f229a781ed7982a39b18a84c275e1d44962058b7287bdb7b28e8"
        + "89b74409c7333a630c693a59d8cb5aee5306e95ee956c633f5e27c2c785b281be7ffe782b82ef211fd6df53ceafdbc2722c5"
        + "4bac9ea1e0f99278e91114b3d37f1ba5d2581c787f3f7aa80e996df961057a39f9785f1c58efb71fecb70bcefe27069a3b07"
        + "5fc031342b647c69539aba4605d12d862db67c1b397d8d09e41c0febc304f24fa9bb72c2d1792bb1cc6c2781497a111e0b26"
        + "2a0c8b84ab1b506a9049904a4ce70b71cb79131fe8437334d34e9cfaaa58198e169f62634ce0eb74bd506c44c7f8f487020d"
        + "c2bf7589db4c41d8c7bc52d17cc5471a247e1911b12a2559986a1e11c12c1a31da54ae87d3326e2901e7a68f4dcd30bea09f"
        + "60419975d40035b5f5723567d395f23cd880f352c114364560f564af46d5279fb9c6e07389babc1349ea94fea2e427cbd193"
        + "3de7b3ae10249654ba3e66ea256fdec0c292e3853eaf246269c7566997342dca5a36753a22cf6fa495399e8a7948ab661091"
        + "7f4a6f657d61296190121d21e0c36b9696f7904cd26228fb0486f2f3cb71d65349a7bb6af179a43e3daaacc504fa8a1dca8b"
        + "31b198f3dcc9c54aa17eaf9c1408c0caedef20383a1e5d3a968cb2ff484e542ed4db83dc3aac4821e7071811a49e42d6dc52"
        + "a13823999f8037a7328455e20c0e2dcde3c0496a196a4082c4310ff46e2e750115bc59c711fe2ffcc7a730a140c090e553ed"
        + "05cb1c0ded07da05e34731eb22cc9210c75f34dbcea75a318b5714484117188229668b02bfc3030c824bad096c5ab3f04f04"
        + "5d25879f91e83eceec448ded1980d4fdbf4fb7f6ca330bed9a77aa8e51d068475798cb876d2ece2927036309f8a89903b37f"
        + "b912788ded3f4c6bfa706c4ce97153b99e6d6163a9d33c606bc192a23c429feac23487c6ae952210e4218e09f84db1f0a8b8"
        + "b554dd424bbac08277c7b25f7534ee99a39743ef7ee3a08cc950b569a16b42369e034d118c7a7311022e4aa7a7abb0d2fb4c"
        + "97cf470bd7fe4277e12fe0c7866aaa27cbd74a5f179d7b3debdf39b7b33cb787c50e43ecbd0f77085912892cb8c5f409e2f5"
        + "d8678a25c759f74c11c4be5684ec8dcdc321e686873222032f843f072dc3fed03aa97506bedd7f3daa94e82a4d2a0f4e37cf"
        + "48e8720abb907f1d9d13d61e5aeee007cf5d17f6ffcd2b182f1a02000009cf000000137373682d6d6c64736134342d656432"
        + "35353139000009b4a484d6d99c7243213c1557709f7b9285ded74c1f7c7454ba68dc55974e41b5c4171a6c6b1c40a15cf790"
        + "b3e4261ad20780c89ffd756e5747c7ccad900c85415759c413e5371d03da49983eb896758b2e012e824ee4a96afece867595"
        + "06688dc06eb1edd4a1c9efaa4bb2a1dadc151f61339d21d1e3668a07cc5f684bda61d4d99b6d55715dac8f0a15d562b3fbf4"
        + "524caaf07000400c2c6ff5fd1c098ed22e71210e5f1f1159fbdaf0afa6773934d74fac23705c330d2149236d590bcc613298"
        + "7c7b8c7a7e96c8272236744aa3851553371ab2a36461ca2c689a560814a24c835c9717a4bc907a4493c3f3696a5945e8de09"
        + "c22a66ae6f750133ecf8ae03d738aff3f797835471afadcf375d8b3a98e13636b454023359756b272264dabfdb6f2aad0053"
        + "b210906fbaf29816d2cef3da66a36a7591c2c25415e0b2bbe275d47737da1ca6479e2ca2b576d2d294da6f673de3c64df72e"
        + "743c75f915b85c597dbe7130b14e5ffc6d4df26d056c2bf7836c2515dedf5529ff719737ebee6326cc98537008efba94ca51"
        + "2f79e79775f34cf7debe6959420de1cc7a7a2a835096bd8ac0935e0a7036f7d45dccd8d638b290c0069e5ecaba8936e4930e"
        + "8ca2728c20dd2dd44c845b78c9f713b0aca4f02b5772991f5681066c94dcbc2e88695fb7ed30f28e47678ba83d3f47517361"
        + "a43ce4e17f73a3f5d2144f85ac149839cc289f3b3d210f54ffc12b13c8bac2e87bad90ff649cc2248a75f69979710fba67c0"
        + "d69ff5e85849d9c29768fa236e8d8383c139eb912915b7ef1f0ea05b1d0c287078ebfb5f66a34e94743af1653b1f98343a82"
        + "a81d06dcc836503d6ecb5deab89c7ab86cc0034f1c0d10a62b29dcc2fb17410e1d54d17eef4dfe96cf7ec2c71e14940185d9"
        + "20e8c99fefad156b2862642509cec84a8f8cd9f83cbcd2551dc9be2e3aa899ffb09545fcdb2e983e580614d38c9c518a030f"
        + "35f319b808825d8810e025a50bc8a5548a161f508daf6be59f08a9dd35ae3c998fe6830c229315d464e597bd7499a64d0719"
        + "9acb6fc9fde32e9e9b8f489930b4d81c557830516b950cae67110db28524c569c012653ab7792bcb9241186f0b37130a9517"
        + "df59db0f49f65e2dd8874efef0779a39fdb9cad8d29f16a715b7f32e8ee05c48ccb660b62a61695d3496f30240e309f1d7cb"
        + "dfc6435cb1c48068e190223ee88fd355a87331e54b1d54585952e75b4fd79becc4452c554cd19095a73864b39ef3aeb27b3c"
        + "b26ebe07abb0a24db2599859846f8ac35bc7b27f82bfd5ec4335501ebb55c7e4a3ae3579a2ac18848d961f6c3312d31cbe83"
        + "95028e8aba5293e1fc33a1a26b338b007400f16867d3080221fe8761288ffad647abba5ae525b0826fe89dd34b71f885fa32"
        + "fc2a13b342d2fc7df49cd0cee7eb1601c7c152dc128f346c47ce4823741d1e5d1bdc2058fc635f4b011484cc67ce187dd4da"
        + "35166e8652e9bdd2842562847eb52c84a49fb1fb73177ec569100155c3b8ce178848ec8204922ae25a89d43d6cdb69c453c3"
        + "9a56d6f42034a33f3470772eb7292eff3f047fb28ddf1d83e76fa00bd994624372fbaa4d17095b6eacd1e6ad266055f5aec3"
        + "6745dc654ca77c0dc2845c518ece13751254b92c33e46fe70d49032948b37dfc43d6a931675f4768dbe9b2562a51e3cf8772"
        + "5421435e31103e7fbd6d111a8e92f42b0b44fdf6328ceb3698876cd938b457b291958c67cf0ea4fe6440eb19b58929cf0702"
        + "22608f81ae3d8ba35f3429aa5e5a259da7ba17190529922e30a05b8ff8475b20cfd36d2993c13243d61615a2368afe0c7ef9"
        + "4a81ac29501ecc26a57c0410267edbbec3380f7b474cbcf467748567d509340e7910fbe0254bca35ad826fa628aa093451d8"
        + "ab1684726c312b2f10debff95a1fd9eb939b253aa6c46632df401e84b69d5d82004b9c146bba2b531c9a4e25c85d4c4c821e"
        + "d7b98c0a1f3ae289092eb24bc0a446b7e82566bce68c0855dc6fa86cd27fbf7f7af5c569340b490f5ab4c9b1652140ec5ad4"
        + "0ef6ca55ba334bc3f9ae3a07c78bfebedc2df94f54b19433b262b506f20bf36ee123f9257742a038ba067874613673d05010"
        + "b5365646d6d1b2f3c7f65be2150683ffc0c9c97b35b09af64c98ecef29ff9780ce1742467ec1ffa7a7811d78a93b0802d1ab"
        + "5eba87226d0eb26102fefa502155b8fab621ef0050ac314a4298b2b73184076e08a74a5b2868573f2d0b79f594daf40a206f"
        + "d3c16d004e62c676524d7bbd26d0fd6b8cf3f1d7dda629097eba21c513bed489d06e92125fdd650a9659dbadb2e13923aec0"
        + "2aedd11f6192f81dbc09702cc7926e1f74d400bccbe6517c11cab918da3f7c45a86507480a26342c5100af19336f6ca282ea"
        + "03ad53ba23a5b2d9ae7e126346c836ac8ffeaf108774d328dee2d83fcedd6d9d7c1bc23cf6944bf3f8d357082a2d530f5d1e"
        + "a8492a6fd01935cfafaa012e64b966ec83cf8a3a00ae2ddcabfae53d05e5052d91610b5b745ac2c0f59f4bb96f16a0ad9266"
        + "04c7b78667f900a86ea84c661b3f54bf7466d3a2f3d8584ad7afd2aeff0bdda28a83943481eecf9200af95c940591842230e"
        + "c1cb484efbdb472a706e77ae40591222c54bb745cead4cd34e51de545e8df83e801c5bfb6f88669e9dd612f8591f373ad99b"
        + "d9db12f429d7da1332c2362d01902428d9032d7ae65165bc8a7a7d2eac02f8e2f7fcae35c7f264fa0746363944a01ad9a1df"
        + "e2040984737d3cf778c0bddc729d436a23be33cc9e9ddea373c6a7321348b0a2be2f3b37d450dc463c238e1aad88d148eebf"
        + "b7abd3ac1519782b469b75b75cc4a79318d69c771315d5f17e651f6f67d2e35d76f3bfa9608b71ec83ee77160109c4733876"
        + "29ca7ae0cc8c25536b8e9d553c77d550a170d5c74549cf58d121777fb70286ba5434005b3da48c381909e0f3805862ca8aad"
        + "ea841ee2f5f322e5cc27f71b31aa8616804460a161aa5dae31c14c1091b747d48c40e627e875953837890b8b90c7b8cbac69"
        + "2ba6ffc68f350c5f18fe8a1a0b459488e4865822ca302ebf0dbb6dfda34395efd3eed9149f717f2b6de1b2511f88e4983679"
        + "b5c6ba172f97a6de63487f1a4f37e1af61163141e8ebc6daf1be0ed16e24f660b2bddd11d0e216f2a221fa6dbe78426da15d"
        + "8ce775fdae60eb2644e0a8ea99cda7a43736f3280185f479df8c14161fdeb5827b5730f04172e63842ac831a8558e5be8caf"
        + "23f7856617066f369160fee17c4c26c8d35ac378a0ea281996880b2ed38b68547885b8c0e5adc1814e557d5303173a424e57"
        + "5d70798b9aa0b9bbc4d7eff4f911313f4b575b737b7c888aa1bac3c9f3fa212224313a444a4d5e646574779cbbc8dbe6f0f6"
        + "fe212d494a5354618e9fa5b0c5e3eff3fd00000000000000132439492001324ba0fbd6198e322ce6c27172ac72c6bea2cfcb"
        + "ed01ba8766e9d474822681bfcdb3a5ea9a4815436787c5cfdc0eb8a1b814b0ca0659bcd130db049c5d0e";

    private const string TYPE = "ssh-mldsa44-ed25519";
    private const int MLDSA44_PUBLIC_KEY_BYTES = 1312;
    private const int MLDSA44_SIGNATURE_BYTES = 2420;

    private static readonly byte[] Label = "COMPSIG-MLDSA44-Ed25519-SHA512"u8.ToArray();

    [Fact]
    public static void AnSshKeygenCertificateHasKeysWhereThePlatformHasMlDsa()
    {
        byte[] reply = SshWire.One(Convert.FromHexString(SSH_KEYGEN_CERTIFICATE));

        if (MLDsa.IsSupported)
        {
            Assert.Equal(expected: SshKeyState.KEYS, actual: SshIdentitiesAnswer.Judge(reply));
        }
        else
        {
            Assert.Throws<AgentRefusedException>(() => SshIdentitiesAnswer.Judge(reply));
        }
    }

    [Fact]
    public static void AnSshKeygenCertificateWithAByteOfItsNonceChangedHasNoKeys()
    {
        byte[] blob = Convert.FromHexString(SSH_KEYGEN_CERTIFICATE);
        blob[50] ^= 1;

        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: SshIdentitiesAnswer.Judge(SshWire.One(blob)));
    }

    [Theory]
    [InlineData("a signature")]
    [InlineData("a signature type ending in a NUL byte")]
    public static void ASignatureSshAddAcceptsHasKeys(string name)
    {
        SkipWithoutMlDsa();

        Assert.Equal(expected: SshKeyState.KEYS, actual: SshIdentitiesAnswer.Judge(Reply(name)));
    }

    [Theory]
    [InlineData("an ML-DSA half over another message")]
    [InlineData("an ML-DSA half with no context")]
    [InlineData("an ML-DSA half with a bit flipped")]
    [InlineData("an ML-DSA half from another key")]
    [InlineData("an ML-DSA half of zero bytes")]
    [InlineData("a CA whose ML-DSA key is all 0xff bytes")]
    public static void AnMlDsaHalfSshAddRejectsHasNoKeys(string name)
    {
        SkipWithoutMlDsa();

        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: SshIdentitiesAnswer.Judge(Reply(name)));
    }

    [Theory]
    [InlineData("an ed25519 half over another message")]
    [InlineData("an ed25519 half over the certificate itself")]
    [InlineData("an ed25519 half with a bit flipped")]
    [InlineData("a signature typed ssh-mldsa44-ed25519-cert")]
    [InlineData("a signature typed ssh-ed25519")]
    [InlineData("a signature of 2483 bytes")]
    [InlineData("a signature of 2485 bytes")]
    [InlineData("a byte after the signature")]
    [InlineData("a signature over another key id")]
    public static void ASignatureSshAddRejectsHasNoKeysOnEveryPlatform(string name)
    {
        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: SshIdentitiesAnswer.Judge(Reply(name)));
    }

    // With ML-DSA the zero bytes fail; without it the certificate is refused, unless a later key fails the listing
    [Theory]
    [InlineData("")]
    [InlineData("then a good key")]
    [InlineData("then a bad key")]
    public static void AGoodEd25519HalfWithAnMlDsaHalfOfZeroBytesIsRefusedOnlyWithoutMlDsa(string after)
    {
        byte[] certificate = SshWire.Entry(Blob("an ML-DSA half of zero bytes"));
        byte[] reply = after switch
        {
            "then a good key" => SshWire.Answer(2, certificate, SshWire.Entry(SshWire.Ed25519())),
            "then a bad key" => SshWire.Answer(2, certificate, SshWire.Entry(SshWire.Ed25519(keyBytes: 31))),
            _ => SshWire.Answer(1, certificate),
        };

        if (MLDsa.IsSupported || StringComparer.Ordinal.Equals(x: after, y: "then a bad key"))
        {
            Assert.Equal(expected: SshKeyState.NO_KEYS, actual: SshIdentitiesAnswer.Judge(reply));
        }
        else
        {
            Assert.Throws<AgentRefusedException>(() => SshIdentitiesAnswer.Judge(reply));
        }
    }

    private static void SkipWithoutMlDsa()
    {
        if (!MLDsa.IsSupported)
        {
            Assert.Skip("This platform has no ML-DSA");
        }
    }

    private static byte[] Reply(string name)
    {
        return SshWire.One(Blob(name));
    }

    private static byte[] Blob(string name)
    {
        using MLDsa? key = MLDsa.IsSupported ? MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa44) : null;
        SshTestEd25519 ed25519 = new(9);
        byte[] mlDsaKey = StringComparer.Ordinal.Equals(x: name, y: "a CA whose ML-DSA key is all 0xff bytes")
            ? [.. Enumerable.Repeat(element: (byte)0xff, count: MLDSA44_PUBLIC_KEY_BYTES)]
            : key?.ExportMLDsaPublicKey() ?? new byte[MLDSA44_PUBLIC_KEY_BYTES];
        SshTestCertificate certificate = new([
            .. SshWire.Str(TYPE),
            .. SshWire.Str([.. mlDsaKey, .. ed25519.PublicKey]),
        ]);
        byte[] signed = StringComparer.Ordinal.Equals(x: name, y: "a signature over another key id")
            ? certificate.With(field: SshTestCertificate.KeyId, value: SshWire.Str("iX")).Signed()
            : certificate.Signed();
        byte[] message = MPrime(signed);
        byte[] other = MPrime([.. signed, 0]);

        byte[] mlDsa = MlDsaHalf(name: name, key: key, message: message, other: other);
        byte[] edHalf = name switch
        {
            "an ed25519 half over another message" => ed25519.Sign(other),
            "an ed25519 half over the certificate itself" => ed25519.Sign(signed),
            "an ed25519 half with a bit flipped" => Flipped(ed25519.Sign(message)),
            _ => ed25519.Sign(message),
        };
        byte[] blob = [.. mlDsa, .. edHalf];

        byte[] signature = name switch
        {
            "a signature type ending in a NUL byte" => Wrapped(type: TYPE + "\0", blob: blob),
            "a signature typed ssh-mldsa44-ed25519-cert" => Wrapped(type: TYPE + "-cert", blob: blob),
            "a signature typed ssh-ed25519" => Wrapped(type: "ssh-ed25519", blob: blob),
            "a signature of 2483 bytes" => Wrapped(type: TYPE, blob: blob[1..]),
            "a signature of 2485 bytes" => Wrapped(type: TYPE, blob: [0, .. blob]),
            "a byte after the signature" => [.. Wrapped(type: TYPE, blob: blob), 0],
            _ => Wrapped(type: TYPE, blob: blob),
        };

        return certificate.Blob(signature);
    }

    private static byte[] MlDsaHalf(string name, MLDsa? key, byte[] message, byte[] other)
    {
        if (key is null || StringComparer.Ordinal.Equals(x: name, y: "an ML-DSA half of zero bytes"))
        {
            return new byte[MLDSA44_SIGNATURE_BYTES];
        }

        switch (name)
        {
            case "an ML-DSA half over another message":
                return key.SignData(data: other, context: Label);
            case "an ML-DSA half with no context":
                return key.SignData(message);
            case "an ML-DSA half with a bit flipped":
                return Flipped(key.SignData(data: message, context: Label));
            case "an ML-DSA half from another key":
                using (MLDsa another = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa44))
                {
                    return another.SignData(data: message, context: Label);
                }

            default:
                return key.SignData(data: message, context: Label);
        }
    }

    // M' with an empty context
    private static byte[] MPrime(byte[] signed)
    {
        return [.. "CompositeAlgorithmSignatures2025"u8, .. Label, 0, .. SHA512.HashData(signed)];
    }

    private static byte[] Flipped(byte[] signature)
    {
        byte[] flipped = [.. signature];
        flipped[10] ^= 1;

        return flipped;
    }

    private static byte[] Wrapped(string type, byte[] blob)
    {
        return [.. SshWire.Str(type), .. SshWire.Str(blob)];
    }
}
