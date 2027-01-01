using System;

namespace Credfeto.Orchestrator.Agents;

// Reads a public key file's text as OpenSSH 10.6p2's sshkey_try_load_public does: line by line, each line a C string (a
// NUL ends it); a line starting with '#', a blank line, or an empty one is skipped, one starting with "-----BEGIN" ends
// the search, and otherwise leading spaces and tabs are skipped and the rest read as sshkey_read reads a key: a type
// name OpenSSH knows, then spaces or tabs, then base64 (SshBase64, up to the next space or tab) of a blob SshPublicKey
// reads, which must be of the named type (certificate or not, and for ECDSA the same curve). The first line that reads
// gives the key; a line that does not read is skipped.
internal static class SshPublicKeyFile
{
    public static SshPublicKey? Read(ReadOnlySpan<byte> text)
    {
        while (!text.IsEmpty)
        {
            int newline = text.IndexOf((byte)'\n');
            ReadOnlySpan<byte> line = newline < 0 ? text : text[..(newline + 1)];
            text = newline < 0 ? [] : text[(newline + 1)..];

            int nul = line.IndexOf((byte)0);

            if (nul >= 0)
            {
                line = line[..nul];
            }

            if (line.IsEmpty || line[0] is (byte)'#' or (byte)'\n')
            {
                continue;
            }

            if (line.StartsWith("-----BEGIN"u8))
            {
                return null;
            }

            line = line.TrimStart(" \t"u8);

            if (!line.IsEmpty && TryReadKey(line: line, key: out SshPublicKey? key))
            {
                return key;
            }
        }

        return null;
    }

    private static bool TryReadKey(ReadOnlySpan<byte> line, out SshPublicKey? key)
    {
        key = null;
        int space = line.IndexOfAny(" \t"u8);

        if (space < 0)
        {
            return false;
        }

        ReadOnlySpan<byte> name = line[..space];
        SshKeyType type = SshKeyTypes.Find(name);
        bool certified = false;

        if (type == SshKeyType.UNKNOWN)
        {
            type = SshKeyTypes.FindCertified(name);
            certified = true;
        }

        if (type == SshKeyType.UNKNOWN)
        {
            return false;
        }

        ReadOnlySpan<byte> rest = line[space..].TrimStart(" \t"u8);

        if (rest.IsEmpty)
        {
            return false;
        }

        int end = rest.IndexOfAny(" \t"u8);
        ReadOnlySpan<byte> encoded = end < 0 ? rest : rest[..end];
        byte[]? blob = SshBase64.Decode(encoded);

        if (
            blob is null
            || !SshPublicKey.TryRead(blob: blob, key: out SshPublicKey? read)
            || read.IsCertificate != certified
            || read.Fields.Type != type
        )
        {
            return false;
        }

        key = read;

        return true;
    }
}
