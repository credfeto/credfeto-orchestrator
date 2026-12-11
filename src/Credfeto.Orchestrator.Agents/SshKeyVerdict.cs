namespace Credfeto.Orchestrator.Agents;

// What sshkey_from_blob makes of one public key blob: VALID it reads the key, INVALID it fails (and so does the whole
// listing), UNKNOWN_TYPE the type is not one it knows (ssh-add skips the key), UNJUDGED_CERTIFICATE a certificate that
// passes every check but its signature, whose CA's type (a security key or ML-DSA-44 with ed25519) the tool does not
// verify signatures for
internal enum SshKeyVerdict
{
    VALID,
    INVALID,
    UNKNOWN_TYPE,
    UNJUDGED_CERTIFICATE,
}
