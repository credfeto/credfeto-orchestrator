using System;
using System.Collections.Generic;
using System.Linq;

namespace Credfeto.Orchestrator.Config;

// config disk-space [--work <WORK>] [--home <HOME>]
// config env
// config required-tools [--path <PATH>] [--home <HOME>]
// config validate --config-dir <dir> --uid <uid> [--owner <owner>] [--missing <setting>]... [--gh-proxy]
public static class ConfigCommandParser
{
    public const string Verb = "config";

    public const string DiskSpace = "disk-space";

    public const string Env = "env";

    public const string RequiredTools = "required-tools";

    public const string Validate = "validate";

    private const string PATH = "--path";

    private const string HOME = "--home";

    private const string WORK = "--work";

    private const string CONFIG_DIRECTORY = "--config-dir";

    private const string UID = "--uid";

    private const string OWNER = "--owner";

    private const string MISSING = "--missing";

    private const string GH_PROXY = "--gh-proxy";

    // Every query; the tool's --capabilities lists them
    public static IReadOnlyList<string> Names { get; } = [DiskSpace, Env, RequiredTools, Validate];

    public static bool IsVerb(IReadOnlyList<string> args)
    {
        return args.Count > 0 && StringComparer.Ordinal.Equals(x: args[0], y: Verb);
    }

    public static bool TryParse(IReadOnlyList<string> args, out string error)
    {
        return Parse(args: args, error: out error) is not null;
    }

    public static ConfigCommand? Parse(IReadOnlyList<string> args, out string error)
    {
        if (args.Count < 2 || !IsVerb(args))
        {
            error = $"expected: {Verb} {DiskSpace}|{Env}|{RequiredTools}|{Validate}";

            return null;
        }

        return args[1] switch
        {
            DiskSpace => ParseDiskSpace(args: args, error: out error),
            Env => ParseEnv(args: args, error: out error),
            RequiredTools => ParseRequiredTools(args: args, error: out error),
            Validate => ParseValidate(args: args, error: out error),
            _ => Fail($"unknown {Verb} query: {args[1]}", error: out error),
        };
    }

    private static ConfigCommand? ParseDiskSpace(IReadOnlyList<string> args, out string error)
    {
        if (!TryParseValues(args: args, first: WORK, second: HOME, values: out string?[] values, error: out error))
        {
            return null;
        }

        return new(Query: DiskSpace) { Work = values[0] ?? string.Empty, Home = values[1] ?? string.Empty };
    }

    private static ConfigCommand? ParseEnv(IReadOnlyList<string> args, out string error)
    {
        if (args.Count != 2)
        {
            return Fail($"expected: {Verb} {Env}, and nothing else", error: out error);
        }

        error = string.Empty;

        return new(Query: Env);
    }

    private static ConfigCommand? ParseRequiredTools(IReadOnlyList<string> args, out string error)
    {
        if (!TryParseValues(args: args, first: PATH, second: HOME, values: out string?[] values, error: out error))
        {
            return null;
        }

        return new(Query: RequiredTools) { Path = values[0], Home = values[1] };
    }

    // A query's "<option> <value>" pairs after the first two words: first and second, each at most once and either
    // allowed an empty value; values holds them in that order, null for one not given
    private static bool TryParseValues(
        IReadOnlyList<string> args,
        string first,
        string second,
        out string?[] values,
        out string error
    )
    {
        values = new string?[2];

        for (int index = 2; index < args.Count; index += 2)
        {
            if (index + 1 >= args.Count)
            {
                error = $"{args[index]} needs a value";

                return false;
            }

            int slot = Slot(name: args[index], first: first, second: second);

            if (slot < 0 || values[slot] is not null)
            {
                error = $"unexpected argument: {args[index]}";

                return false;
            }

            values[slot] = args[index + 1];
        }

        error = string.Empty;

        return true;
    }

    private static int Slot(string name, string first, string second)
    {
        if (StringComparer.Ordinal.Equals(x: name, y: first))
        {
            return 0;
        }

        return StringComparer.Ordinal.Equals(x: name, y: second) ? 1 : -1;
    }

    private static ConfigCommand? ParseValidate(IReadOnlyList<string> args, out string error)
    {
        ValidateOptions options = new();

        int index = 2;

        while (index < args.Count)
        {
            string name = args[index];

            if (StringComparer.Ordinal.Equals(x: name, y: GH_PROXY) && !options.GhProxy)
            {
                options.GhProxy = true;
                index++;

                continue;
            }

            if (index + 1 >= args.Count)
            {
                return Fail($"{name} needs a value", error: out error);
            }

            if (!options.Take(name: name, value: args[index + 1], error: out error))
            {
                return null;
            }

            index += 2;
        }

        if (options.ConfigDirectory is null || options.Uid is null)
        {
            return Fail($"{Verb} {Validate} needs {CONFIG_DIRECTORY} and {UID}", error: out error);
        }

        error = string.Empty;

        return new(Query: Validate)
        {
            ConfigDirectory = options.ConfigDirectory,
            Uid = options.Uid,
            Owner = options.Owner,
            Missing = options.Missing,
            GhProxy = options.GhProxy,
        };
    }

    private static ConfigCommand? Fail(string message, out string error)
    {
        error = message;

        return null;
    }

    private sealed class ValidateOptions
    {
        public string? ConfigDirectory { get; private set; }

        public string? Uid { get; private set; }

        public string? Owner { get; private set; }

        public bool GhProxy { get; set; }

        public List<string> Missing { get; } = [];

        public bool Take(string name, string value, out string error)
        {
            error = string.Empty;

            switch (name)
            {
                case CONFIG_DIRECTORY when this.ConfigDirectory is null:
                    this.ConfigDirectory = value;

                    return true;
                case UID when this.Uid is null && IsDigits(value):
                    this.Uid = value;

                    return true;
                case OWNER when this.Owner is null && value.Length != 0:
                    this.Owner = value;

                    return true;
                case MISSING
                    when IsSetting(value) && !this.Missing.Exists(m => StringComparer.Ordinal.Equals(x: m, y: value)):
                    this.Missing.Add(value);

                    return true;
                default:
                    error = $"unexpected argument: {name} {value}";

                    return false;
            }
        }

        private static bool IsDigits(string value)
        {
            return value.Length != 0 && value.All(c => c is >= '0' and <= '9');
        }

        private static bool IsSetting(string value)
        {
            return ConfigValidation.Settings.Any(setting => StringComparer.Ordinal.Equals(x: setting, y: value));
        }
    }
}
