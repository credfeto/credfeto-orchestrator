using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Unicode;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run;

// run check prints "ready" for arguments run exec would take; run exec puts back the process state the .NET runtime
// changed at start-up (SIGPIPE ignored, the soft open-files limit raised to the hard one) as bash had it, then runs
// oneshot again with execv, so the oneshot it runs gets the arguments, environment, descriptors and process state a
// direct exec gives it (#252). The environment is never changed: execv passes environ on as it is. With --start-up
// (slice 110 of ~119), run exec first runs the start-up checks main would have run next (StartUpChecks); when one
// stops the run, or oneshot is not run at all, it stops the run's ssh-agent as oneshot's EXIT trap would have. Since
// slice 113 of ~120 the oneshot it runs after them gets one more environment entry, ORCHESTRATOR_RUN_CGROUP_PARENT,
// the PODMAN_CGROUP_PARENT the cgroup leaf set (lib/pinned-exec's take_run_exec_mark takes it and removes it). With
// --child (slice 117 of ~123) run exec starts that oneshot as its child instead (the same path, arguments, environment,
// descriptors and process state the exec would have given it), waits for it, sends on to it the signals that would
// have reached it had it been this process, and ends as it ended: the same exit status, or the same signal. Its
// re-run takes the mark by its parent's pid, which is the pid bash marked (lib/pinned-exec's take_run_exec_mark). With
// --loop (slice 118 of ~123) it also drives that child's per-item loop over the work queue it read: the child asks it
// for the next item before each one, over a channel the child opens through this process's descriptor table
// (LoopChannel, LoopSkeleton), and with --pr-read (slice 119 of ~126) it reads a pull request item's pull request for
// it when asked (PullRequestRead), and with --pr-blocked (slice 120 of ~127) takes that pull request's Blocked step
// (PullRequestBlocked), and with --pr-blocked-side (slice 121 of ~128) the Blocked side of one it found Blocked
// (PullRequestBlockedSide), and with --pr-blocked-notice (slice 122 of ~128) the Discord blocked notice of one its side
// left Blocked (PullRequestBlockedNotice), and with --pr-standoff (slice 123 of ~132) the stand-off check of one its
// Blocked step answered unblocked (PullRequestStandOff), and with --pr-rest (slice 124 of ~128) the rest of the direct
// pull-request path of one its stand-off check answered none (PullRequestRest).
public sealed class RunCommandRunner
{
    public const int Ready = 0;

    public const int Failure = 1;

    public const int Usage = 2;

    public const int Refused = 3;

    public const string CgroupParentVariable = "ORCHESTRATOR_RUN_CGROUP_PARENT";

    // Set to 1 for the oneshot run exec runs when the tool took the run lock on descriptor 9 and ran the daily digest
    // (slice 114 of ~122), and removed otherwise (lib/pinned-exec's take_run_exec_mark takes it and removes it)
    public const string LockedVariable = "ORCHESTRATOR_RUN_LOCKED";

    // Set with the lock mark for the oneshot run exec runs (slice 115 of ~122) to the GitHub login the tool's run
    // resolved after the GitHub health gate and the invitations, empty when it could not (lib/pinned-exec's
    // take_run_exec_mark takes it and removes it; main then keeps it as _GH_ME)
    public const string LoginVariable = "ORCHESTRATOR_RUN_GH_ME";

    // Set with the lock mark for the oneshot run exec runs (slice 116 of ~122) to the descriptor holding the work
    // queue's answer (the tool's discovery work-queue answer, from the removed temporary file read_work_queue used), and
    // removed otherwise (lib/pinned-exec's take_run_exec_mark reads it, closes it and removes the variable)
    public const string WorkQueueVariable = "ORCHESTRATOR_RUN_WORK_QUEUE";

    // Set for the child oneshot run exec --loop starts (slice 118 of ~123) to where its loop's channel is (LoopChannel's
    // Location) when the run handed it the work queue and made the channel, and removed otherwise (lib/pinned-exec's
    // take_run_exec_mark takes it and removes it)
    public const string LoopVariable = "ORCHESTRATOR_RUN_LOOP";

