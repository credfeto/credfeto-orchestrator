namespace Credfeto.Orchestrator.Agents;

// What sshkey_from_blob makes of one public key blob: VALID it reads the key, INVALID it fails (and so does the whole
// listing), UNKNOWN_TYPE the type is not one it knows (ssh-add skips the key), UNJUDGED_CERTIFICATE a certificate that
// passes every check but its signature, which is from an ML-DSA-44 with ed25519 CA whose ed25519 half holds, on a
// platform with no ML-DSA to check the other half with
internal enum SshKeyVerdict
{
    VALID,
    INVALID,
    UNKNOWN_TYPE,
    UNJUDGED_CERTIFICATE,
}
