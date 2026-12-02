using System;
using System.Collections.Generic;
using System.Linq;

namespace Credfeto.Orchestrator.Podman;

// podman remove-container --name <name> [--hide-output] [--dry-run]
// podman pull-image --image <image> [--dry-run]
// podman prune-images [--dry-run]
// podman remove-secrets --name <name> [--name <name>...] [--dry-run]
// podman create-secret --name <name> [--dry-run]
// podman run-container --timeout <duration> --kill-after <duration> --logged-arguments <n> --status-file <file>
// [--dry-run] (PodmanRunCommandParser; the podman arguments come on stdin)
// Options come in any order, each at most once but for remove-secrets' --name, which it takes one or more times; a
// write's value option (--name, --image) is required and may be empty, as the lib/podman function's argument may be;
// an option the write does not take is unknown
public static class PodmanWriteCommandParser
{
    public const string Verb = "podman";

    private const string NAME = "--name";
    private const string IMAGE = "--image";
    private const string HIDE_OUTPUT = "--hide-output";
    private const string DRY_RUN = "--dry-run";

    private const string WRITES =
        "create-secret, prune-images, pull-image, remove-container, remove-secrets or run-container";

    // Every write name Parse accepts; the tool's --capabilities lists them (Names)
    private static readonly IReadOnlyDictionary<string, PodmanWrite> ByName = new Dictionary<string, PodmanWrite>(
        StringComparer.Ordinal
    )
    {
        ["remove-container"] = PodmanWrite.REMOVE_CONTAINER,
        ["pull-image"] = PodmanWrite.PULL_IMAGE,
        ["prune-images"] = PodmanWrite.PRUNE_IMAGES,
        ["remove-secrets"] = PodmanWrite.REMOVE_SECRETS,
        ["create-secret"] = PodmanWrite.CREATE_SECRET,
        ["run-container"] = PodmanWrite.RUN_CONTAINER,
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

        if (write == PodmanWrite.RUN_CONTAINER)
        {
            return PodmanRunCommandParser.Parse(args: args, error: out error);
        }

        string? valueOption = ValueOption(write);
        List<string> values = [];
        HashSet<string>? flags = ParseOptions(
            args: args,
            valueOption: valueOption,
            write: write,
            values: values,
            error: out error
        );

        if (flags is null)
        {
            return null;
        }

        if (valueOption is not null && values.Count == 0)
        {
            error = $"podman {args[1]} needs {valueOption}";

            return null;
        }

        bool many = write == PodmanWrite.REMOVE_SECRETS;

        PodmanWriteCommand command = new(
            Write: write,
            Target: many || values.Count == 0 ? string.Empty : values[0],
            HideOutput: flags.Contains(HIDE_OUTPUT),
            DryRun: flags.Contains(DRY_RUN)
        );

        return many ? command with { Names = values } : command;
    }

    // The option naming what the write acts on, or null when it takes none
    private static string? ValueOption(PodmanWrite write)
    {
        return write switch
        {
            PodmanWrite.REMOVE_CONTAINER or PodmanWrite.REMOVE_SECRETS or PodmanWrite.CREATE_SECRET => NAME,
            PodmanWrite.PULL_IMAGE => IMAGE,
            PodmanWrite.PRUNE_IMAGES or PodmanWrite.RUN_CONTAINER => null,
            _ => throw new ArgumentOutOfRangeException(paramName: nameof(write), actualValue: write, message: null),
        };
    }

    // The flags given; each value of the value option is added to values in order
    private static HashSet<string>? ParseOptions(
        IReadOnlyList<string> args,
        string? valueOption,
        PodmanWrite write,
        List<string> values,
        out string error
    )
    {
        HashSet<string> flags = [with(StringComparer.Ordinal)];
        bool takesHideOutput = write == PodmanWrite.REMOVE_CONTAINER;
        bool repeatsValue = write == PodmanWrite.REMOVE_SECRETS;
        int index = 2;

        while (index < args.Count)
        {
            string option = args[index];
            bool isFlag =
                takesHideOutput && StringComparer.Ordinal.Equals(x: option, y: HIDE_OUTPUT)
                || StringComparer.Ordinal.Equals(x: option, y: DRY_RUN);

            if (isFlag)
            {
                if (!flags.Add(option))
                {
                    error = $"{option} given twice";

                    return null;
                }

                index++;

                continue;
            }

            if (!StringComparer.Ordinal.Equals(x: option, y: valueOption))
            {
                error = $"unknown option '{option}'";

                return null;
            }

            if (values.Count != 0 && !repeatsValue)
            {
                error = $"{option} given twice";

                return null;
            }

            if (index + 1 >= args.Count)
            {
                error = $"{option} needs a value";

                return null;
            }

            values.Add(args[index + 1]);
            index += 2;
        }

        error = string.Empty;

        return flags;
    }
}
