using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Credfeto.Orchestrator.Predicates;

namespace Credfeto.Orchestrator.Run;

// pr_should_use_dependency_prompt and pr_json_is_owned_dependabot_pr (lib/github) on the pull request path's answers
// (slice 128 of 128 of #252): the verify-only dependency prompt only for a dependency branch with no unaddressed
// trusted comment, not a Dependabot pull request someone else has pushed to, no changes requested (routing answer 0),
// no failed required check or failed check of unknown requiredness, not DIRTY or BEHIND (routing answer 2) and no
// placeholder file (routing answer 3, else the predicate). A routing answer that is not true or false gives the full
// flow
public static class TickDependencyPrompt
{
    private const int CHANGES_REQUESTED = 0;

    private const int DIRTY_OR_BEHIND = 2;

    private const int PLACEHOLDER = 3;

    private const int ROUTING_ANSWERS = 4;

    private const string DEPENDABOT = "dependabot[bot]";

    private const string DEPENDABOT_EMAIL_SUFFIX = "+dependabot[bot]@users.noreply.github.com";

    public static bool Applies(
        string dependencyBranch,
        IReadOnlyList<string> routing,
        string pullRequestJson,
        bool unaddressedComment
    )
    {
        if (!Is(dependencyBranch, "true") || unaddressedComment || IsOwnedDependabot(pullRequestJson))
        {
            return false;
        }

        if (routing.Count != ROUTING_ANSWERS || !Is(routing[CHANGES_REQUESTED], "false"))
        {
            return false;
        }

        if (
            PullRequestPredicates.HasFailedRequiredCheck(pullRequestJson).Holds
            || PullRequestPredicates.HasFailedCheckOfUnknownRequiredness(pullRequestJson).Holds
        )
        {
            return false;
        }

        if (!Is(routing[DIRTY_OR_BEHIND], "false"))
        {
            return false;
        }

        return routing[PLACEHOLDER] switch
        {
            "true" => false,
            "false" => true,
            _ => !PullRequestPredicates.HasPlaceholderFile(pullRequestJson).Holds,
        };
    }

    // A dependabot/ head branch carrying a commit Dependabot did not author: a commit is Dependabot's when an author's
    // login is dependabot[bot], or, only when none of its authors has a login, when an author's email is Dependabot's
    // noreply address. JSON without commits, or that cannot be read, is not one
    public static bool IsOwnedDependabot(string pullRequestJson)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(pullRequestJson);
            JsonElement root = document.RootElement;

            if (
                root.ValueKind != JsonValueKind.Object
                || !HeadBranch(root).StartsWith(value: "dependabot/", comparisonType: StringComparison.Ordinal)
            )
            {
                return false;
            }

            if (
                !root.TryGetProperty(propertyName: "commits", value: out JsonElement commits)
                || commits.ValueKind != JsonValueKind.Array
            )
            {
                return false;
            }

            return commits.EnumerateArray().Any(static commit => !IsDependabotCommit(commit));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string HeadBranch(JsonElement root)
    {
        return
            root.TryGetProperty(propertyName: "headRefName", value: out JsonElement head)
            && head.ValueKind == JsonValueKind.String
            ? head.GetString()!
            : string.Empty;
    }

    private static bool IsDependabotCommit(JsonElement commit)
    {
        List<string> logins = [];
        List<string> emails = [];

        if (
            commit.ValueKind == JsonValueKind.Object
            && commit.TryGetProperty(propertyName: "authors", value: out JsonElement authors)
            && authors.ValueKind == JsonValueKind.Array
        )
        {
            foreach (JsonElement author in authors.EnumerateArray())
            {
                logins.Add(Text(element: author, name: "login"));
                emails.Add(Text(element: author, name: "email"));
            }
        }

        if (logins.Exists(static login => login.Length > 0))
        {
            return logins.Contains(value: DEPENDABOT, comparer: StringComparer.Ordinal);
        }

        return emails.Exists(static email =>
            email.ToLowerInvariant().EndsWith(value: DEPENDABOT_EMAIL_SUFFIX, comparisonType: StringComparison.Ordinal)
        );
    }

    private static string Text(JsonElement element, string name)
    {
        return
            element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName: name, value: out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : string.Empty;
    }

    private static bool Is(string value, string expected)
    {
        return StringComparer.Ordinal.Equals(x: value, y: expected);
    }
}
