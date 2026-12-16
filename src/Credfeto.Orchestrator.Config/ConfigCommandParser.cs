using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Config;

// config env
public static class ConfigCommandParser
{
    public const string Verb = "config";

    private const string ENV = "env";

    // Every query; the tool's --capabilities lists them
    public static IReadOnlyList<string> Names { get; } = [ENV];

    public static bool IsVerb(IReadOnlyList<string> args)
    {
        return args.Count > 0 && StringComparer.Ordinal.Equals(x: args[0], y: Verb);
    }

    public static bool TryParse(IReadOnlyList<string> args, out string error)
    {
        if (args.Count == 2 && IsVerb(args) && StringComparer.Ordinal.Equals(x: args[1], y: ENV))
        {
            error = string.Empty;

            return true;
        }

        error = $"expected: {Verb} {ENV}, and nothing else";

        return false;
    }
}
