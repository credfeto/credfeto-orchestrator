using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The functions bash exports to the commands it runs (BASH_FUNC_<name>%%=<body> in their environment), which a bash the
// run stands in for would run in place of a builtin or command of that name (slice 122 of ~128 of #252, shared since
// slice 123 of ~132)
internal static class ExportedFunctions
{
    // Bash's builtins (bash 5.3's compgen -b), in ordinal order
    private static readonly string[] Builtins =
    [
        ".",
        ":",
        "[",
        "alias",
        "bg",
        "bind",
        "break",
        "builtin",
        "caller",
        "cd",
        "command",
        "compgen",
        "complete",
        "compopt",
        "continue",
        "declare",
        "dirs",
        "disown",
        "echo",
        "enable",
        "eval",
        "exec",
        "exit",
        "export",
        "false",
        "fc",
        "fg",
        "getopts",
        "hash",
        "help",
        "history",
        "jobs",
        "kill",
        "let",
        "local",
        "logout",
        "mapfile",
        "popd",
        "printf",
        "pushd",
        "pwd",
        "read",
        "readarray",
        "readonly",
        "return",
        "set",
        "shift",
        "shopt",
        "source",
        "suspend",
        "test",
        "times",
        "trap",
        "true",
        "type",
        "typeset",
        "ulimit",
        "umask",
        "unalias",
        "unset",
        "wait",
    ];

    // Whether an environment entry is a function bash exported of a builtin's name, of one of the commands, or of the
    // tool's (command) when it is named without a "/"
    public static bool IsShadowing(ReadOnlySpan<byte> entry, ReadOnlySpan<byte> command, IReadOnlyList<string> commands)
    {
        int equals = entry.IndexOf((byte)'=');

        if (equals < 0 || !entry.StartsWith("BASH_FUNC_"u8) || !entry[..equals].EndsWith("%%"u8))
        {
            return false;
        }

        ReadOnlySpan<byte> name = entry["BASH_FUNC_".Length..(equals - "%%".Length)];
        bool tool = !name.IsEmpty && name.SequenceEqual(command) && !command.Contains((byte)'/');
        string text = Encoding.Latin1.GetString(name);

        return tool
            || commands.Contains(value: text, comparer: StringComparer.Ordinal)
            || Array.BinarySearch(array: Builtins, value: text, comparer: StringComparer.Ordinal) >= 0;
    }
}
