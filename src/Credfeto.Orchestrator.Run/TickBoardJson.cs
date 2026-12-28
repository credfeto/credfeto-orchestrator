using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Credfeto.Orchestrator.Run;

// The JSON TickWorkflowBoard reads itself (slice 128 of 128 of #252), where bash's jq read what no tool read answered:
// a page of the repository's projects, the project's id, the Status options, and the state project-cache hit
internal static class TickBoardJson
{
    private const string WORKFLOW_TITLE = "Workflow";

    // A page of the discovery query's .data.repository.projectsV2: its first project titled Workflow (as JSON) and the
    // paging; null when the response is not that shape
    public static TickBoardProjectsPage? ProjectsPage(string response)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(response);

            return Page(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static TickBoardProjectsPage? Page(JsonElement root)
    {
        if (
            !TryObject(element: root, name: "data", value: out JsonElement data)
            || !TryObject(element: data, name: "repository", value: out JsonElement repository)
            || !TryObject(element: repository, name: "projectsV2", value: out JsonElement projects)
            || !projects.TryGetProperty(propertyName: "nodes", value: out JsonElement nodes)
            || nodes.ValueKind != JsonValueKind.Array
        )
        {
            return null;
        }

        string? project = nodes
            .EnumerateArray()
            .Where(static node =>
                StringComparer.Ordinal.Equals(x: StringProperty(element: node, name: "title"), y: WORKFLOW_TITLE)
            )
            .Select(static node => node.GetRawText())
            .FirstOrDefault();

        bool more = false;
        string cursor = string.Empty;

        if (TryObject(element: projects, name: "pageInfo", value: out JsonElement pageInfo))
        {
            more =
                pageInfo.TryGetProperty(propertyName: "hasNextPage", value: out JsonElement next)
                && next.ValueKind == JsonValueKind.True;
            cursor = StringProperty(element: pageInfo, name: "endCursor");
        }

        return new(Project: project, HasNextPage: more, EndCursor: cursor);
    }

    // The project's id, empty when it has none
    public static string ProjectId(string project)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(project);

            return StringProperty(element: document.RootElement, name: "id");
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    // The Status field's options as name and id, those with both; a repeated name's last id wins
    public static IReadOnlyList<KeyValuePair<string, string>> Options(string statusNode)
    {
        Dictionary<string, string> options = [with(StringComparer.Ordinal)];
        List<string> order = [];

        try
        {
            using JsonDocument document = JsonDocument.Parse(statusNode);

            if (
                document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(propertyName: "options", value: out JsonElement list)
                && list.ValueKind == JsonValueKind.Array
            )
            {
                foreach (JsonElement option in list.EnumerateArray())
                {
                    Add(option: option, options: options, order: order);
                }
            }
        }
        catch (JsonException)
        {
            return [];
        }

        List<KeyValuePair<string, string>> result = [];

        foreach (string name in order)
        {
            result.Add(new(key: name, value: options[name]));
        }

        return result;
    }

    private static void Add(JsonElement option, Dictionary<string, string> options, List<string> order)
    {
        string id = StringProperty(element: option, name: "id");
        string name = StringProperty(element: option, name: "name");

        if (id.Length == 0 || name.Length == 0)
        {
            return;
        }

        if (!options.ContainsKey(name))
        {
            order.Add(name);
        }

        options[name] = id;
    }

    // state project-cache's hit: an empty line, the project id and the Status field id (each with \\ and \n
    // escapes), then a name line and an id line for each option; null for anything else
    public static TickBoardCacheEntry? CacheHit(string answer)
    {
        if (answer.Length == 0 || answer[^1] != '\n')
        {
            return null;
        }

        string[] lines = answer[..^1].Split('\n');

        if (lines.Length < 3 || lines[0].Length != 0 || lines.Length % 2 == 0)
        {
            return null;
        }

        string projectId = Unescape(lines[1]);
        string fieldId = Unescape(lines[2]);

        if (projectId.Length == 0 || fieldId.Length == 0)
        {
            return null;
        }

        Dictionary<string, string> options = [with(StringComparer.Ordinal)];
        List<string> order = [];

        for (int index = 3; index < lines.Length; index += 2)
        {
            if (lines[index].Length == 0)
            {
                return null;
            }

            if (!options.ContainsKey(lines[index]))
            {
                order.Add(lines[index]);
            }

            options[lines[index]] = lines[index + 1];
        }

        List<KeyValuePair<string, string>> ordered = [];

        foreach (string name in order)
        {
            ordered.Add(new(key: name, value: options[name]));
        }

        return new(ProjectId: projectId, StatusFieldId: fieldId, Options: ordered);
    }

    // A line the tool wrote with its escapes undone: a doubled backslash is one, a backslash and n a newline
    private static string Unescape(string line)
    {
        StringBuilder text = new();
        int index = 0;

        while (index < line.Length)
        {
            char c = line[index];
            bool escape = c == '\\' && index + 1 < line.Length && line[index + 1] is '\\' or 'n';

            if (escape)
            {
                text.Append(line[index + 1] == 'n' ? '\n' : '\\');
                index += 2;
            }
            else
            {
                text.Append(c);
                ++index;
            }
        }

        return text.ToString();
    }

    private static bool TryObject(JsonElement element, string name, out JsonElement value)
    {
        value = default;

        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName: name, value: out value)
            && value.ValueKind == JsonValueKind.Object;
    }

    private static string StringProperty(JsonElement element, string name)
    {
        return
            element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName: name, value: out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }
}
