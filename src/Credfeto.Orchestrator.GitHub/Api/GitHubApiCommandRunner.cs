using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// Runs a github-api call (GitHubApiCommandParser) as the tool's own GitHub call, always through the cfwf MCP server
// (slice 139 of 140 of #252: the tool sends no REST or GraphQL request of its own). It prints what gh printed for the
// call shape and exits 0 when gh did, 1 when the call failed (its message on stderr) and 2 for arguments it does not
// take
public sealed partial class GitHubApiCommandRunner
{
    public const int SUCCESS = 0;

    public const int FAILED = 1;

    public const int USAGE = 2;

    private readonly IMcpToolCaller _mcp;

    public GitHubApiCommandRunner(IMcpToolCaller mcp)
    {
        this._mcp = mcp;
    }

    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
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

        GitHubApiAnswer answer = await this.AnswerAsync(command: command, cancellationToken: cancellationToken);

        await output.WriteAsync(buffer: answer.Output, cancellationToken: cancellationToken);
        await output.FlushAsync(cancellationToken);

        if (answer.Error.Length > 0)
        {
            await error.WriteLineAsync(buffer: answer.Error.AsMemory(), cancellationToken: cancellationToken);
            await error.FlushAsync(cancellationToken);
        }

        return answer.Status;
    }

    private async ValueTask<GitHubApiAnswer> AnswerAsync(GitHubApiCommand command, CancellationToken cancellationToken)
    {
        try
        {
            return await this.CallAsync(command: command, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is GitHubApiException or GitHubReadException or JqException)
        {
            return Failed(exception.Message);
        }
    }

    private ValueTask<GitHubApiAnswer> CallAsync(GitHubApiCommand command, CancellationToken cancellationToken)
    {
        return command.Operation switch
        {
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
            GitHubApiOperation.INVITATION_ACCEPT => this.InvitationAcceptAsync(command, cancellationToken),
            _ => this.BoardAsync(command: command, cancellationToken: cancellationToken),
        };
    }

    // The value as gh --json printed it (compact JSON on a line), or what the --jq program printed of it
    private static GitHubApiAnswer Answered(JqValue value, string jq)
    {
        if (jq.Length == 0)
        {
            return Printed(value);
        }

        byte[]? printed = GhJq.Run(program: jq, input: value);

        return printed is null
            ? Failed("the --jq program failed on GitHub's answer")
            : new(Status: SUCCESS, Output: printed, Error: string.Empty);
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
