using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// The shapes RestReads runs its commands in (slice 124 of ~128 of #252): the session files' paths, a [ -f ] and cat
// of one, a retry's sleep inside a command substitution and _fingerprint_with_orchestrator_cmd pr
internal sealed partial class RestRun
{
    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> FingerprintArguments =
    [
        Ascii("fingerprint"),
        Ascii("pr"),
        Ascii("--schema-version"),
    ];

    private static readonly byte[] TrustedFileOption = Ascii("--trusted-file");

    private static readonly byte[] ReviewCommentsFileOption = Ascii("--review-comments-file");

    // printf '%s/PullRequest_%s<suffix>' "${SESSION_BASE_DIR}" "${item_id}"
    public byte[] SessionFile(string suffix)
    {
        return
        [
            .. this.Request.SessionDirectory.Span,
            .. "/PullRequest_"u8,
            .. this.Request.Number.Span,
            .. Ascii(suffix),
        ];
    }

    // if [ -f path ]; then cat path; fi inside the caller's $(...) (quiet: cat's 2>/dev/null): empty when it is not a
    // regular file
    public byte[] CatIfFile(byte[] path, bool quiet)
    {
        return this.Tools.IsRegularFile(path) ? this.Cat(path: path, quiet: quiet) : [];
    }

    // sleep "${GH_ITEM_FETCH_RETRY_DELAY_SECS}" inside the caller's $(...): stdout the capture, which it prints nothing
    // to
    public void SleepInSubstitution()
    {
        this.Writes();
        _ = this.Run(path: this.Plan.Sleep, arguments: [Ascii("sleep"), this.Request.Delay], io: ShellIo.Read);
    }

    // _fingerprint_with_orchestrator_cmd pr "${pr_json}" <trusted> <comments> inside main's $(...): the trusted logins
    // and the review comments each in a file of its own ($(mktemp --suffix=.json), the printf to it), the JSON piped
    // into the tool's fingerprint, then rm -f of both; what $(...) kept, or null when a mktemp or the tool failed or it
    // printed nothing
    public byte[]? FingerprintPullRequest(byte[] trusted, byte[] comments)
    {
        byte[]? trustedFile = this.MakeTemporary(output: ShellOutput.Capture, errors: ShellErrors.Inherit);

        if (trustedFile is null)
        {
            return null;
        }

        _ = this.Tools.WriteFile(path: trustedFile, content: trusted);
        byte[]? commentsFile = this.MakeTemporary(output: ShellOutput.Capture, errors: ShellErrors.Inherit);

        if (commentsFile is null)
        {
            this.RemoveFiles(files: [trustedFile], output: ShellOutput.Capture, errors: ShellErrors.Inherit);

            return null;
        }

        _ = this.Tools.WriteFile(path: commentsFile, content: comments);
        ShellIo piped = ShellIo.Piped(bytes: this.State.Json, output: ShellOutput.Capture, errors: ShellErrors.Inherit);
        ChildOutput printed = this.Tool(
            arguments:
            [
                .. FingerprintArguments,
                this.Request.SchemaVersion,
                TrustedFileOption,
                trustedFile,
                ReviewCommentsFileOption,
                commentsFile,
            ],
            io: piped
        );
        this.RemoveFiles(files: [trustedFile, commentsFile], output: ShellOutput.Capture, errors: ShellErrors.Inherit);
        byte[] fingerprint = CommandSubstitution.Text(printed.Output.Span);

        return printed.Status == 0 && fingerprint.Length > 0 ? fingerprint : null;
    }
}
