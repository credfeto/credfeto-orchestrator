using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Credfeto.Orchestrator.Run.Tests;

// The repository, settings and GitHub responses the board tests give (slice 128 of 128 of #252): the board P1 whose
// Status field F1 carries the ten states as options o0 to o9
internal static class TickBoards
{
    public const string RepoFull = "octo/widgets";

    public const string SessionDirectory = "/state/octo/widgets";

    public const string StateDirectory = "/orchestrator-state";

    public static readonly IReadOnlyList<string> States =
    [
        "Not Started",
        "Planning",
        "Approved",
        "Development",
        "AI Simplify",
        "AI Review",
        "AI Security Review",
        "AI Coverage",
        "Human Review",
        "Complete",
    ];

    public static TickRepository Repository(string repo = "widgets")
    {
        return new(
            Owner: "octo",
            Repo: repo,
            RepoFull: "octo/" + repo,
            RepoWorkDir: "/work/octo/" + repo,
            RulesDir: "/rules",
            SessionBaseDir: "/state/octo/" + repo,
            ClaudeStateDir: "/claude",
            OrchestratorCacheDir: "/cache"
        );
    }

    public static TickSettings Settings(string webhook = "")
    {
        return new()
        {
            ProjectCacheTtl = "3600",
            ProjectCacheVersion = "2",
            WfSetupIssueTitle = "Set up the Workflow project",
            OrchestratorStateDir = StateDirectory,
            OrchestratorCmd = "tool",
            DiscordWebhook = webhook,
        };
    }

    public static string OptionId(int index)
    {
        return "o" + index.ToString(CultureInfo.InvariantCulture);
    }

    public static string StatusField()
    {
        IEnumerable<string> options = States.Select(
            static (name, index) =>
                "{\"id\":\"" + OptionId(index) + "\",\"name\":\"" + name + "\",\"color\":\"GRAY\",\"description\":\"\"}"
        );

        return "{\"id\":\"F1\",\"name\":\"Status\",\"options\":[" + string.Join(separator: ',', values: options) + "]}";
    }

    // A page of the repository's projects holding the given ones
    public static string ProjectsPage(params string[] projects)
    {
        return "{\"data\":{\"repository\":{\"projectsV2\":{\"nodes\":["
            + string.Join(separator: ',', values: projects)
            + "],\"pageInfo\":{\"endCursor\":null,\"hasNextPage\":false}}}}}";
    }

    // The Workflow project with the given fields
    public static string Project(params string[] fields)
    {
        return "{\"id\":\"P1\",\"title\":\"Workflow\",\"fields\":{\"nodes\":["
            + string.Join(separator: ',', values: fields)
            + "]},\"workflows\":{\"nodes\":[]}}";
    }

    public static string LegacyField()
    {
        return "{\"id\":\"L1\",\"name\":\"Workflow Status\",\"options\":[{\"id\":\"w1\",\"name\":\"Planning\","
            + "\"color\":\"GRAY\",\"description\":\"\"}]}";
    }

    // A page of the board's items listing: each item's number and Status option id
    public static string ListingPage(params (int Number, string OptionId)[] items)
    {
        IEnumerable<string> nodes = items.Select(static item =>
            "{\"content\":{\"number\":"
            + item.Number.ToString(CultureInfo.InvariantCulture)
            + ",\"repository\":{\"nameWithOwner\":\""
            + RepoFull
            + "\"}},\"fieldValues\":{\"nodes\":[{\"optionId\":\""
            + item.OptionId
            + "\",\"field\":{\"name\":\"Status\"}}]}}"
        );

        return "{\"data\":{\"node\":{\"items\":{\"pageInfo\":{\"endCursor\":null,\"hasNextPage\":false},\"nodes\":["
            + string.Join(separator: ',', values: nodes)
            + "]}}}}";
    }

    // An item's own cards: on the board P1 with the option id, or on no board when it is null
    public static string Card(string? optionId)
    {
        string nodes = optionId is null
            ? string.Empty
            : "{\"project\":{\"id\":\"P1\"},\"fieldValueByName\":{\"optionId\":\"" + optionId + "\"}}";

        return "{\"data\":{\"repository\":{\"issueOrPullRequest\":{\"projectItems\":{\"nodes\":[" + nodes + "]}}}}}";
    }

    public static SessionOutput Answer(string output)
    {
        return SessionOutput.Of(status: 0, output: output);
    }

    public static SessionOutput Failure(string errors)
    {
        return SessionOutput.Of(status: 1, output: string.Empty) with { Errors = errors };
    }
}
