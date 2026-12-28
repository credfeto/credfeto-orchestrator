using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What oneshot sends run work-prepare (slice 127 of 128 of #252): the item's context; the
// registry gate's owners, githubstatus.com read and the run's caches of it (the incident's state and name, and whether
// the repository is a container repository: 0, 1 or empty for not known yet); for a pull request the merge state the
// PR paths settled on, its head branch, whether it is from a fork, its label names when read_pr_fields read them,
// whether a trusted comment is unaddressed and its JSON; the autostash prefix and how many to keep; the trusted logins
// read this run (empty for none) and how to read them; the GitHub reads' retries; the fingerprint schema; and the queue
[DebuggerDisplay("{Context.Named}")]
public sealed record WorkPrepareRequest(
    WorkContext Context,
    IReadOnlyList<string> RegistryOwners,
    WorkIncidentQuery Incident,
    string IncidentState,
    string IncidentName,
    string ContainerRepository,
    string MergeState,
    string HeadBranch,
    bool CrossRepository,
    string? LabelNames,
    bool Unaddressed,
    string AutostashPrefix,
    string AutostashKeep,
    string TrustedLogins,
    WorkTrustedQuery Trusted,
    WorkRetry Fetch,
    int SchemaVersion,
    string ItemsJson,
    string PullRequestJson
)
{
    private static readonly string[] TextNames =
    [
        "status-url",
        "incident-state",
        "incident-name",
        "container",
        "merge-state",
        "autostash-prefix",
        "autostash-keep",
        "trusted",
        "items-json",
        "pr-json",
    ];

    private static readonly string[] NumberNames =
    [
        "collaborator-attempts",
        "collaborator-delay",
        "fetch-attempts",
        "fetch-delay",
        "schema-version",
    ];

    // The request in the records, or null when one is missing or a number is not one
    public static WorkPrepareRequest? Read(WorkRecords records)
    {
        WorkContext? context = WorkContext.Read(records);
        string?[] texts = Array.ConvertAll(array: TextNames, converter: records.Text);
        int?[] numbers = Array.ConvertAll(array: NumberNames, converter: records.Number);

        if (
            context is null
            || Array.Exists(array: texts, match: text => text is null)
            || Array.Exists(array: numbers, match: number => number is null)
        )
        {
            return null;
        }

        string labelNames = records.Text("label-names") ?? string.Empty;

        return new(
            Context: context,
            RegistryOwners: records.All("registry-owner"),
            Incident: new(
                StatusEndpoint: texts[0]!,
                Components: records.All("component"),
                SeriousImpacts: records.All("serious-impact"),
                OutageStatuses: records.All("outage-status")
            ),
            IncidentState: texts[1]!,
            IncidentName: texts[2]!,
            ContainerRepository: texts[3]!,
            MergeState: texts[4]!,
            HeadBranch: records.Text("head-branch") ?? string.Empty,
            CrossRepository: IsTrue(records.Text("cross-repository")),
            LabelNames: IsTrue(records.Text("labels-known")) ? labelNames : null,
            Unaddressed: IsTrue(records.Text("unaddressed")),
            AutostashPrefix: texts[5]!,
            AutostashKeep: texts[6]!,
            TrustedLogins: texts[7]!,
            Trusted: new(
                Whitelist: records.Text("whitelist") ?? string.Empty,
                Creator: records.Text("creator") ?? string.Empty,
                Apps: records.Text("apps") ?? string.Empty,
                Retry: new(Attempts: numbers[0]!.Value, DelaySeconds: numbers[1]!.Value)
            ),
            Fetch: new(Attempts: numbers[2]!.Value, DelaySeconds: numbers[3]!.Value),
            SchemaVersion: numbers[4]!.Value,
            ItemsJson: texts[8]!,
            PullRequestJson: texts[9]!
        );
    }

    private static bool IsTrue(string? text)
    {
        return StringComparer.Ordinal.Equals(x: text, y: "true");
    }
}
