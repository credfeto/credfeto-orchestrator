using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Credfeto.Orchestrator.Run;

// The JSON TickWorkflowBoard reads itself (slice 128 of 128 of #252), where bash's jq read what no tool read answered:
// the open Workflow projects, a new board's id, the trusted users' logins (slice 139 of 140) and the state
// project-cache hit
internal static class TickBoardJson
{
    private const string WORKFLOW_TITLE = "Workflow";

    // The ids of the open projects titled Workflow in the tool's board projects answer (one JSON array of the linked
    // projects, each with its id, title and closed flag); null when the answer is not that shape
    public static IReadOnlyList<string>? WorkflowProjects(string answer)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(answer);

            return document.RootElement.ValueKind == JsonValueKind.Array
                ? [.. document.RootElement.EnumerateArray().Where(IsOpenWorkflow).Select(static p => Id(p))]
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsOpenWorkflow(JsonElement project)
    {
        string title = StringProperty(element: project, name: "title");
        string id = Id(project);

        return StringComparer.Ordinal.Equals(x: title, y: WORKFLOW_TITLE)
            && id.Length > 0
            && project.TryGetProperty(propertyName: "closed", value: out JsonElement closed)
            && closed.ValueKind == JsonValueKind.False;
    }

    private static string Id(JsonElement project)
    {
        return StringProperty(element: project, name: "id");
    }

    // The id of the board the tool's board create answer names, empty when it names none
    public static string CreatedProjectId(string answer)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(answer);

            return document.RootElement.ValueKind == JsonValueKind.Object ? Id(document.RootElement) : string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    // The logins of the trusted users' JSON array, its strings only
    public static IReadOnlyList<string> Logins(string users)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(users);

            return document.RootElement.ValueKind == JsonValueKind.Array
                ?
                [
                    .. document
                        .RootElement.EnumerateArray()
                        .Where(static login => login.ValueKind == JsonValueKind.String)
                        .Select(static login => login.GetString() ?? string.Empty)
                        .Where(static login => login.Length > 0),
                ]
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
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
