using System;

namespace Credfeto.Orchestrator.Agents;

// The name sshkey_ssh_name gives a key of each plain type and of its certificate: the first entry of OpenSSH 10.6p2's
// key implementation table with that type and curve, so an RSA key is ssh-rsa whatever name its file used and a
// webauthn ECDSA key the sk-ecdsa name
internal static class SshKeyNames
{
    public static ReadOnlySpan<byte> Plain(SshKeyType type)
    {
        return type switch
        {
            SshKeyType.ED25519 => "ssh-ed25519"u8,
            SshKeyType.ED25519_SK => "sk-ssh-ed25519@openssh.com"u8,
            SshKeyType.MLDSA44_ED25519 => "ssh-mldsa44-ed25519"u8,
            SshKeyType.ECDSA_P256 => "ecdsa-sha2-nistp256"u8,
            SshKeyType.ECDSA_P384 => "ecdsa-sha2-nistp384"u8,
            SshKeyType.ECDSA_P521 => "ecdsa-sha2-nistp521"u8,
            SshKeyType.ECDSA_SK_P256 => "sk-ecdsa-sha2-nistp256@openssh.com"u8,
            SshKeyType.RSA => "ssh-rsa"u8,
            _ => throw new ArgumentOutOfRangeException(
                nameof(type),
                actualValue: type,
                message: "Not a plain key type"
            ),
        };
    }

    public static ReadOnlySpan<byte> Certified(SshKeyType type)
    {
        return type switch
        {
            SshKeyType.ED25519 => "ssh-ed25519-cert-v01@openssh.com"u8,
            SshKeyType.ED25519_SK => "sk-ssh-ed25519-cert-v01@openssh.com"u8,
            SshKeyType.MLDSA44_ED25519 => "ssh-mldsa44-ed25519-cert"u8,
            SshKeyType.ECDSA_P256 => "ecdsa-sha2-nistp256-cert-v01@openssh.com"u8,
            SshKeyType.ECDSA_P384 => "ecdsa-sha2-nistp384-cert-v01@openssh.com"u8,
            SshKeyType.ECDSA_P521 => "ecdsa-sha2-nistp521-cert-v01@openssh.com"u8,
            SshKeyType.ECDSA_SK_P256 => "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com"u8,
            SshKeyType.RSA => "ssh-rsa-cert-v01@openssh.com"u8,
            _ => throw new ArgumentOutOfRangeException(
                nameof(type),
                actualValue: type,
                message: "Not a plain key type"
            ),
        };
    }

    // The curve of an ECDSA type, null for any other
    public static SshEcdsaCurve? Curve(SshKeyType type)
    {
        return type switch
        {
            SshKeyType.ECDSA_P256 or SshKeyType.ECDSA_SK_P256 => SshEcdsaCurve.P256,
            SshKeyType.ECDSA_P384 => SshEcdsaCurve.P384,
            SshKeyType.ECDSA_P521 => SshEcdsaCurve.P521,
            _ => null,
        };
    }

    // The key's type as OpenSSH's KEY_* constants tell types apart: the three ECDSA curves are one type (KEY_ECDSA),
    // told apart by the curve
    public static SshKeyType Family(SshKeyType type)
    {
        return type is SshKeyType.ECDSA_P384 or SshKeyType.ECDSA_P521 ? SshKeyType.ECDSA_P256 : type;
    }

    public static bool IsSecurityKey(SshKeyType type)
    {
        return type is SshKeyType.ED25519_SK or SshKeyType.ECDSA_SK_P256;
    }
}
