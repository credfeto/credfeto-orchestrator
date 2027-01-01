namespace Credfeto.Orchestrator.Agents;

// How reading a private key file went: LOADED it gave a key, FORMAT it failed as OpenSSH's SSH_ERR_INVALID_FORMAT does
// (after which an openssh-key-v1 reader falls back to PEM), FAILED it failed any other way
internal enum SshKeyFileAnswer
{
    LOADED,
    FORMAT,
    FAILED,
}
