using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// gh api: the response body as GitHub sent it (or what the --jq program printed of it); a failure status or, for
// GraphQL, a response carrying errors exits 1 with the body printed as it is and the message on stderr
public sealed partial class GitHubApiCommandRunner
{
    private const int MAX_INPUT_BYTES = 16 * 1024 * 1024;

    private async ValueTask<GitHubApiAnswer> GraphQlAsync(
        GitHubApiCommand command,
        Stream input,
        CancellationToken cancellationToken
    )
    {
        ReadOnlyMemory<byte> body = command.BodyFromInput
            ? await ReadInputAsync(input: input, cancellationToken: cancellationToken)
            : GraphQlBody.Of(command.Variables);
        GitHubApiResponse response = await this._api.GraphQlAsync(body: body, cancellationToken: cancellationToken);

        return Printed(response: response, graphQl: true, jq: command.Jq);
    }

    private async ValueTask<GitHubApiAnswer> RestAsync(GitHubApiCommand command, CancellationToken cancellationToken)
    {
        HttpMethod method = StringComparer.Ordinal.Equals(x: command.Method, y: "PATCH")
            ? HttpMethod.Patch
            : HttpMethod.Get;
        GitHubApiResponse response = await this._api.RestAsync(
            method: method,
            path: command.Text,
            body: null,
            cancellationToken: cancellationToken
        );

        return Printed(response: response, graphQl: false, jq: command.Jq);
    }

    private static GitHubApiAnswer Printed(GitHubApiResponse response, bool graphQl, string jq)
    {
        string? failure = Failure(response: response, graphQl: graphQl);

        if (failure is not null)
        {
            return new(Status: FAILED, Output: response.Body, Error: failure);
        }

        return jq.Length == 0
            ? new(Status: SUCCESS, Output: response.Body, Error: string.Empty)
            : Answered(value: Parse(response.Body), jq: jq);
    }

    // The value as gh --json printed it (compact JSON on a line), or what the --jq program printed of it
    private static GitHubApiAnswer Answered(JqValue value, string jq)
    {
        if (jq.Length == 0)
        {
            return Succeeded(JqFormatter.ToJson(value) + "\n");
        }

        byte[]? printed = GhJq.Run(program: jq, input: value);

        return printed is null
            ? Failed("the --jq program failed on GitHub's answer")
            : new(Status: SUCCESS, Output: printed, Error: string.Empty);
    }

    // The data of a GraphQL query or mutation that answered without errors
    private async ValueTask<JqValue> QueryAsync(ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        GitHubApiResponse response = await this._api.GraphQlAsync(body: body, cancellationToken: cancellationToken);

        return Failure(response: response, graphQl: true) is { } failure
            ? throw new GitHubApiException(failure)
            : JqOps.Field(value: Parse(response.Body), name: "data");
    }

    // The JSON of a REST call that answered with a success status
    private async ValueTask<JqValue> RestJsonAsync(
        HttpMethod method,
        string path,
        ReadOnlyMemory<byte>? body,
        CancellationToken cancellationToken
    )
    {
        GitHubApiResponse response = await this._api.RestAsync(
            method: method,
            path: path,
            body: body,
            cancellationToken: cancellationToken
        );

        return Failure(response: response, graphQl: false) is { } failure
            ? throw new GitHubApiException(failure)
            : Parse(response.Body);
    }

    // gh's message for a failed call, null when it succeeded
    private static string? Failure(GitHubApiResponse response, bool graphQl)
    {
        if (!response.IsSuccess)
        {
            string message =
                TryParse(response.Body) is { } json
                && JqOps.Field(value: json, name: "message") is { Kind: JqKind.TEXT } text
                    ? text.Text
                    : "GitHub refused the request";

            return message + " (HTTP " + response.Status.ToString(CultureInfo.InvariantCulture) + ")";
        }

        if (!graphQl || TryParse(response.Body) is not { } answer)
        {
            return null;
        }

        IReadOnlyList<JqValue> errors = JqOps.Field(value: answer, name: "errors") is { Kind: JqKind.ARRAY } list
            ? list.Items
            : [];

        return errors.Count == 0 ? null : "GraphQL: " + string.Join(separator: ", ", values: errors.Select(ErrorText));
    }

    private static string ErrorText(JqValue error)
    {
        string message = JqOps.Field(value: error, name: "message") is { Kind: JqKind.TEXT } text
            ? text.Text
            : "unknown error";
        string path = JqOps.Field(value: error, name: "path") is { Kind: JqKind.ARRAY } items
            ? string.Join(separator: '.', values: items.Items.Select(JqFormatter.Raw))
            : string.Empty;

        return path.Length == 0 ? message : message + " (" + path + ")";
    }

    private static JqValue Parse(ReadOnlyMemory<byte> body)
    {
        return JqParser.Parse(Encoding.UTF8.GetString(body.Span));
    }

    private static JqValue? TryParse(ReadOnlyMemory<byte> body)
    {
        try
        {
            return Parse(body);
        }
        catch (JqException)
        {
            return null;
        }
    }

    private static async ValueTask<ReadOnlyMemory<byte>> ReadInputAsync(
        Stream input,
        CancellationToken cancellationToken
    )
    {
        using MemoryStream buffer = new();
        byte[] chunk = new byte[64 * 1024];

        for (
            int read = await input.ReadAsync(buffer: chunk, cancellationToken: cancellationToken);
            read > 0;
            read = await input.ReadAsync(buffer: chunk, cancellationToken: cancellationToken)
        )
        {
            await buffer.WriteAsync(
                buffer: chunk.AsMemory(start: 0, length: read),
                cancellationToken: cancellationToken
            );

            if (buffer.Length > MAX_INPUT_BYTES)
            {
                throw new GitHubApiException("the GraphQL request on stdin is too large");
            }
        }

        return buffer.ToArray();
    }
}
