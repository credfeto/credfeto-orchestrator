using System;

namespace Credfeto.Orchestrator.Discovery;

// The GitHub health gate's decision, worded as oneshot's main logged it before the tool decided it (slice 100 of ~110):
// "skip <message>" for a serious incident on a used component, "warn <message>" for a minor one or for a status that
// could not be read (the gate fails open), and nothing when no incident is open on a used component. Each answer is one
// line ended by a newline. The incident's line is split at its tabs as main split github_incident_open's output, with
// ${line%%$'\t'*} and ${line#*$'\t'}
public static class GitHubGateAnswer
{
    private const char TAB = '\t';
    private const string DASH = " — ";

    public static string Decide(GitHubIncident incident, string url)
    {
        return incident.Kind switch
        {
            GitHubIncidentKind.SERIOUS => Serious(incident.Line),
            GitHubIncidentKind.MINOR => Minor(incident.Line),
            GitHubIncidentKind.NONE => string.Empty,
            _ => Unreadable(url),
        };
    }

    public static string Unreadable(string url)
    {
        return "warn Could not read GitHub status from " + url + DASH + "carrying on as if GitHub is healthy\n";
    }

    private static string Serious(string line)
    {
        return "skip GitHub incident open ("
            + Before(line)
            + ", since "
            + After(line)
            + ")"
            + DASH
            + "skipping work this tick\n";
    }

    private static string Minor(string line)
    {
        string rest = After(line);

        return "warn GitHub incident open ("
            + Before(line)
            + ", since "
            + Before(rest)
            + ", "
            + After(rest)
            + ")"
            + DASH
            + "minor, continuing\n";
    }

    // ${text%%$'\t'*}: the text before its first tab, or all of it when it holds none
    private static string Before(string text)
    {
        int tab = text.IndexOf(TAB, StringComparison.Ordinal);

        return tab < 0 ? text : text[..tab];
    }

    // ${text#*$'\t'}: the text after its first tab, or all of it when it holds none
    private static string After(string text)
    {
        int tab = text.IndexOf(TAB, StringComparison.Ordinal);

        return tab < 0 ? text : text[(tab + 1)..];
    }
}
