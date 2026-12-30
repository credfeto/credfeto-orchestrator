using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Discord;
using Credfeto.Orchestrator.Run;

namespace Credfeto.Orchestrator.Cmd;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // SIGTERM and Ctrl+C cancel the running command, which then exits with ExitCodes.Cancelled
        TaskCompletionSource signalled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using PosixSignalRegistration terminate = PosixSignalRegistration.Create(
            signal: PosixSignal.SIGTERM,
            handler: context => Signal(context: context, signalled: signalled)
        );
        using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(
            signal: PosixSignal.SIGINT,
            handler: context => Signal(context: context, signalled: signalled)
        );

        // UTF-8 whatever the locale, as jq and gh print: a prompt goes back to bash byte for byte
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        using CancellationTokenSource shutdown = new();

        // run execs oneshot again (#252): synchronously, on this thread, before anything else starts, so nothing runs
        // beside the exec and the signal mask it sets is the one oneshot gets
        Task<int> run = RunCommandParser.IsVerb(args)
            ? RunOneshotAsync(args: args, cancellationToken: shutdown.Token)
            : ToolCommands.RunAsync(args: args, io: ToolIo.Console, cancellationToken: shutdown.Token);

        if (await Task.WhenAny(run, signalled.Task) != run)
        {
            await shutdown.CancelAsync();
        }

        return await run;
    }

    private static Task<int> RunOneshotAsync(string[] args, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsLinux() && TickCommand.Matches(args))
        {
            return TickFactory
                .Create(new InProcessTool())
                .RunAsync(args: args, cancellationToken: cancellationToken)
                .AsTask();
        }

        if (OperatingSystem.IsLinux() && SessionCommand.Matches(args))
        {
            return RunSessionAsync(args: args, cancellationToken: cancellationToken);
        }

        if (OperatingSystem.IsLinux() && WorkCommand.Matches(args))
        {
            return RunWorkAsync(args: args, cancellationToken: cancellationToken);
        }

        if (OperatingSystem.IsLinux() && (IssuePathCommand.Matches(args) || PullRequestPathCommand.Matches(args)))
        {
            return RunPathAsync(args: args, cancellationToken: cancellationToken);
        }

        return RunCommandRunner
            .CreateDefault(rawArguments: ProcessArguments.ReadOwn)
            .RunAsync(args: args, output: Console.Out, error: Console.Error, cancellationToken: cancellationToken)
            .AsTask();
    }

    // run issue-path (slice 126 of 128 of #252) and run pr-path (slice 127): an Issue's or a pull request's path for
    // oneshot, its request on stdin
    [SupportedOSPlatform("linux")]
    private static async Task<int> RunPathAsync(string[] args, CancellationToken cancellationToken)
    {
        await using Stream input = Console.OpenStandardInput();

        return IssuePathCommand.Matches(args)
            ? await IssuePathCommand.RunAsync(
                args: args,
                input: input,
                error: Console.Error,
                cancellationToken: cancellationToken
            )
            : await PullRequestPathCommand.RunAsync(
                args: args,
                input: input,
                error: Console.Error,
                cancellationToken: cancellationToken
            );
    }

    // run work-prepare, work-ready, work-start and work-prompts (slice 127 of 128 of #252): the steps of oneshot's Work
    // block, each request on stdin
    [SupportedOSPlatform("linux")]
    private static async Task<int> RunWorkAsync(string[] args, CancellationToken cancellationToken)
    {
        await using Stream input = Console.OpenStandardInput();

        return await WorkCommand.RunAsync(
            args: args,
            input: input,
            error: Console.Error,
            cancellationToken: cancellationToken
        );
    }

    // run session (slice 127 of 128 of #252): a work item's session and the steps after it for oneshot, its request on
    // stdin
    [SupportedOSPlatform("linux")]
    private static async Task<int> RunSessionAsync(string[] args, CancellationToken cancellationToken)
    {
        await using Stream input = Console.OpenStandardInput();

        return await SessionCommand.RunAsync(
            args: args,
            input: input,
            error: Console.Error,
            cancellationToken: cancellationToken
        );
    }

    private static void Signal(PosixSignalContext context, TaskCompletionSource signalled)
    {
        context.Cancel = true;
        signalled.TrySetResult();
    }
}
