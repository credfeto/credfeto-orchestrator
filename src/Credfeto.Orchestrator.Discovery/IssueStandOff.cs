using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Discovery;

// Whether oneshot's main stands off an open Issue it has read (slice 104 of ~110, #252): assigned and a newline when it is
// assigned to someone other than the bot (<me>), as the stand-off's jq -e test decided it (#1142,
// IssueFields.AssignedToAnother), else none and a newline. The Issue is read as read_issue_fields reads it
// (IssueFields.Read), so one that read refuses is refused here too (null, with the reason): main skips such an Issue
// before it asks
public static class IssueStandOff
{
    public const string Assigned = "assigned";
    public const string None = "none";

    public static string? Decide(string issue, string me, out string problem)
    {
        IReadOnlyList<string>? fields = IssueFields.Read(issue: issue, me: me, problem: out problem);

        if (fields is null)
        {
            return null;
        }

        return (StringComparer.Ordinal.Equals(x: fields[2], y: "true") ? Assigned : None) + "\n";
    }
}