    // The most digits a login retry count or delay may have: run leaves larger values to bash
    private const int MAX_LOGIN_DIGITS = 9;

    private const int SIGCHLD = 17;

    // The signals sent on to a child run exec waits for (SIGHUP, SIGINT, SIGQUIT, SIGUSR1, SIGUSR2, SIGALRM, SIGTERM,
    // SIGSTKFLT, SIGXCPU, SIGXFSZ, SIGVTALRM, SIGPROF, SIGIO, SIGPWR and SIGSYS): those a kill can send whose default
    // ends this process (or that the runtime catches to end it), which oneshot, had it been this process, would have got
    // instead. Not the faults the runtime handles (SIGILL, SIGTRAP, SIGABRT, SIGBUS, SIGFPE, SIGSEGV), SIGPIPE (which
    // the runtime ignores), the real-time signals (the runtime's own among them), nor the job-control stops. One bash
    // ignored stays ignored in both.
    private const ulong FORWARDED =
        (1UL << 0)
        | (1UL << 1)
        | (1UL << 2)
        | (1UL << 9)
        | (1UL << 11)
        | (1UL << 13)
        | (1UL << 14)
        | (1UL << 15)
        | (1UL << 23)
        | (1UL << 24)
        | (1UL << 25)
        | (1UL << 26)
        | (1UL << 28)
        | (1UL << 29)
        | (1UL << 30);

    private readonly IProcessImage _process;
    private readonly Func<IReadOnlyList<ReadOnlyMemory<byte>>?> _rawArguments;
    private readonly StartUpChecks _startUp;

    // rawArguments gives the bytes of the process's command line, the program first (/proc/self/cmdline), or null when
    // they cannot be read
    public RunCommandRunner(
        IProcessImage process,
        Func<IReadOnlyList<ReadOnlyMemory<byte>>?> rawArguments,
        StartUpChecks startUp
    )
    {
        this._process = process;
        this._rawArguments = rawArguments;
        this._startUp = startUp;
    }

