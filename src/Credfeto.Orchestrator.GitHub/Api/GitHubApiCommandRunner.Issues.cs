using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// gh issue list --search and gh issue create, through GraphQL search and REST (the cfwf MCP server's issue_search
// matches bodies as well as titles, and its issue_create needs a priority, puts the issue on the board and checks the
// title's form, none of which gh did): the open issues the search finds, as [{"number":...,"title":...}], and a new
// issue's URL; a label the repository lacks fails the create before anything is written, as gh failed it
public sealed partial class GitHubApiCommandRunner
{
    private const string SEARCH_QUERY =
        "query($q:String!,$limit:Int!){search(type:ISSUE,first:$limit,query:$q){nodes{...on Issue{number,title}}}}";

    private static readonly string[] ListFields = ["number", "title"];

    private async ValueTask<GitHubApiAnswer> IssueListAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        string[] fields = command.Fields.Split(',', StringSplitOptions.TrimEntries);

        if (!fields.All(field => ListFields.Contains(value: field, comparer: StringComparer.Ordinal)))
        {
            return new(Status: USAGE, Output: ReadOnlyMemory<byte>.Empty, Error: "github-api: unknown --json field");
        }

        JqValue data = await this.QueryAsync(
            body: GraphQlBody.Of([
                new(Name: "query", Value: SEARCH_QUERY, Typed: false),
                new(Name: "q", Value: command.Text + " type:issue state:open", Typed: false),
                new(
                    Name: "limit",
                    Value: command.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Typed: true
                ),
            ]),
            cancellationToken: cancellationToken
        );
        IEnumerable<JqValue> issues = ItemExport
            .Nodes(JqOps.Field(value: data, name: "search"))
            .Where(static node => node.Kind == JqKind.DICTIONARY && node.Properties.Count > 0)
            .Select(node =>
                JqValue.FromObject([
                    .. fields
                        .Distinct(StringComparer.Ordinal)
                        .Order(StringComparer.Ordinal)
                        .Select(field => new JqProperty(Name: field, Value: JqOps.Field(value: node, name: field))),
                ])
            );

        return Succeeded(JqFormatter.ToJson(JqValue.FromArray([.. issues])) + "\n");
    }

    private async ValueTask<GitHubApiAnswer> IssueCreateAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        List<string> labels = [];

        foreach (string label in command.Labels)
        {
            string? existing = await this.RepositoryLabelAsync(
                repository: command.Repository,
                label: label,
                cancellationToken: cancellationToken
            );

            if (existing is null)
            {
                return Failed($"could not add label: '{label}' not found");
            }

            labels.Add(existing);
        }

        JqValue created = await this.RestJsonAsync(
            method: HttpMethod.Post,
            path: "repos/" + command.Repository + "/issues",
            body: IssueBody(title: command.Text, body: command.Body, labels: labels),
            cancellationToken: cancellationToken
        );

        return JqOps.Field(value: created, name: "html_url") is { Kind: JqKind.TEXT } url
            ? Succeeded(url.Text + "\n")
            : Failed("GitHub gave no URL for the new issue");
    }

    private static ReadOnlyMemory<byte> IssueBody(string title, string body, IReadOnlyList<string> labels)
    {
        JqValue request = JqValue.FromObject([
            new(Name: "title", Value: JqValue.FromString(title)),
            new(Name: "body", Value: JqValue.FromString(body)),
            new(Name: "labels", Value: JqValue.FromArray([.. labels.Select(JqValue.FromString)])),
        ]);

        return Encoding.UTF8.GetBytes(JqFormatter.ToJson(request));
    }
}
