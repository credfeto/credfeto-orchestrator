using System;

namespace Credfeto.Orchestrator.Agents;

// The files and clock ssh-add -q reads while it preloads the default keys (SshKeyPreloader); every path is the bytes
// of a C string
public interface ISshKeyFiles
{
    // getpwuid(getuid())'s home directory: null when the real user has no passwd entry
    byte[]? HomeDirectory();

    // stat(2), following links, succeeds
    bool Exists(ReadOnlySpan<byte> path);

    // add_file's read of a private key: open(2) read-only, the permission check (sshkey_perm_ok: a file the real user
    // owns must give the group and others nothing), then the whole file (sshbuf_load_fd: at most 128 MiB, a regular
    // file its size exactly); null when any of them fails
    byte[]? ReadPrivateKey(ReadOnlySpan<byte> path);

    // sshkey_load_pubkey_from_private's read: open(2) then sshbuf_load_fd, with no permission check; null on failure
    byte[]? ReadFile(ReadOnlySpan<byte> path);

    // sshkey_try_load_public's read: fopen(3) then the whole text; null when it cannot be opened or read, or is a
    // regular file over 128 MiB
    byte[]? ReadPublicKey(ReadOnlySpan<byte> path);

    // time(2)
    long Now();
}
