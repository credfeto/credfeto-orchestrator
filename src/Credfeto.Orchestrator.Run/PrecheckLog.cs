using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// lib/podman's summarise_precheck_log and precheck_log_tail (slice 128 of 128 of #252), over the log with its colour
// codes and line-ending carriage returns removed. The summary lists each failing hook as "  - <hook>" with up to
// maxLines of its output indented six spaces: a pre-commit status line ending Failed, whose output follows it, or a
// hook script's "✗ <step>" die line, whose output is the lines before it since the step's "→ " line (not again after
// framework failures in the same step, nor pre-commit-check's own closing line). At most maxHooks are listed; long
// lines are cut at 240 characters. Null when no failing hook is recognised, so the caller quotes the tail instead
public static partial class PrecheckLog
{
    private const int LINE_LENGTH = 240;

    private const string INDENT = "      ";

    private const string DIE_PREFIX = "✗ ";

    private const string STEP_PREFIX = "→ ";

    public static string? Summarise(string log, int maxLines, int maxHooks)
    {
        Summary summary = new(maxLines: Math.Max(val1: maxLines, val2: 1), maxHooks: maxHooks);

        foreach (string line in Clean(log))
        {
            summary.Take(line);
        }

        return summary.End();
    }

    // The last maxLines lines that are not blank, each cut at 240 characters and indented six spaces
    public static string Tail(string log, int maxLines)
    {
        List<string> lines = [.. Clean(log).Where(static line => !string.IsNullOrWhiteSpace(line))];

        return string.Join(
            separator: '\n',
            values: lines
                .Skip(Math.Max(val1: 0, val2: lines.Count - maxLines))
                .Select(static line => INDENT + Cut(line))
        );
    }

    private static IEnumerable<string> Clean(string log)
    {
        string text = Colour().Replace(input: log, replacement: string.Empty);
        string[] lines = text.Split('\n');
        int count = lines.Length > 0 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;

        return lines.Take(count).Select(static line => line.Length > 0 && line[^1] == '\r' ? line[..^1] : line);
    }

    private static string Cut(string line)
    {
        return line.Length > LINE_LENGTH ? line[..LINE_LENGTH] : line;
    }

    private static string Clip(string line)
    {
        return line.Length > LINE_LENGTH ? line[..LINE_LENGTH] + "..." : line;
    }

    [GeneratedRegex(
        pattern: "\u001b\\[[0-9;]*[A-Za-z]",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Colour();

    [GeneratedRegex(
        pattern: @"\.\.\.+(\([^)]*\))?(?<result>Passed|Failed|Skipped)$",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex StatusLine();

    [GeneratedRegex(
        pattern: "^- (hook id|exit code|duration):",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex HookDetail();

    // The awk program's state as it reads the log a line at a time
    private sealed class Summary
    {
        private readonly string[] _buffer;
        private readonly int _maxHooks;
        private readonly int _maxLines;
        private readonly List<string> _output = [];
        private int _buffered;
        private int _count;
        private int _extra;
        private int _hooks;
        private bool _inHook;
        private bool _shown;
        private bool _stepHadHook;

        public Summary(int maxLines, int maxHooks)
        {
            this._maxLines = maxLines;
            this._maxHooks = maxHooks;
            this._buffer = new string[maxLines];
        }

        public void Take(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            Match status = StatusLine().Match(line);

            if (status.Success)
            {
                this.Status(
                    name: line[..status.Index],
                    failed: StringComparer.Ordinal.Equals(x: status.Groups["result"].Value, y: "Failed")
                );

                return;
            }

            if (line.StartsWith(value: STEP_PREFIX, comparisonType: StringComparison.Ordinal))
            {
                this.EndHook();
                this._buffered = 0;
                this._stepHadHook = false;

                return;
            }

            if (line.StartsWith(value: DIE_PREFIX, comparisonType: StringComparison.Ordinal))
            {
                this.Die(line[DIE_PREFIX.Length..]);

                return;
            }

            if (this._inHook)
            {
                if (!HookDetail().IsMatch(line))
                {
                    this.AddLine(line);
                }

                return;
            }

            this._buffer[this._buffered % this._maxLines] = line;
            ++this._buffered;
        }

        public string? End()
        {
            this.EndHook();

            if (this._hooks > this._maxHooks)
            {
                this._output.Add(
                    "  - ... and " + Number(this._hooks - this._maxHooks) + " more failing hook(s); see the log"
                );
            }

            return this._hooks > 0 ? string.Join(separator: '\n', values: this._output) : null;
        }

        private void Status(string name, bool failed)
        {
            if (failed)
            {
                this.NewHook(name);
                this._stepHadHook = true;
            }
            else
            {
                this.EndHook();
            }

            this._buffered = 0;
        }

        private void Die(string message)
        {
            this.EndHook();

            if (!StringComparer.Ordinal.Equals(x: message, y: "pre-commit hook failed") && !this._stepHadHook)
            {
                this.NewHook(message);
                int first = this._buffered > this._maxLines ? this._buffered - this._maxLines : 0;

                for (int i = first; i < this._buffered; ++i)
                {
                    this.AddLine(this._buffer[i % this._maxLines]);
                }

                if (this._shown && first > 0)
                {
                    this._output.Add(INDENT + "(" + Number(first) + " earlier line(s) in the log)");
                }

                this._inHook = false;
            }

            this._buffered = 0;
            this._stepHadHook = false;
        }

        private void NewHook(string name)
        {
            this.EndHook();
            ++this._hooks;
            this._shown = this._hooks <= this._maxHooks;

            if (this._shown)
            {
                this._output.Add("  - " + Clip(name));
            }

            this._inHook = true;
        }

        private void EndHook()
        {
            if (this._inHook && this._shown && this._extra > 0)
            {
                this._output.Add(INDENT + "(" + Number(this._extra) + " more line(s) in the log)");
            }

            this._inHook = false;
            this._extra = 0;
            this._count = 0;
        }

        private void AddLine(string line)
        {
            if (!this._shown)
            {
                return;
            }

            if (this._count < this._maxLines)
            {
                this._output.Add(INDENT + Clip(line));
                ++this._count;
            }
            else
            {
                ++this._extra;
            }
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
