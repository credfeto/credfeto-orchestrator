using System;
using System.Diagnostics.CodeAnalysis;

namespace Credfeto.Orchestrator.Agents;

// Reads an openssh-key-v1 private key file as OpenSSH 10.6p2's sshkey_parse_private2 does with the empty passphrase.
// The file must start with the begin marker line (MarkBegin); the text up to a line that starts with the end marker
// line (MarkEnd), carriage returns and newlines dropped, is base64 (SshBase64) that must
// start with "openssh-key-v1\0". Then: the cipher's name and the KDF's name (C strings), the KDF options (a string), the
// number of keys (one), the public key (a string SshPublicKey reads), the private section's length and the private
// section, with nothing after it. A cipher OpenSSH does not know, or a KDF other than none and bcrypt, fails; so does a
// bcrypt key, which needs a passphrase (ssh-add asks for one, and an empty answer ends the attempt), and a key with no
// KDF but a cipher. The private section's length must be a multiple of the cipher's block size (8 for none); it holds
// two equal check numbers, the private key (SshPrivateSection), its comment (a C string) and the padding 1, 2, 3...
// up to its end; the public key must be the private key's (sshkey_equal).
//
// Read answers FORMAT where sshkey_parse_private2 fails with SSH_ERR_INVALID_FORMAT, the one failure after which
// OpenSSH tries the file as PEM (SshPemKeyFile): no marker or no end marker, bad base64 or magic, a C string holding a
// NUL before its end, not one key, no KDF but a cipher, a bad section length, data after the section, bad padding, or a
// public key that does not match. Any other failure (a field cut short, a key the section cannot read) is FAILED.
internal static class SshOpenSshKeyFile
{
    private const int BLOCK_SIZE = 8;

    // MARK_BEGIN and MARK_END, each with its newline; written in two parts so the source does not read as holding a key
    private static ReadOnlySpan<byte> MarkBegin => "-----BEGIN OPENSSH"u8 + " PRIVATE KEY-----\n"u8;

    private static ReadOnlySpan<byte> MarkEnd => "-----END OPENSSH"u8 + " PRIVATE KEY-----\n"u8;

    private static ReadOnlySpan<byte> Magic => "openssh-key-v1\0"u8;

    public static SshKeyFileAnswer Read(
        ReadOnlySpan<byte> blob,
        [NotNullWhen(true)] out SshPrivateKey? key,
        out byte[] comment
    )
    {
        key = null;
        comment = [];

        byte[]? decoded = Decode(blob);

        if (decoded is null)
        {
            return SshKeyFileAnswer.FORMAT;
        }

        ReadOnlySpan<byte> data = decoded.AsSpan(Magic.Length);

        SshKeyFileAnswer envelope = ReadEnvelope(
            data: ref data,
            publicKey: out SshPublicKey? publicKey,
            section: out ReadOnlySpan<byte> section
        );

        if (envelope != SshKeyFileAnswer.LOADED)
        {
            return envelope;
        }

        if (
            !SshWireReader.TryReadUInt32(data: ref section, value: out uint check1)
            || !SshWireReader.TryReadUInt32(data: ref section, value: out uint check2)
            || check1 != check2
            || !SshPrivateSection.TryRead(data: ref section, key: out key)
        )
        {
            key = null;

            return SshKeyFileAnswer.FAILED;
        }

        SshKeyFileAnswer text = ReadCString(data: ref section, value: out ReadOnlySpan<byte> name);

        if (text != SshKeyFileAnswer.LOADED)
        {
            key = null;

            return text;
        }

        if (!IsPadding(section) || !key.IsSameKey(publicKey))
        {
            key = null;

            return SshKeyFileAnswer.FORMAT;
        }

        comment = name.ToArray();

        return SshKeyFileAnswer.LOADED;
    }

    // The public key from the envelope without the private section, as sshkey_parse_private2_pubkey reads it (the
    // cipher, the KDF and its options skipped, whatever they are)
    public static SshPublicKey? PublicKey(ReadOnlySpan<byte> blob)
    {
        byte[]? decoded = Decode(blob);

        if (decoded is null)
        {
            return null;
        }

        ReadOnlySpan<byte> data = decoded.AsSpan(Magic.Length);

        return
            SshWireReader.TryReadString(data: ref data, value: out _)
            && SshWireReader.TryReadString(data: ref data, value: out _)
            && SshWireReader.TryReadString(data: ref data, value: out _)
            && SshWireReader.TryReadUInt32(data: ref data, value: out uint keys)
            && keys == 1
            && SshWireReader.TryReadString(data: ref data, value: out ReadOnlySpan<byte> blobKey)
            && SshPublicKey.TryRead(blob: blobKey, key: out SshPublicKey? publicKey)
            ? publicKey
            : null;
    }

