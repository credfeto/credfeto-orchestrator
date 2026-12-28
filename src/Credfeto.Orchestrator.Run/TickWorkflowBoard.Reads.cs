using System;
using System.Text.RegularExpressions;
using Credfeto.Orchestrator.Discovery;

namespace Credfeto.Orchestrator.Run;

// The in-process reads of the board's responses (slice 128 of 128 of #252): each reader answers what the tool's
// discovery command printed for _discovery_tool_read, _ps_read and _ps_conversion_read, and an answer that is refused
// or does not have the shape the shell read is a failed read, warned about, never a guess
public sealed partial class TickWorkflowBoard
{
    private const string PROJECTS_QUERY =
        "query($owner:String!,$repo:String!,$cursor:String){repository(owner:$owner,name:$repo){projectsV2(first:100,"
        + "after:$cursor){nodes{id title fields(first:50){nodes{...on ProjectV2SingleSelectField{id name options{id"
        + " name color description}}}} workflows(first:30){nodes{id name enabled}}}pageInfo{endCursor hasNextPage}}}}";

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

    // _ps_read: a project-status-field read of a board or a field, its trailing newline dropped
    private string? StatusRead(string field, Regex pattern, string input)
    {
        return this.Answer(
                answer: ProjectStatusFields.Field(json: input, field: field, problem: out string problem),
                problem: problem,
                read: "project-status-field --field " + field,
                pattern: pattern
            )
            ?.TrimEnd('\n');
    }

    // _ps_conversion_read, its trailing newlines dropped
    private string? ConversionRead(string field, Regex pattern, string input)
    {
        return this.Answer(
                answer: ProjectStatusConversion.Field(input: input, field: field, problem: out string problem),
                problem: problem,
                read: "project-status-conversion --field " + field,
                pattern: pattern
            )
            ?.TrimEnd('\n');
    }

    // project_status_is_converted and _ps_has_all_states: null when the tool cannot tell
    private bool? Converted(string board)
    {
        return this.Truth(field: "converted", input: board);
    }

    private bool? Truth(string field, string input)
    {
        string? answer = this.StatusRead(field: field, pattern: Boolean, input: input);

        return answer is null ? null : StringComparer.Ordinal.Equals(x: answer, y: "true");
    }

    [GeneratedRegex(pattern: "\\A[^\n]*\n\\z", options: RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OneLine { get; }

    [GeneratedRegex(
        pattern: "\\A\\{[^\n]*\\}\n\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex JsonLine { get; }

    [GeneratedRegex(
        pattern: "\\A(?:\\{[^\n]*\\}\n)?\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex JsonLineOrNothing { get; }

    [GeneratedRegex(
        pattern: "\\A(?:null|\\{[^\n]*\\})\n\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex JsonLineOrNull { get; }

    [GeneratedRegex(
        pattern: "\\A(?:[^\n]*\n)?\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex TextLineOrNothing { get; }

    [GeneratedRegex(
        pattern: "\\A(?:true|false)\n\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Boolean { get; }

    [GeneratedRegex(
        pattern: "\\A(?:[^\n]*\n)*\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Lines { get; }

    [GeneratedRegex(
        pattern: "\\A(?:\\{[^\n]*\\}\n)*\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex JsonLines { get; }

    [GeneratedRegex(
        pattern: "\\A\\[[^\n]*\\]\n\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex JsonArrayLine { get; }

    [GeneratedRegex(
        pattern: "\\A(?:[0-9]+\n)?\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex SetupIssueAnswer { get; }

    [GeneratedRegex(
        pattern: "\\A(?:true|false)\n[^\n]*\n(?:[^\n]+\n)*\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ApprovedAnswer { get; }

    [GeneratedRegex(
        pattern: "\\A(?:true|false)\n[^\n]*\n(?:empty|listed)\n(?:[^\t\n]+\t[^\t\n]*\n)*\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ListingAnswer { get; }

    [GeneratedRegex(
        pattern: "\\A(?:present\n[^\n]*|absent\n|unknown\n)\n\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex CardAnswer { get; }

    [GeneratedRegex(
        pattern: "\\A(?:0\n|[1-9][0-9]*\nquery\\{[^\n]*\\}\n)\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex LookupAnswer { get; }

    [GeneratedRegex(
        pattern: "\\A(?:\\{[^\n]*\\}\n)?\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex InviteAnswer { get; }

    [GeneratedRegex(
        pattern: "scope|permission|authoriz",
        options: RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex AuthFailure { get; }
}
