using System;
using System.Collections.Generic;
using System.Linq;

namespace Credfeto.Orchestrator.Podman;

// podman remove-container --name <name> [--hide-output] [--dry-run]
// podman pull-image --image <image> [--dry-run]
// podman prune-images [--dry-run]
// Options come in any order, each at most once; a write's one value option (--name, --image) is required and may be
// empty, as the lib/podman function's argument may be; an option the write does not take is unknown
public static class PodmanWriteCommandParser
{
    public const string Verb = "podman";

    private const string NAME = "--name";
    private const string IMAGE = "--image";
    private const string HIDE_OUTPUT = "--hide-output";
    private const string DRY_RUN = "--dry-run";

    private const string WRITES = "prune-images, pull-image or remove-container";

    // Every write name Parse accepts; the tool's --capabilities lists them (Names)
    private static readonly IReadOnlyDictionary<string, PodmanWrite> ByName = new Dictionary<string, PodmanWrite>(
        StringComparer.Ordinal
    )
    {
        ["remove-container"] = PodmanWrite.REMOVE_CONTAINER,
        ["pull-image"] = PodmanWrite.PULL_IMAGE,
        ["prune-images"] = PodmanWrite.PRUNE_IMAGES,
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
        string? valueOption = ValueOption(write);
        Dictionary<string, string>? options = ParseOptions(
            args: args,
            valueOption: valueOption,
            takesHideOutput: write == PodmanWrite.REMOVE_CONTAINER,
            error: out error
        );

        if (options is null)
        {
            return null;
        }

        string target = string.Empty;

        if (valueOption is not null)
        {
            if (!options.TryGetValue(key: valueOption, value: out string? value))
            {
                error = $"podman {args[1]} needs {valueOption}";

                return null;
            }

            target = value;
        }

        return new(
            Write: write,
            Target: target,
            HideOutput: options.ContainsKey(HIDE_OUTPUT),
            DryRun: options.ContainsKey(DRY_RUN)
        );
    }

    // The option naming what the write acts on, or null when it takes none
    private static string? ValueOption(PodmanWrite write)
    {
        return write switch
        {
            PodmanWrite.REMOVE_CONTAINER => NAME,
            PodmanWrite.PULL_IMAGE => IMAGE,
            PodmanWrite.PRUNE_IMAGES => null,
            _ => throw new ArgumentOutOfRangeException(paramName: nameof(write), actualValue: write, message: null),
        };
    }

    private static Dictionary<string, string>? ParseOptions(
        IReadOnlyList<string> args,
        string? valueOption,
        bool takesHideOutput,
        out string error
    )
    {
        Dictionary<string, string> options = [with(StringComparer.Ordinal)];
        int index = 2;

        while (index < args.Count)
        {
            string option = args[index];
            bool isFlag =
                takesHideOutput && StringComparer.Ordinal.Equals(x: option, y: HIDE_OUTPUT)
                || StringComparer.Ordinal.Equals(x: option, y: DRY_RUN);

            if (!isFlag && !StringComparer.Ordinal.Equals(x: option, y: valueOption))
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
