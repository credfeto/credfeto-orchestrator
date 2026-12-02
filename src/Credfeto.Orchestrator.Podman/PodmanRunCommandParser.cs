using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Credfeto.Orchestrator.Podman;

// podman run-container --timeout <duration> --kill-after <duration> --logged-arguments <n> --status-file <file>
// [--dry-run]: options in any order, each at most once; --status-file may be left out of a dry run only;
// --logged-arguments is ASCII digits
internal static class PodmanRunCommandParser
{
    private const string TIMEOUT = "--timeout";
    private const string KILL_AFTER = "--kill-after";
    private const string LOGGED_ARGUMENTS = "--logged-arguments";
    private const string STATUS_FILE = "--status-file";
    private const string DRY_RUN = "--dry-run";

    private static readonly IReadOnlyList<string> ValueOptions = [TIMEOUT, KILL_AFTER, LOGGED_ARGUMENTS, STATUS_FILE];

    public static PodmanWriteCommand? Parse(IReadOnlyList<string> args, out string error)
    {
        Dictionary<string, string> values = [with(StringComparer.Ordinal)];
        bool dryRun = false;
        int index = 2;

        while (index < args.Count)
        {
            string option = args[index];

            if (StringComparer.Ordinal.Equals(x: option, y: DRY_RUN))
            {
                if (dryRun)
                {
                    error = $"{option} given twice";

                    return null;
                }

                dryRun = true;
                index++;

                continue;
            }

            if (!IsValueOption(option))
            {
                error = $"unknown option '{option}'";

                return null;
            }

            if (index + 1 >= args.Count)
            {
                error = $"{option} needs a value";

                return null;
            }

            if (!values.TryAdd(key: option, value: args[index + 1]))
            {
                error = $"{option} given twice";

                return null;
            }

            index += 2;
        }

        return Build(values: values, dryRun: dryRun, error: out error);
    }

    private static PodmanWriteCommand? Build(Dictionary<string, string> values, bool dryRun, out string error)
    {
        foreach (string option in ValueOptions)
        {
            bool optional = dryRun && StringComparer.Ordinal.Equals(x: option, y: STATUS_FILE);

            if (!optional && !values.ContainsKey(option))
            {
                error = $"podman run-container needs {option}";

                return null;
            }
        }

        if (!TryCount(text: values[LOGGED_ARGUMENTS], count: out int logged))
        {
            error = $"{LOGGED_ARGUMENTS} needs a count of arguments";

            return null;
        }

        error = string.Empty;

        return new(Write: PodmanWrite.RUN_CONTAINER, Target: string.Empty, HideOutput: false, DryRun: dryRun)
        {
            Run = new(
                Timeout: values[TIMEOUT],
                KillAfter: values[KILL_AFTER],
                LoggedArguments: logged,
                StatusFile: values.GetValueOrDefault(key: STATUS_FILE, defaultValue: string.Empty)
            ),
        };
    }

    private static bool IsValueOption(string option)
    {
        return ValueOptions.Contains(value: option, comparer: StringComparer.Ordinal);
    }

    private static bool TryCount(string text, out int count)
    {
        count = 0;

        return text.Length is > 0 and <= 9
            && !text.AsSpan().ContainsAnyExceptInRange(lowInclusive: '0', highInclusive: '9')
            && int.TryParse(
                s: text,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out count
            );
    }
}
