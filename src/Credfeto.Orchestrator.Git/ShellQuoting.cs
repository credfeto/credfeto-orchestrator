using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;

namespace Credfeto.Orchestrator.Git;

// Quotes command-line words as a POSIX shell needs them, for the dry-run log: a word of only safe characters stays as
// it is, any other is put in single quotes, each single quote in it written as '\''
public static class ShellQuoting
{
    private static readonly SearchValues<char> Safe = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_@%+=:,./-"
    );

    public static string Quote(string word)
    {
        if (word.Length != 0 && !word.AsSpan().ContainsAnyExcept(Safe))
        {
            return word;
        }

        return "'" + word.Replace(oldValue: "'", newValue: @"'\''", comparisonType: StringComparison.Ordinal) + "'";
    }

    public static string Join(IEnumerable<string> words)
    {
        return string.Join(separator: ' ', values: words.Select(Quote));
    }
}
