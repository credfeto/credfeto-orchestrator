using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

// test/fixtures/git-writes-parity.json, embedded: the golden cases test/oneshot-git-writes-parity.bats checks the shell
// writes against, the state script that shows what a write left behind, and the owner and repository the origin
// remote is reset for
internal static class GitWritesParityFixture
{
    public static async Task<TheoryData<int, string>> CaseNamesAsync()
    {
        using JsonDocument document = await GitParityFixture.LoadAsync(
            resource: GitParityFixture.WRITES,
            cancellationToken: CancellationToken.None
        );
        TheoryData<int, string> cases = [];
        int index = 0;

        foreach (JsonElement item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            cases.Add(p1: index, p2: GitParityFixture.Text(item: item, name: "name"));
            index++;
        }

        return cases;
    }

    public static async Task<GitWritesParityCase> CaseAsync(int index, CancellationToken cancellationToken)
    {
        using JsonDocument document = await GitParityFixture.LoadAsync(
            resource: GitParityFixture.WRITES,
            cancellationToken: cancellationToken
        );
        JsonElement item = document.RootElement.GetProperty("cases")[index];

        return new(
            Function: GitParityFixture.Text(item: item, name: "function"),
            Scenario: GitParityFixture.Text(item: item, name: "scenario"),
            Repository: GitParityFixture.Text(item: item, name: "repo"),
            Arguments: [.. item.GetProperty("args").EnumerateArray().Select(argument => argument.GetString() ?? "")],
            Tool: GitParityFixture.Text(item: item, name: "tool"),
            Outcome: new(
                Status: item.GetProperty("status").GetInt32(),
                Stdout: GitParityFixture.Text(item: item, name: "stdout"),
                Stderr: GitParityFixture.Text(item: item, name: "stderr"),
                State: GitParityFixture.Text(item: item, name: "state")
            )
        );
    }

    public static async Task<string> StateScriptAsync(CancellationToken cancellationToken)
    {
        using JsonDocument document = await GitParityFixture.LoadAsync(
            resource: GitParityFixture.WRITES,
            cancellationToken: cancellationToken
        );

        return GitParityFixture.Text(item: document.RootElement, name: "state");
    }

    // What git --version printed where the fixture was recorded: git's messages are only compared on that version
    public static async Task<string> GitVersionAsync(CancellationToken cancellationToken)
    {
        using JsonDocument document = await GitParityFixture.LoadAsync(
            resource: GitParityFixture.WRITES,
            cancellationToken: cancellationToken
        );

        return GitParityFixture.Text(item: document.RootElement, name: "git_version");
    }

    // The URL reset_origin_remote writes: git@github.com:OWNER/REPO.git
    public static async Task<string> OriginUrlAsync(CancellationToken cancellationToken)
    {
        using JsonDocument document = await GitParityFixture.LoadAsync(
            resource: GitParityFixture.WRITES,
            cancellationToken: cancellationToken
        );
        JsonElement root = document.RootElement;

        return "git@github.com:"
            + GitParityFixture.Text(item: root, name: "owner")
            + "/"
            + GitParityFixture.Text(item: root, name: "repo")
            + ".git";
    }
}
