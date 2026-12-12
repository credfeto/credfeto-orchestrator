using System;

namespace Credfeto.Orchestrator.Agents;

// Judges a certificate blob as OpenSSH 10.6p2's sshkey_from_blob does (cert_parse), after its type name: a nonce (any
// string), the certified plain key's fields (SshPublicKeyBlob.TryReadKey), the serial (uint64), the type (uint32: 1
// user or 2 host), the key id (a C string), the principals (a string holding at most 256 C strings and nothing else),
// valid after and valid before (uint64s, never checked against the clock), the critical options and the extensions
// (each a string holding (string, string) pairs and nothing else), a reserved string (ignored), the CA key (a string
// holding a plain key, SshCertificateAuthority), then the signature (a string that starts with a C string, its type)
// and nothing after it. The signature must verify with the CA key over the blob from its first byte up to the
// signature's length field (SshCertificateAuthority.Verify). Any failure makes the blob INVALID; a signature that
// cannot be checked here (ML-DSA-44 with no ML-DSA on the platform) makes a blob that passes every other check
// UNJUDGED_CERTIFICATE.
internal static class SshCertificate
{
    private const uint USER_CERTIFICATE = 1;
    private const uint HOST_CERTIFICATE = 2;
    private const int MAX_PRINCIPALS = 256;

    public static SshKeyVerdict Judge(ReadOnlySpan<byte> blob, SshKeyType certified, ReadOnlySpan<byte> rest)
    {
        if (
            !SshWireReader.TryReadString(data: ref rest, value: out _)
            || !SshPublicKeyBlob.TryReadKey(type: certified, data: ref rest)
            || !TryReadBody(data: ref rest, authority: out ReadOnlySpan<byte> authority)
        )
        {
            return SshKeyVerdict.INVALID;
        }

        ReadOnlySpan<byte> signed = blob[..^rest.Length];

        if (
            !SshWireReader.TryReadString(data: ref rest, value: out ReadOnlySpan<byte> signature)
            || !rest.IsEmpty
            || !HasSignatureType(signature)
            || !SshCertificateAuthority.TryRead(
                authority: authority,
                type: out SshKeyType type,
                key: out ReadOnlySpan<byte> key
            )
        )
        {
            return SshKeyVerdict.INVALID;
        }

        return SshCertificateAuthority.Verify(type: type, key: key, signature: signature, signed: signed);
    }

    // Everything from the serial to the CA key; the CA key's string is left to SshCertificateAuthority
    private static bool TryReadBody(ref ReadOnlySpan<byte> data, out ReadOnlySpan<byte> authority)
    {
        authority = default;

        return SshWireReader.TryReadUInt64(data: ref data, value: out _)
            && SshWireReader.TryReadUInt32(data: ref data, value: out uint type)
            && type is USER_CERTIFICATE or HOST_CERTIFICATE
            && SshWireReader.TryReadCString(data: ref data, value: out _)
            && SshWireReader.TryReadString(data: ref data, value: out ReadOnlySpan<byte> principals)
            && ArePrincipals(principals)
            && SshWireReader.TryReadUInt64(data: ref data, value: out _)
            && SshWireReader.TryReadUInt64(data: ref data, value: out _)
            && SshWireReader.TryReadString(data: ref data, value: out ReadOnlySpan<byte> options)
            && ArePairs(options)
            && SshWireReader.TryReadString(data: ref data, value: out ReadOnlySpan<byte> extensions)
            && ArePairs(extensions)
            && SshWireReader.TryReadString(data: ref data, value: out _)
            && SshWireReader.TryReadString(data: ref data, value: out authority);
    }

    private static bool ArePrincipals(ReadOnlySpan<byte> principals)
    {
        int count = 0;

        while (!principals.IsEmpty)
        {
            if (count >= MAX_PRINCIPALS || !SshWireReader.TryReadCString(data: ref principals, value: out _))
            {
                return false;
            }

            count++;
        }

        return true;
    }

    private static bool ArePairs(ReadOnlySpan<byte> pairs)
    {
        while (!pairs.IsEmpty)
        {
            if (
                !SshWireReader.TryReadString(data: ref pairs, value: out _)
                || !SshWireReader.TryReadString(data: ref pairs, value: out _)
            )
            {
                return false;
            }
        }

        return true;
    }

    // sshkey_get_sigtype: the signature's first field is a C string, whatever the CA
    private static bool HasSignatureType(ReadOnlySpan<byte> signature)
    {
        return SshWireReader.TryReadCString(data: ref signature, value: out _);
    }
}
