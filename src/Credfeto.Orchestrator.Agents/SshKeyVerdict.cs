namespace Credfeto.Orchestrator.Agents;

// What sshkey_from_blob makes of one public key blob: VALID it reads the key, INVALID it fails (and so does the whole
// listing), UNKNOWN_TYPE the type is not one it knows (ssh-add skips the key), CERTIFICATE a certificate type, which
// the tool does not judge
internal enum SshKeyVerdict
{
    VALID,
    INVALID,
    UNKNOWN_TYPE,
    CERTIFICATE,
}
