using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git;

// The process's umask, as Linux reports it in /proc/self/status ("Umask:" and four octal digits), without changing it;
// null when it cannot be read
public static class ProcessUmask
{
    private const string STATUS = "/proc/self/status";
    private const string FIELD = "Umask:";

    public static async ValueTask<int?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            string[] lines = await File.ReadAllLinesAsync(path: STATUS, cancellationToken: cancellationToken);

            return Parse(
                lines.FirstOrDefault(line => line.StartsWith(value: FIELD, comparisonType: StringComparison.Ordinal))
            );
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The octal digits after "Umask:" and any tabs or spaces, or null when the line is missing or holds anything else
    public static int? Parse(string? line)
    {
        if (line is null || !line.StartsWith(value: FIELD, comparisonType: StringComparison.Ordinal))
        {
            return null;
        }

        ReadOnlySpan<char> digits = line.AsSpan(FIELD.Length).Trim(" \t");

        if (digits.IsEmpty || digits.Length > 4)
        {
            return null;
        }

        int value = 0;

        foreach (char digit in digits)
        {
            if (digit is < '0' or > '7')
            {
                return null;
            }

            value = value * 8 + (digit - '0');
        }

        return value;
    }
}
