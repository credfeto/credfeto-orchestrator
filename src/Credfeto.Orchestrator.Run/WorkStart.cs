using System;
using System.Collections.Generic;
using System.Globalization;

namespace Credfeto.Orchestrator.Run;

// run work-start (slice 127 of 128 of #252): the Work block once the board is discovered, as main took it: the item's
// invocation counters (unreadable ones skip it, before anything is notified or launched: the backstop would start
// from zero and the session's count overwrite the real total), the runaway backstop's verdict (never passed on a
// guess), the fresh-session line, and for a runaway item the reason of its Blocked write, the last session's diagnostic
// appended; else the .ai-instructions path as the container sees it and whether the last session stalled in the
// background (#1326). Verdicts: continue, skip, or runaway (main sends the start notice either way, then a runaway
// item's Blocked write). Values: the total and idle counts, the Overall text, the container path, the background-stall
// flag, whether this is a pull request's first touch, and the runaway reason
public sealed class WorkStart
{
    public const string Step = "work-start";

    public const int ValueCount = 7;

    public const string RUNAWAY = "runaway";

    private const string SKIPPING = " - skipping this item for now";

    // runaway_backstop_verdict's readable answers: a word and a newline
    private static readonly HashSet<string> Verdicts =
    [
        with(StringComparer.Ordinal),
        "runaway\n",
        "first-touch\n",
        "worked\n",
    ];

    private readonly IWorkTools _tools;

    public WorkStart(IWorkTools tools)
    {
        this._tools = tools;
    }

    public WorkAnswer Decide(WorkStartRequest request)
    {
        WorkContext context = request.Context;
        WorkTally tally = new(Step);
        (int Total, int Idle)? counts = WorkCounters.Read(tools: this._tools, context: context);

        if (counts is not { } read)
        {
            this._tools.Warn(
                "Skipping " + context.Named + ": could not read its invocation counters - retrying next tick"
            );
            tally.Error("could not read the invocation counters" + SKIPPING);

            return tally.Answer(verdict: WorkTally.SKIP, values: new string[ValueCount]);
        }

        string total = Text(read.Total);
        string max = Text(context.IsPullRequest ? request.MaxPullRequestTotal : request.MaxIssueTotal);
        string? verdict = this.Backstop(context: context, total: total, max: max);

        if (verdict is null)
        {
            this._tools.Warn(
                "Skipping "
                    + context.Named
                    + ": could not tell whether it has used up its invocations - retrying next tick"
            );
            tally.Error("could not decide the runaway backstop" + SKIPPING);

            return tally.Answer(verdict: WorkTally.SKIP, values: new string[ValueCount]);
        }

        this._tools.Info("Starting fresh single-phase session for " + context.Named);
        string overall = total + " / " + max;
        string firstTouch =
            context.IsPullRequest && StringComparer.Ordinal.Equals(x: verdict, y: "first-touch") ? "true" : "false";

        if (StringComparer.Ordinal.Equals(x: verdict, y: RUNAWAY))
        {
            return this.Runaway(
                context: context,
                tally: tally,
                values: [total, Text(read.Idle), overall, string.Empty, "false", firstTouch]
            );
        }

        string container = ContainerPath(request);
        string stalled = this.Marked(context: context, kind: "background-stall") ? "true" : "false";

        return tally.Answer(
            verdict: WorkTally.CONTINUE,
            values: [total, Text(read.Idle), overall, container, stalled, firstTouch, string.Empty]
        );
    }

    // The runaway backstop: a non-converging item cannot loop for ever. Blocked by main, after the start notice; the
    // warning is main's to print then
    private WorkAnswer Runaway(WorkContext context, WorkTally tally, string[] values)
    {
        string total = values[0];
        string reason = context.IsPullRequest
            ? "This PR has been worked "
                + total
                + " times by the automation without reaching a mergeable state. Blocking for a human to investigate."
            : "This issue has been worked "
                + total
                + " times by the automation without producing a mergeable pull request. Blocking for a human to investigate.";
        string warning =
            context.Label
            + " in "
            + context.Repository
            + " used "
            + total
            + " agent invocations without converging - marking Blocked";
        tally.CountBlocked("used " + total + " agent invocations without converging - marking Blocked");

        return tally.Answer(
            verdict: RUNAWAY,
            values: [.. values, this.WithDiagnostic(context: context, reason: reason)],
            message: warning
        );
    }

    // runaway_backstop_verdict: runaway, first-touch or worked, or null when the tool could not say (it has warned)
    private string? Backstop(WorkContext context, string total, string max)
    {
        WorkStateAnswer? answer = this._tools.StateRead(
            context: context,
            query: "runaway-backstop",
            arguments:
            [
                "--session-dir",
                context.SessionDirectory,
                "--type",
                context.ItemType,
                "--id",
                context.Number,
                "--total",
                total,
                "--max",
                max,
            ]
        );

        if (answer is null)
        {
            return null;
        }

        string word = answer.Value.Output;

        if (answer.Value.Status == 0 && Verdicts.Contains(word))
        {
            return word[..^1];
        }

        this._tools.Warn(
            context.Command
                + " state runaway-backstop printed an answer the shell cannot read - cannot tell whether "
                + context.ItemType
                + " #"
                + context.Number
                + " has used up its invocations"
        );

        return null;
    }

    // append_last_diagnostic_to_reason: the last session's diagnostic, cut for display, in a code fence
    private string WithDiagnostic(WorkContext context, string reason)
    {
        WorkStateAnswer? answer = this._tools.StateRead(
            context: context,
            query: "last-diagnostic",
            arguments: ["--session-dir", context.SessionDirectory, "--type", context.ItemType, "--id", context.Number]
        );
        string diagnostic = answer is { } read ? read.Output.TrimEnd('\n') : string.Empty;

        if (diagnostic.Length == 0)
        {
            return reason;
        }

        string shown = (this._tools.Truncate(context: context, text: diagnostic) ?? diagnostic).Replace('`', '\'');

        return reason + "\n\nLast session's diagnostic:\n```\n" + shown + "\n```";
    }

    private bool Marked(WorkContext context, string kind)
    {
        WorkStateAnswer? answer = this._tools.StateRead(
            context: context,
            query: "marker",
            arguments:
            [
                "--session-dir",
                context.SessionDirectory,
                "--type",
                context.ItemType,
                "--id",
                context.Number,
                "--kind",
                kind,
            ]
        );

        return answer is { Status: 0 };
    }

    // host_to_container_path: matched on a directory boundary, so a path under one directory is never taken for one
    // under a sibling whose name merely starts the same way
    public static string ContainerPath(WorkStartRequest request)
    {
        string path = request.Instructions;

        return Under(path: path, directory: request.Context.CheckoutDirectory, container: request.ContainerRepository)
            ?? Under(path: path, directory: request.RulesDirectory, container: request.ContainerRules)
            ?? path;
    }

    private static string? Under(string path, string directory, string container)
    {
        if (directory.Length == 0)
        {
            return null;
        }

        if (StringComparer.Ordinal.Equals(x: path, y: directory))
        {
            return container;
        }

        return path.StartsWith(directory + "/", StringComparison.Ordinal)
            ? container + "/" + path[(directory.Length + 1)..]
            : null;
    }

    private static string Text(int number)
    {
        return number.ToString(CultureInfo.InvariantCulture);
    }
}
