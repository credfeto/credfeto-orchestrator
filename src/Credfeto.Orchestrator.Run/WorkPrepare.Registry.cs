using System;
using System.Linq;

namespace Credfeto.Orchestrator.Run;

// The registry gate and the label sync of run work-prepare (slice 127 of 128 of #252), as lib/github-health's
// pr_waits_for_github_registry and lib/github's sync_pr_labels_from_linked_issues took them
public sealed partial class WorkPrepare
{
    private const string OPEN = "open";

    // While GitHub Packages has a serious incident, a pull request in a container repository of a registry owner can
    // neither build, push nor pull its images (#1965). The container check and the incident read are each made once a
    // run, the request carrying what the run has found so far
    private bool WaitsForRegistry(WorkPrepareRequest request, WorkPrepareState state)
    {
        string repository = request.Context.Repository;
        int slash = repository.IndexOf('/', StringComparison.Ordinal);
        string owner = slash < 0 ? repository : repository[..slash];
        bool listed = request.RegistryOwners.Any(listedOwner =>
            StringComparer.OrdinalIgnoreCase.Equals(x: listedOwner, y: owner)
        );

        if (!listed)
        {
            return false;
        }

        if (state.ContainerRepository.Length == 0)
        {
            bool tracked =
                this._tools.Exists(request.Context.CheckoutDirectory + "/.git")
                && this._tools.TracksContainerFiles(request.Context);
            state.ContainerRepository = tracked ? "1" : "0";
        }

        if (!StringComparer.Ordinal.Equals(x: state.ContainerRepository, y: "1"))
        {
            return false;
        }

        if (state.IncidentState.Length == 0)
        {
            string? incident = this._tools.OpenIncident(context: request.Context, query: request.Incident);
            state.IncidentState = incident is null ? "clear" : OPEN;
            state.IncidentName = IncidentName(incident ?? string.Empty);
        }

        return StringComparer.Ordinal.Equals(x: state.IncidentState, y: OPEN);
    }

    // The incident's name: what githubstatus.com's answer holds before its first tab
    private static string IncidentName(string incident)
    {
        int tab = incident.IndexOf('\t', StringComparison.Ordinal);

        return tab < 0 ? incident : incident[..tab];
    }

    // Each label of an Issue the pull request closes that the pull request lacks is added to it
    private void SyncLabels(WorkPrepareRequest request)
    {
        WorkContext context = request.Context;
        string? labels = this._tools.ClosingIssueLabels(context);

        if (string.IsNullOrEmpty(labels))
        {
            return;
        }

        string? names = request.LabelNames
            ?? this._tools.LabelNames(context: context, pullRequestJson: request.PullRequestJson);

        if (names is null)
        {
            this._tools.Warn(
                "PR #"
                    + context.Number
                    + ": could not read its labels - not syncing labels from its linked issues this time"
            );

            return;
        }

        string had = "\n" + names + "\n";

        foreach (string label in labels.Split('\n'))
        {
            if (label.Length > 0 && !had.Contains("\n" + label + "\n", StringComparison.Ordinal))
            {
                this._tools.Info("PR #" + context.Number + ": adding label '" + label + "' from a linked issue");
                this._tools.AddLabel(context: context, label: label);
            }
        }
    }
}
