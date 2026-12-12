using System;
using System.Text;

namespace Credfeto.Orchestrator.Agents;

// Finds a key type by its name as sshkey_type_from_name does: Find knows the plain types' names, FindCertified the
// certificate types' names (the cert entries of the key implementation tables), giving the plain type each certifies
internal static class SshKeyTypes
{
    // Latin-1 maps each byte to one char, so the comparison is byte for byte
    public static SshKeyType Find(ReadOnlySpan<byte> name)
    {
        return Encoding.Latin1.GetString(name) switch
        {
            "ssh-ed25519" => SshKeyType.ED25519,
            "sk-ssh-ed25519@openssh.com" => SshKeyType.ED25519_SK,
            "ssh-mldsa44-ed25519" => SshKeyType.MLDSA44_ED25519,
            "ecdsa-sha2-nistp256" => SshKeyType.ECDSA_P256,
            "ecdsa-sha2-nistp384" => SshKeyType.ECDSA_P384,
            "ecdsa-sha2-nistp521" => SshKeyType.ECDSA_P521,
            "sk-ecdsa-sha2-nistp256@openssh.com" or "webauthn-sk-ecdsa-sha2-nistp256@openssh.com" =>
                SshKeyType.ECDSA_SK_P256,
            "ssh-rsa" or "rsa-sha2-256" or "rsa-sha2-512" => SshKeyType.RSA,
            _ => SshKeyType.UNKNOWN,
        };
    }

    public static SshKeyType FindCertified(ReadOnlySpan<byte> name)
    {
        return Encoding.Latin1.GetString(name) switch
        {
            "ssh-ed25519-cert-v01@openssh.com" => SshKeyType.ED25519,
            "sk-ssh-ed25519-cert-v01@openssh.com" => SshKeyType.ED25519_SK,
            "ssh-mldsa44-ed25519-cert" => SshKeyType.MLDSA44_ED25519,
            "ecdsa-sha2-nistp256-cert-v01@openssh.com" => SshKeyType.ECDSA_P256,
            "ecdsa-sha2-nistp384-cert-v01@openssh.com" => SshKeyType.ECDSA_P384,
            "ecdsa-sha2-nistp521-cert-v01@openssh.com" => SshKeyType.ECDSA_P521,
            "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com" or "webauthn-sk-ecdsa-sha2-nistp256-cert-v01@openssh.com" =>
                SshKeyType.ECDSA_SK_P256,
            "ssh-rsa-cert-v01@openssh.com"
            or "rsa-sha2-256-cert-v01@openssh.com"
            or "rsa-sha2-512-cert-v01@openssh.com" => SshKeyType.RSA,
            _ => SshKeyType.UNKNOWN,
        };
    }
}
