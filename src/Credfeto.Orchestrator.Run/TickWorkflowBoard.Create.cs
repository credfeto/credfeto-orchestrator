using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Credfeto.Orchestrator.Discovery;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Run;

// _wf_create_project and _wf_invite_trusted_collaborators (slice 128 of 128 of #252): the owner's and repository's
// node ids, createProjectV2 linked to the repository, then the trusted users (never the trusted Apps, #2181) invited
// as writers with one batched user lookup and one mutation
public sealed partial class TickWorkflowBoard
{
    private const string ORGANIZATION_QUERY = "query=query($l:String!){organization(login:$l){id}}";

    private const string USER_QUERY = "query=query($l:String!){user(login:$l){id}}";

    private const string REPOSITORY_QUERY = "query=query($o:String!,$r:String!){repository(owner:$o,name:$r){id}}";

    private const string CREATE_MUTATION =
        "query=mutation($ownerId:ID!,$title:String!,$repoId:ID!){createProjectV2(input:{ownerId:$ownerId,"
        + "title:$title,repositoryId:$repoId}){projectV2{id}}}";

    // The project's JSON in the discovery query's shape, with no fields, or null (warned) when it could not be created
    private string? CreateProject(TickRepository repository)
    {
        SessionOutput organization = this._tools.GitHub(
            arguments:
            [
                "api",
                "graphql",
                "-f",
                ORGANIZATION_QUERY,
                "-f",
                "l=" + repository.Owner,
                "--jq",
                ".data.organization.id",
            ],
            input: null
        );
        string ownerId = NodeId(organization);
        SessionOutput? user = null;

        if (ownerId.Length == 0)
        {
            user = this._tools.GitHub(
                arguments: ["api", "graphql", "-f", USER_QUERY, "-f", "l=" + repository.Owner, "--jq", ".data.user.id"],
                input: null
            );
            ownerId = NodeId(user);
        }

        if (ownerId.Length == 0)
        {
            string org = ErrorSummary(organization.Errors);
            string person = ErrorSummary(user?.Errors ?? string.Empty);
            this._tools.Warn(
                "Workflow project: cannot resolve owner node ID for "
                    + repository.Owner
                    + (org.Length > 0 ? " - org: " + org : string.Empty)
                    + (person.Length > 0 ? " - user: " + person : string.Empty)
            );

            return null;
        }

        return this.CreateLinkedProject(repository: repository, ownerId: ownerId);
    }

    private string? CreateLinkedProject(TickRepository repository, string ownerId)
    {
        string? repositoryId = this.RepositoryNodeId(repository);

        if (repositoryId is null)
        {
            return null;
        }

        SessionOutput created = this.CreateProjectV2(ownerId: ownerId, repositoryId: repositoryId);
        string projectId = created.Trimmed;

        if (created.Status != 0 || projectId.Length == 0)
        {
            this._tools.Warn("Workflow project: createProjectV2 failed" + Shown(ErrorSummary(created.Errors)));

            return null;
        }

        this.InviteTrustedCollaborators(repository: repository, projectId: projectId);

        // No field is created: the new project's built-in Status field is converted by the discovery, and with no
        // fields here it is never taken for converted
        return "{\"id\":"
            + JqFormatter.ToJson(JqValue.FromString(projectId))
            + ",\"title\":\"Workflow\",\"fields\":{\"nodes\":[]},\"workflows\":{\"nodes\":[]}}";
    }

    // The repository's node id, which makes the new project the repository's and links it
    private string? RepositoryNodeId(TickRepository repository)
    {
        SessionOutput repositoryNode = this._tools.GitHub(
            arguments:
            [
                "api",
                "graphql",
                "-f",
                REPOSITORY_QUERY,
                "-f",
                "o=" + repository.Owner,
                "-f",
                "r=" + repository.Repo,
                "--jq",
                ".data.repository.id",
            ],
            input: null
        );

        if (repositoryNode.Status != 0)
        {
            this._tools.Warn(
                "Workflow project: cannot resolve repo node ID for "
                    + repository.RepoFull
                    + Shown(ErrorSummary(repositoryNode.Errors))
            );

            return null;
        }

        return repositoryNode.Trimmed;
    }

    private SessionOutput CreateProjectV2(string ownerId, string repositoryId)
    {
        return this._tools.GitHub(
            arguments:
            [
                "api",
                "graphql",
                "-f",
                CREATE_MUTATION,
                "-f",
                "ownerId=" + ownerId,
                "-f",
                "title=" + WORKFLOW_TITLE,
                "-f",
                "repoId=" + repositoryId,
                "--jq",
                ".data.createProjectV2.projectV2.id",
            ],
            input: null
        );
    }

    // An id gh's --jq printed, or empty for none: a failed read, null, or an object (an error reply)
    private static string NodeId(SessionOutput? output)
    {
        string id = output is { Status: 0 } ? output.Trimmed : string.Empty;

        return StringComparer.Ordinal.Equals(x: id, y: "null") || id.Length > 0 && id[0] == '{' ? string.Empty : id;
    }

    // Non-fatal throughout: each failure warns and the invites are skipped
    private void InviteTrustedCollaborators(TickRepository repository, string projectId)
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

        string? lookup = this.Answer(
            answer: BoardWrites.CollaboratorLookup(trustedLogins: users, problem: out string problem),
            problem: problem,
            read: "board-collaborator-lookup",
            pattern: LookupAnswer
        );

        if (lookup is null)
        {
            return;
        }

        int newline = lookup.IndexOf('\n', StringComparison.Ordinal);
        int count = int.Parse(s: lookup[..newline], provider: CultureInfo.InvariantCulture);

        if (count > 0)
        {
            this.Invite(projectId: projectId, query: lookup[(newline + 1)..].TrimEnd('\n'), count: count);
        }
    }

    private void Invite(string projectId, string query, int count)
    {
        SessionOutput found = this._tools.GitHub(arguments: ["api", "graphql", "-f", "query=" + query], input: null);

        if (found.Status != 0)
        {
            this._tools.Warn("Workflow project: user-node lookup failed" + Shown(ErrorSummary(found.Errors)));

            return;
        }

        string? input = this.Answer(
            answer: BoardWrites.CollaboratorInvite(
                lookup: found.Trimmed,
                projectId: projectId,
                count: count,
                problem: out string problem
            ),
            problem: problem,
            read: "board-collaborator-invite",
            pattern: InviteAnswer
        );

        if (input is null || input.Length == 0)
        {
            return;
        }

        SessionOutput invited = this._tools.GitHub(arguments: ["api", "graphql", "--input", "-"], input: input);

        if (invited.Status != 0)
        {
            this._tools.Warn(
                "Workflow project: updateProjectV2Collaborators failed"
                    + Shown(ErrorSummary(invited.Errors))
                    + " - add collaborators manually at github.com"
            );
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
