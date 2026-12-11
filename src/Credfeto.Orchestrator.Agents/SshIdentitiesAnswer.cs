using System;

namespace Credfeto.Orchestrator.Agents;

// Judges an agent's reply to the identities request as ssh-add -l from OpenSSH 10.6p2 does (ssh_fetch_identitylist,
// which reads every key with sshkey_from_blob): KEYS when ssh-add would exit 0, NO_KEYS when it would fail. Any reply
// type but the identities answer is a failure (the agent's FAILURE codes included), as is a count of 0 or over 2048,
// a truncated key or comment, a comment with a NUL byte before its last byte, or a key sshkey_from_blob rejects
// (SshPublicKeyBlob). A key of a type it does not know is skipped, so a listing of only such keys exits 0 with
// nothing listed. Bytes after the last key are ignored, as ssh-add ignores them. A certificate is judged in full
// (SshCertificate), its CA's signature included; only on a platform with no ML-DSA can one from an ML-DSA-44 with
// ed25519 CA be left unjudged (SshKeyVerdict.UNJUDGED_CERTIFICATE): a reply holding one throws AgentRefusedException,
// unless a later key fails the listing whatever its signature holds.
public static class SshIdentitiesAnswer
{
    // The request and the most a reply may hold (MAX_AGENT_REPLY_LEN; a longer one fails unread)
    public const byte RequestIdentities = 11;
    public const uint MaxReplyLength = 256 * 1024;

    private const byte IDENTITIES_ANSWER = 12;
    private const uint MAX_IDENTITIES = 2048;

    public static SshKeyState Judge(ReadOnlySpan<byte> reply)
    {
        if (reply.IsEmpty || reply[0] != IDENTITIES_ANSWER)
        {
            return SshKeyState.NO_KEYS;
        }

        ReadOnlySpan<byte> entries = reply[1..];

        if (!SshWireReader.TryReadUInt32(data: ref entries, value: out uint count) || count is 0 or > MAX_IDENTITIES)
        {
            return SshKeyState.NO_KEYS;
        }

        bool unjudged = false;

        for (uint key = 0; key < count; key++)
        {
            SshKeyVerdict verdict = NextKey(ref entries);

            if (verdict == SshKeyVerdict.INVALID)
            {
                return SshKeyState.NO_KEYS;
            }

            unjudged |= verdict == SshKeyVerdict.UNJUDGED_CERTIFICATE;
        }

        return unjudged
            ? throw new AgentRefusedException(
                "the agent holds a certificate from an ML-DSA-44 CA, and this platform has no ML-DSA to check it with"
            )
            : SshKeyState.KEYS;
    }

    // ssh-add reads the key's blob and comment before it parses the blob, so a bad comment fails even an unknown key
    private static SshKeyVerdict NextKey(ref ReadOnlySpan<byte> entries)
    {
        return
            SshWireReader.TryReadString(data: ref entries, value: out ReadOnlySpan<byte> blob)
            && SshWireReader.TryReadCString(data: ref entries, value: out _)
            ? SshPublicKeyBlob.Judge(blob)
            : SshKeyVerdict.INVALID;
    }
}