    // private2_uudecode: the decoded bytes, magic included, or null
    private static byte[]? Decode(ReadOnlySpan<byte> blob)
    {
        if (blob.Length < MarkBegin.Length + MarkEnd.Length || !blob.StartsWith(MarkBegin))
        {
            return null;
        }

        ReadOnlySpan<byte> rest = blob[MarkBegin.Length..];
        byte[] encoded = new byte[rest.Length];
        int length = 0;
        bool ended = false;

        while (!rest.IsEmpty)
        {
            byte last = rest[0];

            if (last is not ((byte)'\n' or (byte)'\r'))
            {
                encoded[length++] = last;
            }

            rest = rest[1..];

            if (last == (byte)'\n' && rest.StartsWith(MarkEnd))
            {
                ended = true;

                break;
            }
        }

        if (!ended)
        {
            return null;
        }

        ReadOnlySpan<byte> text = encoded.AsSpan(start: 0, length: length);
        byte[]? decoded = SshBase64.Decode(text);

        return decoded is null || !decoded.AsSpan().StartsWith(Magic) ? null : decoded;
    }

    // private2_decrypt with the empty passphrase, for the one cipher and KDF it can get past: the public key and the
    // private section
    private static SshKeyFileAnswer ReadEnvelope(
        ref ReadOnlySpan<byte> data,
        out SshPublicKey publicKey,
        out ReadOnlySpan<byte> section
    )
    {
        publicKey = null!;
        section = default;

        SshKeyFileAnswer answer = ReadCString(data: ref data, value: out ReadOnlySpan<byte> cipher);

        if (answer != SshKeyFileAnswer.LOADED)
        {
            return answer;
        }

        answer = ReadCString(data: ref data, value: out ReadOnlySpan<byte> kdf);

        if (answer != SshKeyFileAnswer.LOADED)
        {
            return answer;
        }

        if (
            !SshWireReader.TryReadString(data: ref data, value: out _)
            || !SshWireReader.TryReadUInt32(data: ref data, value: out uint keys)
        )
        {
            return SshKeyFileAnswer.FAILED;
        }

        if (keys != 1)
        {
            return SshKeyFileAnswer.FORMAT;
        }

        if (
            !SshWireReader.TryReadString(data: ref data, value: out ReadOnlySpan<byte> blob)
            || !SshPublicKey.TryRead(blob: blob, key: out SshPublicKey? envelope)
            || !SshWireReader.TryReadUInt32(data: ref data, value: out uint length)
            || !IsCipher(cipher)
            || !(kdf.SequenceEqual("none"u8) || kdf.SequenceEqual("bcrypt"u8))
        )
        {
            return SshKeyFileAnswer.FAILED;
        }

        if (!kdf.SequenceEqual("none"u8))
        {
            // bcrypt: the passphrase asked for is empty unattended
            return SshKeyFileAnswer.FAILED;
        }

        if (!cipher.SequenceEqual("none"u8) || length < BLOCK_SIZE || length % BLOCK_SIZE != 0 || data.Length != length)
        {
            return SshKeyFileAnswer.FORMAT;
        }

        publicKey = envelope;
        section = data;

        return SshKeyFileAnswer.LOADED;
    }

    // sshbuf_get_cstring: a string cut short is FAILED, one holding a NUL before its last byte FORMAT
    private static SshKeyFileAnswer ReadCString(ref ReadOnlySpan<byte> data, out ReadOnlySpan<byte> value)
    {
        ReadOnlySpan<byte> start = data;

        if (!SshWireReader.TryReadString(data: ref data, value: out value))
        {
            return SshKeyFileAnswer.FAILED;
        }

        data = start;

        return SshWireReader.TryReadCString(data: ref data, value: out value)
            ? SshKeyFileAnswer.LOADED
            : SshKeyFileAnswer.FORMAT;
    }

    private static bool IsPadding(ReadOnlySpan<byte> padding)
    {
        for (int i = 0; i < padding.Length; i++)
        {
            if (padding[i] != (byte)((i + 1) & 0xff))
            {
                return false;
            }
        }

        return true;
    }

    // cipher_by_name, with OpenSSL: the ciphers OpenSSH 10.6p2 knows
    private static bool IsCipher(ReadOnlySpan<byte> name)
    {
        return name.SequenceEqual("none"u8)
            || name.SequenceEqual("3des-cbc"u8)
            || name.SequenceEqual("aes128-cbc"u8)
            || name.SequenceEqual("aes192-cbc"u8)
            || name.SequenceEqual("aes256-cbc"u8)
            || name.SequenceEqual("aes128-ctr"u8)
            || name.SequenceEqual("aes192-ctr"u8)
            || name.SequenceEqual("aes256-ctr"u8)
            || name.SequenceEqual("aes128-gcm@openssh.com"u8)
            || name.SequenceEqual("aes256-gcm@openssh.com"u8)
            || name.SequenceEqual("chacha20-poly1305@openssh.com"u8);
    }
}
