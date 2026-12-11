namespace Credfeto.Orchestrator.Agents;

// The key types OpenSSH 10.6p2's sshkey_type_from_name knows, by the exact name (no short names, no case folding)
internal enum SshKeyType
{
    UNKNOWN,
    CERTIFICATE,
    ED25519,
    ED25519_SK,
    MLDSA44_ED25519,
    ECDSA_P256,
    ECDSA_P384,
    ECDSA_P521,
    ECDSA_SK_P256,
    RSA,
}
