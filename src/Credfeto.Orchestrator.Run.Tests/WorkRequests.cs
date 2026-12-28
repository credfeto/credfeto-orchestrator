using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run.Tests;

// The records the Work block's tests send each step, as lib/work-item sends them, each changed by name=value overrides
internal static class WorkRequests
{
    public const string CHECKOUT = "/w/acme/r1";

    public const string SESSIONS = "/s";

    public const string RULES = "/rules";

    public const string PR_JSON = "{\"number\":5}";

    public static readonly FingerprintCalculator Fingerprints = new();

    public static WorkRecords Records(IReadOnlyList<string> records)
    {
        return WorkRecords.Read([.. records.Select(Encoding.UTF8.GetBytes)])
            ?? throw new InvalidOperationException("not records");
    }

    public static WorkContext Context(string type)
    {
        return WorkContext.Read(Records(Common(type))) ?? throw new InvalidOperationException("no context");
    }

    public static WorkPrepareRequest Prepare(string type, params string[] overrides)
    {
        string[] own =
        [
            "registry-owner=acme",
            "component=Packages",
            "serious-impact=major",
            "outage-status=major_outage",
            "status-url=https://status.example/api",
            "incident-state=",
            "incident-name=",
            "container=",
            "merge-state=CLEAN",
            "head-branch=feat/5-x",
            "cross-repository=false",
            "labels-known=true",
            "label-names=",
            "unaddressed=",
            "pr-json=" + PR_JSON,
            "autostash-prefix=orchestrator-autostash",
            "autostash-keep=2",
            "trusted=",
            "whitelist=owner",
            "creator=creator-bot",
            "apps=",
            "collaborator-attempts=1",
            "collaborator-delay=0",
            "fetch-attempts=1",
            "fetch-delay=0",
            "schema-version=3",
            "items-json=[]",
        ];

        return WorkPrepareRequest.Read(Records(With(type: type, own: own, overrides: overrides)))
            ?? throw new InvalidOperationException("not a work-prepare request");
    }

    public static WorkReadyRequest Ready(string type)
    {
        return WorkReadyRequest.Read(
            Records(With(type: type, own: ["state-dir=/state", "rules=" + RULES], overrides: []))
        ) ?? throw new InvalidOperationException("not a work-ready request");
    }

    public static WorkStartRequest Start(string type, params string[] overrides)
    {
        string[] own =
        [
            "ai-instructions=" + CHECKOUT + "/.ai-instructions",
            "max-pr-total=40",
            "max-issue-total=30",
            "rules=" + RULES,
            "container-repo=/workspace/repo",
            "container-rules=/workspace/rules",
        ];

        return WorkStartRequest.Read(Records(With(type: type, own: own, overrides: overrides)))
            ?? throw new InvalidOperationException("not a work-start request");
    }

    public static WorkPromptsRequest Prompts(string type, params string[] overrides)
    {
        string[] own =
        [
            "board-record=repo-full=acme/r1",
            "board-record=board=true",
            "review-record=review-rounds=3",
            "container-repo=/workspace/repo",
            "container-ai-instructions=/workspace/repo/.ai-instructions",
            "trusted=[\"owner\"]",
            "dirty-branch=",
            "background-stall=",
            "precheck-section=SECTION",
            "plan-approved=",
            "merge-state=",
            "branch=feat/5-x",
            "dependency-pr=",
            "dependency-branch=",
            "next-phase=PHASE E (code review)",
            "pr-json=" + PR_JSON,
            "review-comments=",
            "issue-comments=",
            "me=bot",
            "comment-max=500",
            "comments-max=20",
        ];

        return WorkPromptsRequest.Read(Records(With(type: type, own: own, overrides: overrides)))
            ?? throw new InvalidOperationException("not a work-prompts request");
    }

    public static string[] Common(string type)
    {
        return
        [
            "tool=/opt/tool",
            "type=" + type,
            "id=" + (StringComparer.Ordinal.Equals(x: type, y: WorkContext.ISSUE) ? "7" : "5"),
            "repo=acme/r1",
            "owner=acme",
            "checkout=" + CHECKOUT,
            "sessions=" + SESSIONS,
            "ctype=C.UTF-8",
            "collate=C.UTF-8",
            "mcp-url=https://mcp.example/mcp",
        ];
    }

    // The common and step's records, each override replacing the record of its name
    private static string[] With(string type, IReadOnlyList<string> own, IReadOnlyList<string> overrides)
    {
        HashSet<string> replaced = [with(StringComparer.Ordinal), .. overrides.Select(Name)];

        return [.. Common(type).Concat(own).Where(record => !replaced.Contains(Name(record))), .. overrides];
    }

    private static string Name(string record)
    {
        return record[..record.IndexOf('=', StringComparison.Ordinal)];
    }
}
