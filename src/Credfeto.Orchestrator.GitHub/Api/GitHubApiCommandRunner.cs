using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// Runs a github-api call (GitHubApiCommandParser) as the tool's own GitHub call: through the cfwf MCP server where it
// has a tool that does exactly what gh did, else a REST or GraphQL request of the tool's own, sent where gh sent it
// (GitHubApiSettingsLoader). It prints what gh printed for the call shape and exits 0 when gh did, 1 when gh failed
// (its message on stderr) and 2 for arguments it does not take; a GitHub failure body is printed as gh printed it
public sealed partial class GitHubApiCommandRunner
{
    public const int SUCCESS = 0;

    public const int FAILED = 1;

    public const int USAGE = 2;

    private readonly IGitHubApiClient _api;
    private readonly IMcpToolCaller _mcp;

    public GitHubApiCommandRunner(IGitHubApiClient api, IMcpToolCaller mcp)
    {
        this._api = api;
        this._mcp = mcp;
    }

    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        Stream input,
        Stream output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        GitHubApiCommand? command = GitHubApiCommandParser.Parse(args: args, error: out string problem);

        if (command is null || command.Jq.Length > 0 && !GhJq.IsKnown(command.Jq))
        {
            string message = "github-api: " + (command is null ? problem : "--jq program not supported: " + command.Jq);
            await error.WriteLineAsync(buffer: message.AsMemory(), cancellationToken: cancellationToken);

            return USAGE;
        }

        GitHubApiAnswer answer = await this.AnswerAsync(
            command: command,
            input: input,
            cancellationToken: cancellationToken
        );

        await output.WriteAsync(buffer: answer.Output, cancellationToken: cancellationToken);
        await output.FlushAsync(cancellationToken);

        if (answer.Error.Length > 0)
        {
            await error.WriteLineAsync(buffer: answer.Error.AsMemory(), cancellationToken: cancellationToken);
            await error.FlushAsync(cancellationToken);
        }

        return answer.Status;
    }

    private async ValueTask<GitHubApiAnswer> AnswerAsync(
        GitHubApiCommand command,
        Stream input,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await this.CallAsync(command: command, input: input, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is GitHubApiException or GitHubReadException or JqException)
        {
            return Failed(exception.Message);
        }
    }

    private ValueTask<GitHubApiAnswer> CallAsync(
        GitHubApiCommand command,
        Stream input,
        CancellationToken cancellationToken
    )
    {
        return command.Operation switch
        {
            GitHubApiOperation.GRAPHQL => this.GraphQlAsync(command: command, input: input, cancellationToken),
            GitHubApiOperation.REST => this.RestAsync(command: command, cancellationToken: cancellationToken),
            GitHubApiOperation.VIEW => this.ViewAsync(command: command, cancellationToken: cancellationToken),
            GitHubApiOperation.LABEL_ADD => this.LabelAddAsync(command: command, cancellationToken: cancellationToken),
            GitHubApiOperation.LABEL_REMOVE => this.LabelRemoveAsync(command, cancellationToken),
            GitHubApiOperation.COMMENT => this.CommentAsync(command: command, cancellationToken: cancellationToken),
            GitHubApiOperation.MERGE => this.MergeAsync(command: command, cancellationToken: cancellationToken),
            GitHubApiOperation.ISSUE_LIST => this.IssueListAsync(command: command, cancellationToken),
            GitHubApiOperation.ISSUE_CREATE => this.IssueCreateAsync(command: command, cancellationToken),
            GitHubApiOperation.LABEL_CREATE => this.LabelCreateAsync(command: command, cancellationToken),
            GitHubApiOperation.REPOSITORY_VIEW => this.RepositoryViewAsync(command: command, cancellationToken),
            GitHubApiOperation.REPOSITORY_EDIT => this.RepositoryEditAsync(command: command, cancellationToken),
            _ => this.InvitationAcceptAsync(command: command, cancellationToken: cancellationToken),
        };
    }

    private static GitHubApiAnswer Succeeded(string text)
    {
        return new(Status: SUCCESS, Output: Encoding.UTF8.GetBytes(text), Error: string.Empty);
    }

    private static GitHubApiAnswer Failed(string message)
    {
        return new(Status: FAILED, Output: ReadOnlyMemory<byte>.Empty, Error: message);
    }

    // "owner/name" split at its first "/"
    private static (string Owner, string Name) Split(string repository)
    {
        int slash = repository.IndexOf('/', StringComparison.Ordinal);

        return slash <= 0 || slash == repository.Length - 1
            ? throw new GitHubApiException($"'{repository}' is not an owner/name repository")
            : (repository[..slash], repository[(slash + 1)..]);
    }

    private static int Number(string text)
    {
        return
            int.TryParse(
                s: text,
                style: System.Globalization.NumberStyles.None,
                provider: System.Globalization.CultureInfo.InvariantCulture,
                result: out int number
            )
            && number > 0
            ? number
            : throw new GitHubApiException($"'{text}' is not a number GitHub takes");
    }

    // The cfwf MCP server's tool result, parsed
    private async ValueTask<JqValue> McpAsync(
        string tool,
        Dictionary<string, JsonElement> arguments,
        CancellationToken cancellationToken
    )
    {
        string text = await this._mcp.CallAsync(tool: tool, arguments: arguments, cancellationToken: cancellationToken);

        return JqParser.Parse(text);
    }
}
