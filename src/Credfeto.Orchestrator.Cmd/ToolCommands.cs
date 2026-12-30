using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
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

// The tool's commands, other than run's: each verb to its runner, with the standard files and environment io gives
// (this process's, or a command's the tick runs in this process, slice 133 of 142 of #252)
internal static class ToolCommands
{
    // The verbs in the order they are matched: the first whose test holds runs; any other command is the main runner's
    private static readonly IReadOnlyList<ToolVerb> Verbs =
    [
        // --version and --self-test answer from the tool itself: oneshot's self-install asks them before using a
        // binary
        new(Matches: SelfCommandParser.IsVerb, Run: RunSelfAsync),
        // The checks reads that ask GitHub (ChecksReadCommandParser) run with the GitHub reader of the main runner
        new(Matches: IsTextVerb, Run: RunTextVerbAsync),
        new(Matches: ConfigCommandParser.IsVerb, Run: RunConfigAsync),
        new(Matches: GitCommandParser.IsVerb, Run: RunGitAsync),
        // agent asks the ssh-agent at a socket for its keys, or stops the run's ssh-agent: it prints nothing
        new(Matches: AgentCommandParser.IsVerb, Run: RunAgentAsync),
        new(Matches: PromptCommandParser.IsVerb, Run: RunPromptAsync),
        new(Matches: PodmanCommandParser.IsVerb, Run: RunPodmanAsync),
        new(Matches: StateCommandParser.IsVerb, Run: RunStateAsync),
    ];

    public static Task<int> RunAsync(string[] args, ToolIo io, CancellationToken cancellationToken)
    {
        ToolVerb? verb = Verbs.FirstOrDefault(candidate => candidate.Matches(args));
        Func<string[], ToolIo, CancellationToken, Task<int>> run = verb?.Run ?? RunCommandAsync;

        return run(args, io, cancellationToken);
    }

    // Whether a command starts no process of its own and reads nothing of this process's but the environment io
    // gives, so the tick can run it in this process: not run's commands, --version and --self-test, git, agent
    // (which reads this process's own arguments) or podman
    public static bool RunsInProcess(string[] args)
    {
        return !RunCommandParser.IsVerb(args)
            && !SelfCommandParser.IsVerb(args)
            && !GitCommandParser.IsVerb(args)
            && !AgentCommandParser.IsVerb(args)
            && !PodmanCommandParser.IsVerb(args);
    }

    private static bool IsTextVerb(IReadOnlyList<string> args)
    {
        return (DiscordCommandParser.IsVerb(args) || ChecksCommandParser.IsVerb(args))
            && !ChecksReadCommandParser.IsRead(args);
    }

    private static Task<int> RunSelfAsync(string[] args, ToolIo io, CancellationToken cancellationToken)
    {
        return SelfCommandRunner
            .CreateDefault(ToolVersion.Of(typeof(ToolCommands).Assembly))
            .RunAsync(args: args, output: io.Text, error: io.Error, cancellationToken: cancellationToken)
            .AsTask();
    }

    private static Task<int> RunAgentAsync(string[] args, ToolIo io, CancellationToken cancellationToken)
    {
        return AgentCommandRunner
            .CreateDefault(rawArguments: ProcessArguments.ReadOwn)
            .RunAsync(args: args, error: io.Error, cancellationToken: cancellationToken)
            .AsTask();
    }

