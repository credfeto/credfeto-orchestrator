using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discord;

// The arguments as jq reads the --arg values lib/discord hands it: an argument whose bytes are not UTF-8 reaches Main
// with U+FFFD in place of bad sequences, placed as the runtime places them, so its bytes are read again from the
// process's command line and replaced as jq replaces them (JqUtf8). Every other argument is used as Main got it
public static class DiscordArguments
{
    private const char REPLACEMENT = '\uFFFD';

    // Decodes bytes as UTF-8 with U+FFFD for each bad sequence, to check that the bytes read are the arguments Main
    // got. The runtime does not always put as many U+FFFD in an argument as this does (an encoded surrogate, for
    // one), so the check leaves every U+FFFD out
    private static readonly UTF8Encoding Lossy = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: false
    );

    // The options lib/discord hands jq as --argjson, which jq parses as JSON rather than taking as text
    private static readonly IReadOnlySet<string> NumberOptions = new HashSet<string>(StringComparer.Ordinal)
    {
        "--" + DiscordCommandParser.Color,
        "--" + DiscordCommandParser.Available,
        "--" + DiscordCommandParser.Minimum,
        "--" + DiscordCommandParser.Duration,
        "--" + DiscordCommandParser.Baseline,
        "--" + DiscordCommandParser.Behind,
        "--" + DiscordCommandParser.Attempts,
        "--" + DiscordTextCommandParser.MaxLength,
    };

    private static readonly IReadOnlySet<string> DigestOptions = new HashSet<string>(StringComparer.Ordinal)
    {
        "--" + DiscordCommandParser.Summary,
        "--" + DiscordCommandParser.Previous,
    };

    // The arguments with every one that was not UTF-8 replaced as jq replaces it. Refuses when the bytes cannot be
    // read, or are not the arguments Main got, and when an argument jq parses as JSON (an --argjson value) was not
    // UTF-8: jq replaces the bad bytes of each JSON string by itself, which the tool does not follow
    public static IReadOnlyList<string> AsJqReadsThem(
        IReadOnlyList<string> args,
        Func<IReadOnlyList<ReadOnlyMemory<byte>>?> rawArguments
    )
    {
        if (!args.Any(arg => arg.Contains(REPLACEMENT, StringComparison.Ordinal)))
        {
            return args;
        }

        IReadOnlyList<ReadOnlyMemory<byte>> raw = MatchingBytes(args: args, rawArguments: rawArguments);
        List<string> decoded = [.. args];

        for (int index = 0; index < args.Count; index++)
        {
            ReadOnlySpan<byte> bytes = raw[index].Span;

            if (JqUtf8.IsValid(bytes))
            {
                continue;
            }

            if (index > 0 && IsJson(args: args, option: args[index - 1]))
            {
                throw new DiscordRefusedException($"{args[index - 1]} is not UTF-8");
            }

            decoded[index] = JqUtf8.Decode(bytes);
        }

        return decoded;
    }

    // The bytes of each argument, the last args.Count arguments of the command line (before them come the program,
    // and dotnet's own arguments when it runs the tool's dll)
    private static IReadOnlyList<ReadOnlyMemory<byte>> MatchingBytes(
        IReadOnlyList<string> args,
        Func<IReadOnlyList<ReadOnlyMemory<byte>>?> rawArguments
    )
    {
        IReadOnlyList<ReadOnlyMemory<byte>>? commandLine = rawArguments();

        if (commandLine is null || commandLine.Count < args.Count)
        {
            throw new DiscordRefusedException("an argument is not UTF-8 and its bytes cannot be read");
        }

        IReadOnlyList<ReadOnlyMemory<byte>> raw = [.. commandLine.Skip(commandLine.Count - args.Count)];

        for (int index = 0; index < args.Count; index++)
        {
            string read = WithoutReplacements(Lossy.GetString(raw[index].Span));

            if (!StringComparer.Ordinal.Equals(x: read, y: WithoutReplacements(args[index])))
            {
                throw new DiscordRefusedException("an argument is not UTF-8 and its bytes cannot be read");
            }
        }

        return raw;
    }

    private static string WithoutReplacements(string text)
    {
        return text.Replace(oldValue: "\uFFFD", newValue: string.Empty, comparisonType: StringComparison.Ordinal);
    }

    private static bool IsJson(IReadOnlyList<string> args, string option)
    {
        if (NumberOptions.Contains(option))
        {
            return true;
        }

        return DigestOptions.Contains(option)
            && args.Count > 2
            && StringComparer.Ordinal.Equals(x: args[1], y: DiscordCommandParser.Payload)
            && StringComparer.Ordinal.Equals(x: args[2], y: "daily-digest");
    }
}
