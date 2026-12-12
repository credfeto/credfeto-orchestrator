namespace Credfeto.Orchestrator.Agents;

// The plain key types OpenSSH 10.6p2's sshkey_type_from_name knows, by the exact name (no short names, no case
// folding); a certificate type certifies one of them (SshKeyTypes.FindCertified)
internal enum SshKeyType
{
    UNKNOWN,
    ED25519,
    ED25519_SK,
    MLDSA44_ED25519,
    ECDSA_P256,
    ECDSA_P384,
    ECDSA_P521,
    ECDSA_SK_P256,
    RSA,
}
