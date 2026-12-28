namespace Credfeto.Orchestrator.Run;

// verify_gpg_signing_ready and add_gpg_podman_args (slice 127 of 128 of #252): with a signing key set, the host's
// gpg-agent must be running and hold the key; the container gets a directory holding only the public key and the
// agent's extra socket, never any private key material
public sealed partial class Session
{
    private void VerifyGpgSigning(SessionState state)
    {
        string key = state.Request.Text("GIT_SIGNING_KEY");

        if (key.Length == 0)
        {
            return;
        }

        if (this._tools.Program(name: "gpg-connect-agent", arguments: ["/bye"], input: null).Status != 0)
        {
            state.Answer.NoticeExtra = "gpg_agent_down";

            throw Dies(
                state: state,
                message: "gpg-agent is not running - run 'gpgconf --launch gpg-agent' to start it",
                noticeKind: "host-health",
                noticeText: "Cannot start agent session: `gpg-agent` is not running on the host. Run `gpgconf --launch gpg-agent` and retry."
            );
        }

        SessionOutput listed = this._tools.Program(
            name: "gpg",
            arguments: ["--batch", "--no-tty", "--list-secret-keys", key],
            input: null
        );

        if (listed.Status != 0)
        {
            state.Answer.NoticeExtra = "gpg_key_missing";

            throw Dies(
                state: state,
                message: "Signing key " + key + " not found in GPG keyring - import it with 'gpg --import'",
                noticeKind: "host-health",
                noticeText: "Cannot start agent session: signing key `"
                    + key
                    + "` is not in the GPG keyring. Import it with `gpg --import <key-file>` on the host."
            );
        }
    }

    private void AddGpg(SessionState state)
    {
        SessionRequest request = state.Request;
        SessionOutput socket = this._tools.Program(
            name: "gpgconf",
            arguments: ["--list-dirs", "agent-extra-socket"],
            input: null
        );
        string extraSocket = socket.Status == 0 ? socket.Trimmed : string.Empty;
        string runtime = request.Text("XDG_RUNTIME_DIR");

        if (
            runtime.Length > 0
            && this._tools.Kind(path: runtime + "/gnupg/S.gpg-agent.extra", follow: true) == SessionPathKind.Socket
        )
        {
            extraSocket = runtime + "/gnupg/S.gpg-agent.extra";
        }

        string key = request.Text("GIT_SIGNING_KEY");

        if (key.Length == 0)
        {
            return;
        }

        if (this._tools.Kind(path: extraSocket, follow: true) != SessionPathKind.Socket)
        {
            throw new SessionDiedException(
                "GPG agent extra socket not available - run 'gpgconf --launch gpg-agent' and ensure it creates an extra socket"
            );
        }

        state.GpgDirectory = this._tools.TemporaryDirectory(directory: RuntimeDirectory(request), suffix: ".gnupghome")
            ?? throw new SessionDiedException("Failed to create tmpdir for GPG pubkey gnupghome");
        _ = this._tools.OwnerOnly(state.GpgDirectory);

        if (this._tools.CopyPublicKey(key: key, gnupgHome: state.GpgDirectory) != 0)
        {
            throw new SessionDiedException(
                "GPG public key export/import failed for " + key + " - ensure the key is in the local keyring"
            );
        }

        state.RunArguments.AddRange([
            "--volume",
            state.GpgDirectory + ":/home/developer/.gnupg:rw",
            "--volume",
            extraSocket + ":/home/developer/.gnupg/S.gpg-agent:ro",
        ]);
    }
}
