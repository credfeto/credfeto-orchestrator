using System;
using System.Text.RegularExpressions;
using Credfeto.Orchestrator.Discovery;

namespace Credfeto.Orchestrator.Run;

// The in-process reads of the board's responses (slice 128 of 128 of #252): each reader answers what the tool's
// discovery command printed for _discovery_tool_read, and an answer that is refused or does not have the shape the
// shell read is a failed read, warned about, never a guess
public sealed partial class TickWorkflowBoard
{
    // The reader's answer when it answered with the shape expected, else null with a warning naming the read
    private string? Answer(string? answer, string problem, string read, Regex pattern)
    {
        if (answer is null)
        {
            this._tools.Warn("discovery " + read + " could not read the response: " + problem);

            return null;
        }

        if (!pattern.IsMatch(answer))
        {
            this._tools.Warn("discovery " + read + " printed an answer the shell cannot read");

            return null;
        }

        return answer;
    }

    [GeneratedRegex(pattern: "\\A[^\n]*\n\\z", options: RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OneLine { get; }

    [GeneratedRegex(
        pattern: "\\A(?:[0-9]+\n)?\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex SetupIssueAnswer { get; }

    [GeneratedRegex(
        pattern: "\\A(?:(?:Issue|PullRequest)\t[^\t\n]+\t[^\t\n]+\n)*\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex BoardItemsAnswer { get; }

    [GeneratedRegex(
        pattern: "\\A(?:present\t[^\t\n]*|absent)\n\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex CardStatusAnswer { get; }

    [GeneratedRegex(
        pattern: "scope|permission|authoriz",
        options: RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex AuthFailure { get; }
}
