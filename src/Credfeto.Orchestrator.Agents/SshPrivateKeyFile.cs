using System;
using System.Diagnostics.CodeAnalysis;

namespace Credfeto.Orchestrator.Agents;

// sshkey_parse_private_fileblob with the empty passphrase: openssh-key-v1 (SshOpenSshKeyFile), then PEM
// (SshPemKeyFile) only when that failed as a format error. The comment is the key's own, or the file's name when it has
// none or an empty one (as ssh-add gives it).
internal static class SshPrivateKeyFile
{
    public static bool TryRead(
        ReadOnlySpan<byte> blob,
        ReadOnlySpan<byte> fileName,
        [NotNullWhen(true)] out SshPrivateKey? key,
        out byte[] comment
    )
    {
        SshKeyFileAnswer answer = SshOpenSshKeyFile.Read(blob: blob, key: out key, comment: out comment);

        if (answer == SshKeyFileAnswer.FORMAT && !SshPemKeyFile.TryRead(blob: blob, key: out key))
        {
            return false;
        }

        if (key is null)
        {
            return false;
        }

        if (comment.Length == 0)
        {
            comment = fileName.ToArray();
        }

        return true;
    }
}
