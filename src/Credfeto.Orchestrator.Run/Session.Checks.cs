using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Credfeto.Orchestrator.Run;

// The post-session re-read's judgements (slice 127 of 128 of #252): annotate_pr_json_required_checks,
// annotate_pr_json_head_check_runs, pr_json_has_pending_ci_checks and pr_json_assigned_to_another (with
// pr_json_is_owner_adopted_dependency_pr), each over the fields the re-read's read_pr_fields gave
public sealed partial class Session
{
    // Field indexes in the tool's pr-fields answer
    private const int HEAD_SHA = 5;

    private const int DEPENDENCY_BRANCH = 8;

    private const int ASSIGNED_TO_ANOTHER = 20;

    private static readonly JsonSerializerOptions Compact = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private bool HasPendingChecks(SessionState state, string prJson, bool quiet)
    {
        return this.Predicate(
                state: state,
                name: "pr-has-pending-ci-checks",
                json: prJson,
                files: [],
                arguments: [],
                quiet: quiet
            ).Status == 0;
    }

    // The JSON with the required check names and whether the base branch requires any, or as it was when the tool
    // could not annotate it
    private string AnnotateRequiredChecks(SessionState state, string prJson)
    {
        SessionRequest request = state.Request;
        SessionOutput output = this.Predicate(
            state: state,
            name: "pr-annotate-required-checks",
            json: prJson,
            files: [("--required-file", request.Text("PR_REQUIRED_CHECKS"))],
            arguments: ["--base-requires-checks", request.Text("PR_BASE_REQUIRES_CHECKS")],
            quiet: true
        );

        return output.Status == 0 ? output.Text : prJson;
    }

    // headCheckRunsRunning set when a check run on the head commit is still running and the JSON is not already
    // CI-pending
    private string AnnotateHeadCheckRuns(SessionState state, string prJson, string[] fields)
    {
        SessionRequest request = state.Request;
        string head = fields[HEAD_SHA];

        if (
            this.HasPendingChecks(state: state, prJson: prJson, quiet: true)
            || head.Length == 0
            || request.ItemRepo.Length == 0
        )
        {
            return prJson;
        }

        int status = this._tools.ToolRun(
            request: request,
            arguments: ["checks", "has-running-check-runs", "--repo", request.ItemRepo, "--sha", head],
            toErrors: false
        );

        switch (status)
        {
            case 0:
                return WithHeadCheckRunsRunning(prJson);
            case 1:
                return prJson;
            default:
                this._tools.Warn(
                    "Failed to look up the check runs on the head commit of PR #"
                        + request.ItemId
                        + " in "
                        + request.ItemRepo
                        + ": judging CI from the PR's check rollup alone this time"
                );

                return prJson;
        }
    }

    private static string WithHeadCheckRunsRunning(string prJson)
    {
        try
        {
            if (JsonNode.Parse(prJson) is JsonObject node)
            {
                node["headCheckRunsRunning"] = true;

                return node.ToJsonString(Compact);
            }
        }
        catch (JsonException)
        {
            return prJson;
        }

        return prJson;
    }

    // pr_json_assigned_to_another: assigned to someone other than the orchestrator (the tool's answer in the fields),
    // unless it is a dependency pull request a trusted person adopted; false when the login is unknown
    private static bool AssignedToAnother(SessionRequest request, string prJson, string[] fields)
    {
        string me = request.Text("GH_ME");

        return me.Length > 0
            && fields.Length > ASSIGNED_TO_ANOTHER
            && !IsOwnerAdoptedDependency(request: request, prJson: prJson, fields: fields, me: me)
            && StringComparer.Ordinal.Equals(x: fields[ASSIGNED_TO_ANOTHER], y: "true");
    }

    // pr_json_is_owner_adopted_dependency_pr: a dependency pull request whose assignees, the orchestrator and the
    // creator aside, are all trusted people (no bot)
    private static bool IsOwnerAdoptedDependency(SessionRequest request, string prJson, string[] fields, string me)
    {
        string users = request.Text("TRUSTED_USERS");

        if (users.Length == 0 || !StringComparer.Ordinal.Equals(x: fields[DEPENDENCY_BRANCH], y: "true"))
        {
            return false;
        }

        string creator = request.Text("PR_CREATOR_LOGIN");
        creator = creator.Length > 0 ? creator : "prpixie";

        try
        {
            return AdoptedBy(prJson: prJson, users: users, me: AsciiLower(me), creator: AsciiLower(creator));
        }
        catch (JsonException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static bool AdoptedBy(string prJson, string users, string me, string creator)
    {
        string[] excluded = [me, creator, "copilot-pull-request-reviewer", string.Empty];
        HashSet<string> adopters = [with(StringComparer.Ordinal)];

        if (JsonNode.Parse(users) is not JsonArray trusted)
        {
            return false;
        }

        foreach (JsonNode? user in trusted)
        {
            if (user is JsonValue value && value.TryGetValue(out string? login))
            {
                string lower = AsciiLower(login);

                if (
                    !lower.EndsWith(value: "[bot]", comparisonType: StringComparison.Ordinal)
                    && !excluded.Contains(lower, StringComparer.Ordinal)
                )
                {
                    adopters.Add(lower);
                }
            }
        }

        string[] ignored = [.. new[] { me, creator }.Where(login => login.Length > 0)];
        List<string> logins = [.. Assignees(prJson).Where(login => !ignored.Contains(login, StringComparer.Ordinal))];

        return logins.Count > 0 && logins.TrueForAll(adopters.Contains);
    }

    // The assignees' logins, lower-cased ("" for one without a login)
    private static IEnumerable<string> Assignees(string prJson)
    {
        JsonNode? node = JsonNode.Parse(prJson);

        if (node is not JsonObject pullRequest || pullRequest["assignees"] is not JsonArray assignees)
        {
            yield break;
        }

        foreach (JsonNode? assignee in assignees)
        {
            string login =
                assignee is JsonObject entry && entry["login"] is JsonValue value && value.TryGetValue(out string? text)
                    ? text
                    : string.Empty;

            yield return AsciiLower(login);
        }
    }
}