    public static RunCommandRunner CreateDefault(Func<IReadOnlyList<ReadOnlyMemory<byte>>?> rawArguments)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("run execs oneshot, which runs on Linux only");
        }

        Stream output = Console.OpenStandardOutput();
        Stream error = Console.OpenStandardError();
        BashLog log = new(
            output: output,
            outputIsTerminal: Terminal.Is(Terminal.OUTPUT),
            error: error,
            errorIsTerminal: Terminal.Is(Terminal.ERROR)
        );

        return new(
            process: new ProcessImage(),
            rawArguments: rawArguments,
            startUp: new(
                tools: new StartUpTools(
                    getVariable: Environment.GetEnvironmentVariable,
                    environment: ProcessEnvironment.ReadOwn,
                    error: Console.Error
                ),
                log: log
            )
        );
    }

    // The start-up checks are awaited, so the exec may run on another thread than the caller's: Restore sets the
    // blocked set on the thread that then calls execv, which is the mask oneshot gets
    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        RunCommand? command = RunCommandParser.Parse(args: args, error: out string problem);

        if (command is null)
        {
            await error.WriteLineAsync($"run: {problem}".AsMemory(), cancellationToken);

            return Usage;
        }

        IReadOnlyList<ReadOnlyMemory<byte>>? raw = this.Arguments(args);

        if (raw is null)
        {
            await error.WriteLineAsync("run: the command line could not be read".AsMemory(), cancellationToken);

            return Refused;
        }

        ReadOnlyMemory<byte> oneshot = raw[command.Oneshot];
        StartUpValues? startUp = command.StartUp is null
            ? null
            : Values(options: command.StartUp, args: args, raw: raw, blockedSignals: command.BlockedSignals);
        bool check = StringComparer.Ordinal.Equals(x: command.Query, y: RunCommandParser.Check);
        string? refusal = this.Refusal(command: command, oneshot: oneshot.Span)
            ?? StartUpRefusal(command: command, raw: raw)
            ?? (startUp is null ? null : this._startUp.Refusal())
            ?? (startUp is not null && check ? this._startUp.LockRefusal(startUp) : null);

        if (refusal is null && check)
        {
            await output.WriteAsync("ready\n".AsMemory(), cancellationToken);

            return Ready;
        }

        (int status, bool ran) = refusal is null
            ? await this.StartUpAndExecAsync(
                command: command,
                startUp: startUp,
                raw: raw,
                oneshot: oneshot,
                error: error,
                cancellationToken: cancellationToken
            )
            : (await RefuseAsync(refusal: refusal, error: error, cancellationToken: cancellationToken), false);

        // Returning without having run oneshot: what oneshot's EXIT trap would have done (a child that ran had its own)
        if (startUp is not null && !check && !ran)
        {
            await this._startUp.StopSshAgentAsync(values: startUp, cancellationToken: cancellationToken);
        }

        return status;
    }

    private static async ValueTask<int> RefuseAsync(
        string refusal,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        await error.WriteLineAsync($"run: {refusal}".AsMemory(), cancellationToken);

        return Refused;
    }

    // Returns only when oneshot was not run: the start-up checks stopped the run, having said why, or the exec failed;
    // with --child also when the child oneshot ran and ended (ran then true), with the status to exit with
    private async ValueTask<(int Status, bool Ran)> StartUpAndExecAsync(
        RunCommand command,
        StartUpValues? startUp,
        IReadOnlyList<ReadOnlyMemory<byte>> raw,
        ReadOnlyMemory<byte> oneshot,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        int handedBack = -1;
        int itemCount = 0;

        if (startUp is not null)
        {
            // The commands the checks run (gpg, ssh-add, curl) get the signal dispositions and open-files limit bash's
            // children got, so they are put back before the checks, not only before the exec
            string? notRestored = this.Restore(command);

            if (notRestored is not null)
            {
                await error.WriteLineAsync($"run: {notRestored}".AsMemory(), cancellationToken);

                return (Refused, false);
            }

            StartUpOutcome outcome = await this._startUp.RunAsync(
                values: startUp,
                cancellationToken: cancellationToken
            );

            if (outcome.StopStatus is not null)
            {
                return (outcome.StopStatus.Value, false);
            }

            string? notSet = this.HandBack(outcome);

            if (notSet is not null)
            {
                await error.WriteLineAsync($"run: {notSet}".AsMemory(), cancellationToken);

                return (Failure, false);
            }

            handedBack = outcome.Locked ? outcome.WorkQueue : -1;
            itemCount = outcome.ItemCount;
        }

        if (command.Child)
        {
            return await this.RunChildAsync(
                command: command,
                raw: raw,
                oneshot: oneshot,
                queue: (handedBack, itemCount),
                error: error,
                cancellationToken: cancellationToken
            );
        }

        string failure = this.Exec(command: command, raw: raw, oneshot: oneshot, out int status);
        await error.WriteLineAsync($"run: {failure}".AsMemory(), cancellationToken);

        return (status, false);
    }

    // The loop's service (slice 118 of ~123): the channel and the skeleton over the work queue's items, with the pull
    // request reader with --pr-read (slice 119 of ~126), the Blocked step with --pr-blocked (slice 120 of ~127) and its
    // Blocked side with --pr-blocked-side (slice 121 of ~128) and the Discord blocked notice with --pr-blocked-notice
    // (slice 122 of ~128), and the stand-off check with --pr-standoff (slice 123 of ~132), and the rest of the path
    // with --pr-rest (slice 124 of ~128), and an Issue's path from its fingerprint on with --issue-path (slice 125 of 128)
    private static LoopService Loop(RunCommand command, LoopChannel channel, int count)
    {
        PullRequestRead? reader =
            command.PrRead && OperatingSystem.IsLinux()
                ? new PullRequestRead(new PullRequestReadTools(command.BlockedSignals))
                : null;
        PullRequestBlocked? blocked =
            command.PrBlocked && OperatingSystem.IsLinux()
                ? new PullRequestBlocked(new PullRequestBlockedTools(command.BlockedSignals))
                : null;
        PullRequestBlockedSide? side =
            command.PrBlockedSide && OperatingSystem.IsLinux()
                ? new PullRequestBlockedSide(new PullRequestBlockedSideTools(command.BlockedSignals))
                : null;
        PullRequestBlockedNotice? notice =
            command.PrBlockedNotice && OperatingSystem.IsLinux()
                ? new PullRequestBlockedNotice(new PullRequestBlockedNoticeTools(command.BlockedSignals))
                : null;
        PullRequestStandOff? standOff =
            command.PrStandOff && OperatingSystem.IsLinux()
                ? new PullRequestStandOff(new PullRequestStandOffTools(command.BlockedSignals))
                : null;
        PullRequestRest? rest =
            command.PrRest && OperatingSystem.IsLinux()
                ? new PullRequestRest(new PullRequestRestTools(command.BlockedSignals))
                : null;
        IssuePath? issue =
            command.IssuePath && OperatingSystem.IsLinux()
                ? new IssuePath(
                    tools: new IssuePathTools(command.BlockedSignals),
                    fingerprints: new FingerprintCalculator()
                )
                : null;

        return new(
            channel: channel,
            skeleton: new(
                count: count,
                reader: reader,
                blocked: blocked,
                side: side,
                notice: notice,
                standOff: standOff,
                rest: rest,
                issue: issue
            )
        );
    }

    // --child (slice 117 of ~123): oneshot started as the exec would have run it, the work queue's descriptor
    // (queue.Descriptor, -1 for none) then closed here, as the child has its own; waited for, and ended as it ended. Ran
    // is false only when it could not be started. With --loop (slice 118 of ~123) and a work queue handed over, the
    // child's loop runs over queue.ItemCount items, driven from here.
    private async ValueTask<(int Status, bool Ran)> RunChildAsync(
        RunCommand command,
        IReadOnlyList<ReadOnlyMemory<byte>> raw,
        ReadOnlyMemory<byte> oneshot,
        (int Descriptor, int ItemCount) queue,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        int handedBack = queue.Descriptor;
        LoopChannel? channel = command.Loop && handedBack >= 0 ? this._process.OpenLoopChannel() : null;
        string? notSet = channel is null
            ? this._process.UnsetVariable(LoopVariable)
            : this._process.SetVariable(name: LoopVariable, value: Encoding.ASCII.GetBytes(channel.Location));

        if (notSet is not null)
        {
            await error.WriteLineAsync($"run: {notSet}".AsMemory(), cancellationToken);

            return (Failure, false);
        }

        string? notRestored = this.Restore(command);

        if (notRestored is not null)
        {
            await error.WriteLineAsync($"run: {notRestored}".AsMemory(), cancellationToken);

            return (Refused, false);
        }

        ReadOnlyMemory<byte>[] arguments = [oneshot, .. raw.Skip(command.Arguments)];
        int pid = this._process.Spawn(path: oneshot.Span, arguments: arguments, blockedSignals: command.BlockedSignals);

        if (handedBack >= 0)
        {
            this._process.Close(handedBack);
        }

        if (pid <= 0)
        {
            await error.WriteLineAsync(
                $"run: {Display(oneshot.Span)} could not be run (errno {-pid})".AsMemory(),
                cancellationToken
            );

            return (Failure, false);
        }

        int waitStatus = this._process.WaitForwarding(
            pid: pid,
            forward: FORWARDED & ~command.IgnoredSignals,
            loop: channel is null ? null : Loop(command: command, channel: channel, count: queue.ItemCount)
        );

        if (waitStatus < 0)
        {
            await error.WriteLineAsync(
                $"run: {Display(oneshot.Span)} could not be waited for (errno {-waitStatus})".AsMemory(),
                cancellationToken
            );

            return (Failure, true);
        }

        return (this._process.EndAs(waitStatus), true);
    }

    // The environment entries the oneshot run exec runs takes the start-up's results from: null when set, else why not
    private string? HandBack(StartUpOutcome outcome)
    {
        return this._process.SetVariable(name: CgroupParentVariable, value: outcome.CgroupParent.Span)
            ?? this._process.SetVariable(name: LockedVariable, value: outcome.Locked ? "1"u8 : "0"u8)
            ?? (outcome.Locked ? this._process.SetVariable(name: LoginVariable, value: outcome.Login.Span) : null)
            ?? (
                outcome.Locked && outcome.WorkQueue >= 0
                    ? this._process.SetVariable(name: WorkQueueVariable, value: Number(outcome.WorkQueue))
                    : this._process.UnsetVariable(WorkQueueVariable)
            );
    }

    private static StartUpValues Values(
        StartUpOptions options,
        IReadOnlyList<string> args,
        IReadOnlyList<ReadOnlyMemory<byte>> raw,
        ulong blockedSignals
    )
    {
        return new(
            Command: raw[options.Command],
            EnvFile: raw[options.EnvFile],
            OneshotDirectory: args[options.OneshotDirectory],
            CheckoutDirectory: args[options.CheckoutDirectory],
            OneshotDirectoryBytes: raw[options.OneshotDirectory],
            CheckoutDirectoryBytes: raw[options.CheckoutDirectory],
            User: args[options.User],
            StateDirectory: args[options.StateDirectory],
            Owner: Text(args: args, index: options.Owner) ?? string.Empty,
            Path: Text(args: args, index: options.Path),
            Home: Text(args: args, index: options.Home),
            SshAuthSock: Text(args: args, index: options.SshAuthSock),
            ConfigDirectory: args[options.ConfigDirectory],
            ConfigDirectoryBytes: raw[options.ConfigDirectory],
            SshAuthSockBytes: options.SshAuthSock is null ? null : raw[options.SshAuthSock.Value],
            BlockedSignals: blockedSignals,
            Work: args[options.Work],
            RetentionDays: args[options.RetentionDays]
        )
        {
            StatusUrl = raw[options.StatusUrl],
            McpUrl = raw[options.McpUrl],
            Components = [.. options.Components.Select(index => raw[index])],
            SeriousImpacts = [.. options.SeriousImpacts.Select(index => raw[index])],
            OutageStatuses = [.. options.OutageStatuses.Select(index => raw[index])],
            LoginAttempts = args[options.LoginAttempts],
            LoginDelay = args[options.LoginDelay],
            PrioritiesUrl = raw[options.PrioritiesUrl],
            PrioritiesAttempts = args[options.PrioritiesAttempts],
            PrioritiesDelay = args[options.PrioritiesDelay],
        };
    }

    private static string? Text(IReadOnlyList<string> args, int? index)
    {
        return index is null ? null : args[index.Value];
    }

    // The version line runs git -C in the oneshot and checkout directories, which must reach git as bash gave them, the
    // stale-checkout check's notice names a file in the state directory after the owner, and config validate takes the
    // config directory as text. The checks wait for the commands they run, which a SIGCHLD bash ignored would reap
    // before they could be waited for.
    private static string? StartUpRefusal(RunCommand command, IReadOnlyList<ReadOnlyMemory<byte>> raw)
    {
        StartUpOptions? options = command.StartUp;

        if (options is null)
        {
            return null;
        }

        if (((command.IgnoredSignals >> (SIGCHLD - 1)) & 1) != 0)
        {
            return "SIGCHLD is ignored";
        }

        if (!IsUtf8(raw[options.ConfigDirectory].Span))
        {
            return "the config directory is not UTF-8";
        }

        if (!IsUtf8(raw[options.OneshotDirectory].Span) || !IsUtf8(raw[options.CheckoutDirectory].Span))
        {
            return "the oneshot or checkout directory is not UTF-8";
        }

        // resolve_gh_me's [ "${attempt}" -le "${GH_USER_RETRY_ATTEMPTS}" ] and [ "${GH_USER_RETRY_DELAY_SECS}" -gt 0 ]
        // on what lib/globals let through: plain ASCII decimal numbers only, the count from 1
        if (
            !IsDecimal(text: raw[options.LoginAttempts].Span, first: (byte)'1')
            || !IsDecimal(text: raw[options.LoginDelay].Span, first: (byte)'0')
        )
        {
            return "the login retry count or delay is not a plain decimal number";
        }

        // lib/globals' [[ =~ ^[1-9][0-9]*$ ]] and [[ =~ ^[0-9]+$ ]] for the work queue's retries (slice 116 of ~122), which
        // in some locales let other digits through: plain ASCII decimal numbers only, the count from 1
        if (
            !IsDecimal(text: raw[options.PrioritiesAttempts].Span, first: (byte)'1')
            || !IsDecimal(text: raw[options.PrioritiesDelay].Span, first: (byte)'0')
        )
        {
            return "the priorities retry count or delay is not a plain decimal number";
        }

        bool ownerIsUtf8 = options.Owner is null || IsUtf8(raw[options.Owner.Value].Span);

        return IsUtf8(raw[options.StateDirectory].Span) && ownerIsUtf8
            ? null
            : "the state directory or the owner is not UTF-8";
    }

    // 1 to MAX_LOGIN_DIGITS ASCII digits, the first from first to 9
    private static bool IsDecimal(ReadOnlySpan<byte> text, byte first)
    {
        return text.Length is > 0 and <= MAX_LOGIN_DIGITS
            && text[0] >= first
            && text.IndexOfAnyExceptInRange((byte)'0', (byte)'9') < 0;
    }

    private static bool IsUtf8(ReadOnlySpan<byte> bytes)
    {
        return Utf8.IsValid(bytes) && !bytes.Contains((byte)0);
    }

    // Returns only when oneshot was not run: why, and the exit status
    private string Exec(
        RunCommand command,
        IReadOnlyList<ReadOnlyMemory<byte>> raw,
        ReadOnlyMemory<byte> oneshot,
        out int status
    )
    {
        string? notRestored = this.Restore(command);

        if (notRestored is not null)
        {
            status = Refused;

            return notRestored;
        }

        // oneshot's $0 is the path it was run as, then its own arguments
        ReadOnlyMemory<byte>[] arguments = [oneshot, .. raw.Skip(command.Arguments)];
        int errno = this._process.Exec(path: oneshot.Span, arguments: arguments);
        status = Failure;

        return $"{Display(oneshot.Span)} could not be run (errno {errno})";
    }

    private string? Restore(RunCommand command)
    {
        return this._process.Restore(
            ignoredSignals: command.IgnoredSignals,
            blockedSignals: command.BlockedSignals,
            openFiles: command.OpenFiles
        );
    }

    private string? Refusal(RunCommand command, ReadOnlySpan<byte> oneshot)
    {
        if (oneshot.Contains((byte)0))
        {
            return "the oneshot path holds a NUL";
        }

        // A child run exec waits for: with SIGCHLD ignored the kernel reaps it, and how it ended is lost
        if (command.Child && ((command.IgnoredSignals >> (SIGCHLD - 1)) & 1) != 0)
        {
            return "SIGCHLD is ignored";
        }

        string? cannotRun = this._process.CannotRun(oneshot);

        if (cannotRun is not null)
        {
            return $"{Display(oneshot)}: {cannotRun}";
        }

        ulong? hard = this._process.OpenFilesHardLimit();

        if (hard is null)
        {
            return "the open-files limit cannot be read";
        }

        return command.OpenFiles > hard.Value
            ? $"the open-files limit {command.OpenFiles} is above the hard limit {hard.Value}"
            : null;
    }

    // The raw bytes of args, the last args.Count entries of the command line (before them: the program, and the dll
    // when run by dotnet). null when they cannot be read or do not match args where args are plain ASCII.
    private IReadOnlyList<ReadOnlyMemory<byte>>? Arguments(IReadOnlyList<string> args)
    {
        IReadOnlyList<ReadOnlyMemory<byte>>? all = this._rawArguments();

        if (all is null || all.Count < args.Count)
        {
            return null;
        }

        ReadOnlyMemory<byte>[] own = [.. all.Skip(all.Count - args.Count)];

        for (int i = 0; i < args.Count; ++i)
        {
            if (Ascii.IsValid(args[i]) && !Encoding.ASCII.GetBytes(args[i]).AsSpan().SequenceEqual(own[i].Span))
            {
                return null;
            }
        }

        return own;
    }

    private static byte[] Number(int value)
    {
        return Encoding.ASCII.GetBytes(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static string Display(ReadOnlySpan<byte> path)
    {
        return Encoding.UTF8.GetString(path);
    }
}
