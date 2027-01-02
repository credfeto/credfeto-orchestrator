using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Discovery;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Run;

// _wf_create_project and _wf_invite_trusted_collaborators (slice 128 of 128 of #252), through the cfwf MCP server
// (slice 139 of 140): the board made and linked to the repository by workflow_project_create (with the workflow
// states as its Status options), then each trusted user (never a trusted App, #2181) added to it as a writer
public sealed partial class TickWorkflowBoard
{
    // The new board's id, or null (warned) when it could not be made
    private string? CreateProject(TickRepository repository)
    {
        SessionOutput created = this._tools.GitHub(
            arguments: ["board", "create", "--repo", repository.RepoFull],
            input: null
        );
        string projectId = string.Empty;

        if (created.Status == 0)
        {
            projectId = TickBoardJson.CreatedProjectId(created.Text);
        }

        if (projectId.Length == 0)
        {
            string errors = ErrorSummary(created.Errors);
            string shown = Shown(errors);
            this._tools.Warn("Workflow project: creating the board failed" + shown);

            return null;
        }

        this.InviteTrustedCollaborators(repository);

        return projectId;
    }

    // Non-fatal throughout: each failure warns, and a failed invite never stops the next
    private void InviteTrustedCollaborators(TickRepository repository)
    {
        string? users = this.TrustedUserLogins(repository);

        if (users is null)
        {
            this._tools.Warn(
                "Workflow project: failed to fetch trusted collaborators for "
                    + repository.RepoFull
                    + " - skipping collaborator invites"
            );

            return;
        }

        foreach (string login in TickBoardJson.Logins(users))
        {
            SessionOutput invited = this._tools.GitHub(
                arguments: ["board", "invite", "--repo", repository.RepoFull, "--login", login],
                input: null
            );

            if (invited.Status != 0)
            {
                string errors = ErrorSummary(invited.Errors);
                string message =
                    "Workflow project: adding "
                    + login
                    + " to the board failed"
                    + Shown(errors)
                    + " - add collaborators manually at github.com";
                this._tools.Warn(message);
            }
        }
    }

    // get_trusted_users: the trusted logins (the tool's trusted-logins read) less the trusted Apps; null when the
    // logins cannot be read
    private string? TrustedUserLogins(TickRepository repository)
    {
        List<string> arguments =
        [
            "discovery",
            "trusted-logins",
            "--repo",
            repository.RepoFull,
            "--owner",
            repository.Owner,
            "--whitelist",
            this._settings.WhitelistedUsers,
            "--creator",
            this._settings.PrCreatorLogin,
        ];

        if (this._settings.TrustedApps.Length > 0)
        {
            arguments.AddRange(["--apps", this._settings.TrustedApps]);
        }

        arguments.AddRange([
            "--attempts",
            this._settings.GhCollaboratorsRetryAttempts,
            "--delay-secs",
            this._settings.GhCollaboratorsRetryDelaySecs,
        ]);
        SessionOutput logins = this._tools.Tool(arguments);

        if (logins.Status != 0 || logins.Trimmed.Length == 0)
        {
            return null;
        }

        string users = TrustedUsers.From(trustedLogins: logins.Trimmed, trustedAppsJson: this.TrustedAppsJson());

        return users.Length == 0 ? null : users;
    }

    // get_trusted_apps: the built-in Apps and TRUSTED_APPS less the PR create bot, sorted and unique
    private string TrustedAppsJson()
    {
        string creator = this._settings.PrCreatorLogin;
        IEnumerable<JqValue> apps = TrustedLogins
            .Apps(this._settings.TrustedApps)
            .Where(app => app.Length > 0 && !StringComparer.Ordinal.Equals(x: app, y: creator))
            .Distinct(StringComparer.Ordinal)
            .Order(JqStringComparer.Instance)
            .Select(JqValue.FromString);

        return JqFormatter.ToJson(JqValue.FromArray([.. apps]));
    }

    private static string Shown(string errors)
    {
        return errors.Length > 0 ? " - " + errors : string.Empty;
    }

    // The first three lines of gh's stderr joined by spaces, the trailing white space dropped
    private static string ErrorSummary(string errors)
    {
        return string.Join(separator: ' ', values: errors.Split('\n').Take(3)).TrimEnd();
    }
}
