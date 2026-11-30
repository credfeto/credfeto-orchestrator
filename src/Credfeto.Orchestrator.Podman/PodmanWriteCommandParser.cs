using System;
using System.Collections.Generic;
using System.Linq;

namespace Credfeto.Orchestrator.Podman;

// podman remove-container --name <name> [--hide-output] [--dry-run]
// Options come in any order, each at most once; --name is required and may be empty, as the lib/podman function's
// argument may be
public static class PodmanWriteCommandParser
{
    public const string Verb = "podman";

    private const string NAME = "--name";
    private const string HIDE_OUTPUT = "--hide-output";
    private const string DRY_RUN = "--dry-run";

    private const string WRITES = "remove-container";

    // Every write name Parse accepts; the tool's --capabilities lists them (Names)
    private static readonly IReadOnlyDictionary<string, PodmanWrite> ByName = new Dictionary<string, PodmanWrite>(
        StringComparer.Ordinal
    )
    {
        ["remove-container"] = PodmanWrite.REMOVE_CONTAINER,
    };

    public static IReadOnlyList<string> Names { get; } = [.. ByName.Keys.Order(StringComparer.Ordinal)];

    // Whether the arguments name one of the writes, rather than one of the read-only podman queries
    public static bool IsWrite(IReadOnlyList<string> args)
    {
        return args.Count > 1 && StringComparer.Ordinal.Equals(x: args[0], y: Verb) && ByName.ContainsKey(args[1]);
    }

    public static PodmanWriteCommand? Parse(IReadOnlyList<string> args, out string error)
    {
        if (!IsWrite(args))
        {
            error = $"expected: podman <write> [options], the write one of {WRITES}";

            return null;
        }

        PodmanWrite write = ByName[args[1]];
        Dictionary<string, string>? options = ParseOptions(args: args, error: out error);

        if (options is null)
        {
            return null;
        }

        if (!options.TryGetValue(key: NAME, value: out string? name))
        {
            error = $"podman {args[1]} needs {NAME}";

            return null;
        }

        return new(
            Write: write,
            Name: name,
            HideOutput: options.ContainsKey(HIDE_OUTPUT),
            DryRun: options.ContainsKey(DRY_RUN)
        );
    }

    private static Dictionary<string, string>? ParseOptions(IReadOnlyList<string> args, out string error)
    {
        Dictionary<string, string> options = [with(StringComparer.Ordinal)];
        int index = 2;

        while (index < args.Count)
        {
            string option = args[index];
            bool isFlag =
                StringComparer.Ordinal.Equals(x: option, y: HIDE_OUTPUT)
                || StringComparer.Ordinal.Equals(x: option, y: DRY_RUN);

            if (!isFlag && !StringComparer.Ordinal.Equals(x: option, y: NAME))
            {
                error = $"unknown option '{option}'";

                return null;
            }

            if (options.ContainsKey(option))
            {
                error = $"{option} given twice";

                return null;
            }

            if (isFlag)
            {
                options[option] = string.Empty;
                index++;

                continue;
            }

            if (index + 1 >= args.Count)
            {
                error = $"{option} needs a value";

                return null;
            }

            options[option] = args[index + 1];
            index += 2;
        }

        error = string.Empty;

        return options;
    }
}