    private static CommandRunner CreateRunner(HttpClient httpClient, Func<string, string?> variable)
    {
        GitHubReader github = new(
            new McpToolCaller(httpClient: httpClient, settings: () => CfwfMcpSettingsLoader.Load(variable))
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

    // discord only prints the payload or text it builds from its arguments and, for the text commands, stdin; checks
    // only prints what a lib/github-status or lib/workflow-board read answers from its arguments and, for the JSON
    // reads, stdin
    private static Task<int> RunTextVerbAsync(string[] args, ToolIo io, CancellationToken cancellationToken)
    {
        return DiscordCommandParser.IsVerb(args)
            ? DiscordCommandRunner
                .RunAsync(
                    args: args,
                    input: io.Input,
                    output: io.Text,
                    error: io.Error,
                    cancellationToken: cancellationToken
                )
                .AsTask()
            : ChecksCommandRunner
                .RunAsync(
                    args: args,
                    input: io.Input,
                    output: io.Text,
                    error: io.Error,
                    cancellationToken: cancellationToken
                )
                .AsTask();
    }

    // config has its own runner: it writes the .env value bytes to stdout untouched, not through Console.Out
    private static async Task<int> RunConfigAsync(string[] args, ToolIo io, CancellationToken cancellationToken)
    {
        await using Stream output = io.Output();

        return await new ConfigCommandRunner(io.Variable).RunAsync(
            args: args,
            output: output,
            error: io.Error,
            cancellationToken: cancellationToken
        );
    }

    // git has its own runner: it writes the bytes git printed to stdout untouched, not through Console.Out; a write
    // runs git with this process's stdout and stderr, so git writes there itself
    private static async Task<int> RunGitAsync(string[] args, ToolIo io, CancellationToken cancellationToken)
    {
        if (GitWriteCommandParser.IsWrite(args))
        {
            return await GitWriteCommandRunner
                .CreateDefault()
                .RunAsync(args: args, error: io.Error, cancellationToken: cancellationToken);
        }

        await using Stream output = io.Output();

        return await GitCommandRunner
            .CreateDefault()
            .RunAsync(args: args, output: output, error: io.Error, cancellationToken: cancellationToken);
    }

    // podman has its own runner: it writes the bytes podman printed to stdout untouched, not through Console.Out; a
    // write runs podman with this process's stdout and stderr, so podman writes there itself
    private static async Task<int> RunPodmanAsync(string[] args, ToolIo io, CancellationToken cancellationToken)
    {
        if (PodmanWriteCommandParser.IsWrite(args))
        {
            return await PodmanWriteCommandRunner
                .CreateDefault()
                .RunAsync(args: args, error: io.Error, cancellationToken: cancellationToken);
        }

        await using Stream output = io.Output();

        return await PodmanCommandRunner
            .CreateDefault()
            .RunAsync(args: args, output: output, error: io.Error, cancellationToken: cancellationToken);
    }

    // prompt has its own runner: it reads none of the files or GitHub data the other commands read, and it writes
    // the prompt's bytes to stdout untouched, not through Console.Out, so text that is not UTF-8 is printed as bash
    // prints it
    private static async Task<int> RunPromptAsync(string[] args, ToolIo io, CancellationToken cancellationToken)
    {
        await using Stream input = io.Input();
        await using Stream output = io.Output();

        return await new PromptCommandRunner(io.Variable).RunAsync(
            args: args,
            input: input,
            output: output,
            error: io.Error,
            cancellationToken: cancellationToken
        );
    }

    // state has its own runner: it writes the bytes a state file holds to stdout untouched, not through Console.Out
    private static async Task<int> RunStateAsync(string[] args, ToolIo io, CancellationToken cancellationToken)
    {
        await using Stream output = io.Output();

        return await new StateCommandRunner(
            queries: new StateQueries(TimeProvider.System),
            input: io.Input,
            environment: io.Variable
        ).RunAsync(args: args, output: output, error: io.Error, cancellationToken: cancellationToken);
    }

    private static async Task<int> RunCommandAsync(string[] args, ToolIo io, CancellationToken cancellationToken)
    {
        await using Stream input = io.Input();
        using HttpClient httpClient = CfwfMcpHttpClient.Create();

        if (GitHubApiCommandParser.IsVerb(args))
        {
            return await RunGitHubApiAsync(
                args: args,
                input: input,
                io: io,
                httpClient: httpClient,
                cancellationToken: cancellationToken
            );
        }

        CommandRunner runner = CreateRunner(httpClient: httpClient, variable: io.Variable);

        return await runner.RunAsync(
            args: args,
            input: input,
            output: io.Text,
            error: io.Error,
            cancellationToken: cancellationToken
        );
    }

    // github-api: the GitHub calls oneshot made with gh, made by the tool itself (cfwf MCP server, else GitHub's API)
    private static async Task<int> RunGitHubApiAsync(
        string[] args,
        Stream input,
        ToolIo io,
        HttpClient httpClient,
        CancellationToken cancellationToken
    )
    {
        await using Stream output = io.Output();
        Func<string, string?> variable = io.Variable;
        string? hostsPath = GhHostsFile.Path(variable);
        string? hosts = hostsPath is null ? null : await ReadTextAsync(path: hostsPath, cancellationToken);
        GitHubApiCommandRunner runner = new(
            api: new GitHubApiClient(httpClient: httpClient, settings: () =>
                GitHubApiSettingsLoader.Load(environment: variable, readFile: path =>
                    StringComparer.Ordinal.Equals(x: path, y: hostsPath) ? hosts : null
                )
            ),
            mcp: new McpToolCaller(httpClient: httpClient, settings: () => CfwfMcpSettingsLoader.Load(variable))
        );

        return await runner.RunAsync(
            args: args,
            input: input,
            output: output,
            error: io.Error,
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
