using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Credfeto.Orchestrator.Run.Tests;

// The repository, settings and GitHub responses the board tests give (slice 128 of 128 of #252): the board P1 whose
// Status field F1 carries the ten states as options o0 to o9 in the cache; a board found live names each state by
// itself (slice 139 of 140)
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

    // The tool's board projects answer: each project as its id, title and whether it is closed
    public static string Projects(params (string Id, string Title, bool Closed)[] projects)
    {
        IEnumerable<string> entries = projects.Select(static project =>
            "{\"closed\":"
            + (project.Closed ? "true" : "false")
            + ",\"id\":\""
            + project.Id
            + "\",\"number\":1,\"title\":\""
            + project.Title
            + "\"}"
        );

        return "[" + string.Join(separator: ',', values: entries) + "]\n";
    }

    // The open Workflow project P1
    public static string Workflow()
    {
        return Projects(("P1", "Workflow", false));
    }

    // The tool's board-items answer: each item's kind, number and the name of its Status option id
    public static string Items(params (bool PullRequest, int Number, string OptionId)[] items)
    {
        return string.Concat(
            items.Select(static item =>
                (item.PullRequest ? "PullRequest" : "Issue")
                + "\t"
                + RepoFull
                + "/"
                + item.Number.ToString(CultureInfo.InvariantCulture)
                + "\t"
                + StateOf(item.OptionId)
                + "\n"
            )
        );
    }

    // The tool's board-item-status answer: on the board with the option id's name, or on no board when it is null
    public static string Card(string? optionId)
    {
        return optionId is null ? "absent\n" : "present\t" + StateOf(optionId) + "\n";
    }

    private static string StateOf(string optionId)
    {
        return States[int.Parse(optionId[1..], CultureInfo.InvariantCulture)];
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
