using System;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Agents;
using Credfeto.Orchestrator.Commands;
using Credfeto.Orchestrator.Config;
using Credfeto.Orchestrator.Discord;
using Credfeto.Orchestrator.Discovery;
using Credfeto.Orchestrator.Fingerprints;
using Credfeto.Orchestrator.Git;
using Credfeto.Orchestrator.GitHub;
using Credfeto.Orchestrator.GitHub.Api;
using Credfeto.Orchestrator.Install;
using Credfeto.Orchestrator.Podman;
using Credfeto.Orchestrator.Predicates;
using Credfeto.Orchestrator.Run;
using Credfeto.Orchestrator.State;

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
            : RunAsync(args: args, cancellationToken: shutdown.Token);

        if (await Task.WhenAny(run, signalled.Task) != run)
        {
            await shutdown.CancelAsync();
        }

        return await run;
    }

    private static CommandRunner CreateRunner(HttpClient httpClient)
    {
        GitHubReader github = new(
            new McpToolCaller(httpClient: httpClient, settings: static () =>
                CfwfMcpSettingsLoader.Load(Environment.GetEnvironmentVariable)
            )
        );
        UrlReader urls = new();
        RetryDelay delay = new();

        return new(
            fingerprints: new FingerprintCalculator(),
            files: new FileContentReader(),
            github: github,
            discovery: new(
                priorities: new PriorityFeed(urls: urls, delay: delay),
                trustedLogins: new TrustedLoginsReader(github: github, delay: delay),
                health: new GitHubIncidentGate(urls)
            )
        );
    }

    private static Task<int> RunOneshotAsync(string[] args, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsLinux() && TickCommand.Matches(args))
        {
            return TickFactory.Create().RunAsync(args: args, cancellationToken: cancellationToken).AsTask();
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

    private static Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        // --version and --self-test answer from the tool itself: oneshot's self-install asks them before using a binary
        if (SelfCommandParser.IsVerb(args))
        {
            return SelfCommandRunner
                .CreateDefault(ToolVersion.Of(typeof(Program).Assembly))
                .RunAsync(args: args, output: Console.Out, error: Console.Error, cancellationToken: cancellationToken)
                .AsTask();
        }

        // The checks reads that ask GitHub (ChecksReadCommandParser) run with the GitHub reader below
        if (
            (DiscordCommandParser.IsVerb(args) || ChecksCommandParser.IsVerb(args))
            && !ChecksReadCommandParser.IsRead(args)
        )
        {
            return RunTextVerbAsync(args: args, cancellationToken: cancellationToken);
        }

        if (ConfigCommandParser.IsVerb(args))
        {
            return RunConfigAsync(args: args, cancellationToken: cancellationToken);
        }

        if (GitCommandParser.IsVerb(args))
        {
            return RunGitAsync(args: args, cancellationToken: cancellationToken);
        }

        // agent asks the ssh-agent at a socket for its keys, or stops the run's ssh-agent: it prints nothing
        if (AgentCommandParser.IsVerb(args))
        {
            return AgentCommandRunner
                .CreateDefault(rawArguments: ProcessArguments.ReadOwn)
                .RunAsync(args: args, error: Console.Error, cancellationToken: cancellationToken)
                .AsTask();
        }

        if (PromptCommandParser.IsVerb(args))
        {
            return RunPromptAsync(args: args, cancellationToken: cancellationToken);
        }

        if (PodmanCommandParser.IsVerb(args))
        {
            return RunPodmanAsync(args: args, cancellationToken: cancellationToken);
        }

        if (StateCommandParser.IsVerb(args))
        {
            return RunStateAsync(args: args, cancellationToken: cancellationToken);
        }

        return RunCommandAsync(args: args, cancellationToken: cancellationToken);
    }

    // discord only prints the payload or text it builds from its arguments and, for the text commands, stdin; checks
    // only prints what a lib/github-status or lib/workflow-board read answers from its arguments and, for the JSON
    // reads, stdin
    private static Task<int> RunTextVerbAsync(string[] args, CancellationToken cancellationToken)
    {
        return DiscordCommandParser.IsVerb(args)
            ? DiscordCommandRunner
                .RunAsync(args: args, output: Console.Out, error: Console.Error, cancellationToken: cancellationToken)
                .AsTask()
            : ChecksCommandRunner
                .RunAsync(
                    args: args,
                    input: Console.OpenStandardInput,
                    output: Console.Out,
                    error: Console.Error,
                    cancellationToken: cancellationToken
                )
                .AsTask();
    }

    // config has its own runner: it writes the .env value bytes to stdout untouched, not through Console.Out
    private static async Task<int> RunConfigAsync(string[] args, CancellationToken cancellationToken)
    {
        await using Stream output = Console.OpenStandardOutput();

        return await new ConfigCommandRunner(Environment.GetEnvironmentVariable).RunAsync(
            args: args,
            output: output,
            error: Console.Error,
            cancellationToken: cancellationToken
        );
    }

    // git has its own runner: it writes the bytes git printed to stdout untouched, not through Console.Out; a write
    // runs git with this process's stdout and stderr, so git writes there itself
    private static async Task<int> RunGitAsync(string[] args, CancellationToken cancellationToken)
    {
        if (GitWriteCommandParser.IsWrite(args))
        {
            return await GitWriteCommandRunner
                .CreateDefault()
                .RunAsync(args: args, error: Console.Error, cancellationToken: cancellationToken);
        }

        await using Stream output = Console.OpenStandardOutput();

        return await GitCommandRunner
            .CreateDefault()
            .RunAsync(args: args, output: output, error: Console.Error, cancellationToken: cancellationToken);
    }

    // podman has its own runner: it writes the bytes podman printed to stdout untouched, not through Console.Out; a
    // write runs podman with this process's stdout and stderr, so podman writes there itself
    private static async Task<int> RunPodmanAsync(string[] args, CancellationToken cancellationToken)
    {
        if (PodmanWriteCommandParser.IsWrite(args))
        {
            return await PodmanWriteCommandRunner
                .CreateDefault()
                .RunAsync(args: args, error: Console.Error, cancellationToken: cancellationToken);
        }

        await using Stream output = Console.OpenStandardOutput();

        return await PodmanCommandRunner
            .CreateDefault()
            .RunAsync(args: args, output: output, error: Console.Error, cancellationToken: cancellationToken);
    }

    // prompt has its own runner: it reads none of the files or GitHub data the other commands read, and it writes
    // the prompt's bytes to stdout untouched, not through Console.Out, so text that is not UTF-8 is printed as bash
    // prints it
    private static async Task<int> RunPromptAsync(string[] args, CancellationToken cancellationToken)
    {
        await using Stream input = Console.OpenStandardInput();
        await using Stream output = Console.OpenStandardOutput();

        return await new PromptCommandRunner(Environment.GetEnvironmentVariable).RunAsync(
            args: args,
            input: input,
            output: output,
            error: Console.Error,
            cancellationToken: cancellationToken
        );
    }

    // state has its own runner: it writes the bytes a state file holds to stdout untouched, not through Console.Out
    private static async Task<int> RunStateAsync(string[] args, CancellationToken cancellationToken)
    {
        await using Stream output = Console.OpenStandardOutput();

        return await StateCommandRunner
            .CreateDefault()
            .RunAsync(args: args, output: output, error: Console.Error, cancellationToken: cancellationToken);
    }

    private static async Task<int> RunCommandAsync(string[] args, CancellationToken cancellationToken)
    {
        await using Stream input = Console.OpenStandardInput();
        using HttpClient httpClient = CfwfMcpHttpClient.Create();

        if (GitHubApiCommandParser.IsVerb(args))
        {
            return await RunGitHubApiAsync(
                args: args,
                input: input,
                httpClient: httpClient,
                cancellationToken: cancellationToken
            );
        }

        CommandRunner runner = CreateRunner(httpClient);

        return await runner.RunAsync(
            args: args,
            input: input,
            output: Console.Out,
            error: Console.Error,
            cancellationToken: cancellationToken
        );
    }

    // github-api: the GitHub calls oneshot made with gh, made by the tool itself (cfwf MCP server, else GitHub's API)
    private static async Task<int> RunGitHubApiAsync(
        string[] args,
        Stream input,
        HttpClient httpClient,
        CancellationToken cancellationToken
    )
    {
        await using Stream output = Console.OpenStandardOutput();
        string? hostsPath = GhHostsFile.Path(Environment.GetEnvironmentVariable);
        string? hosts = hostsPath is null ? null : await ReadTextAsync(path: hostsPath, cancellationToken);
        GitHubApiCommandRunner runner = new(
            api: new GitHubApiClient(httpClient: httpClient, settings: () =>
                GitHubApiSettingsLoader.Load(environment: Environment.GetEnvironmentVariable, readFile: path =>
                    StringComparer.Ordinal.Equals(x: path, y: hostsPath) ? hosts : null
                )
            ),
            mcp: new McpToolCaller(httpClient: httpClient, settings: static () =>
                CfwfMcpSettingsLoader.Load(Environment.GetEnvironmentVariable)
            )
        );

        return await runner.RunAsync(
            args: args,
            input: input,
            output: output,
            error: Console.Error,
            cancellationToken: cancellationToken
        );
    }

    // A file's text, null when it cannot be read (gh's hosts.yml for the token fallback)
    private static async ValueTask<string?> ReadTextAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllTextAsync(path: path, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
