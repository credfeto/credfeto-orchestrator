using System;
using System.Globalization;
using System.Text;

namespace Credfeto.Orchestrator.Podman;

// Answers a session-outcome text query over the message on stdin, which lib/podman sends as a here-string, so it
// ends with the one newline the here-string adds, as bash answers it in the caller's locale (SessionTextLocale: any
// byte with LC_CTYPE C, any message in C.UTF-8, en_US.UTF-8 and en_GB.UTF-8, bytes glibc cannot decode included). The
// heuristics answer with exit 0 (true) or 1 (false); the marker read prints CLEAN, FINDINGS or nothing with exit 0.
// Refused: input without that newline or holding a NUL (bash cannot hold one), a locale SessionTextLocales does not
// know, a byte of 0x80 or more in another en_XX locale, a pattern or marker that is not printable ASCII or that
// EreParser refuses, a bracket range other than a-z, 0-9 or 1-9 tested against a character that is not ASCII, a
// negated pattern that matches an empty string or a lone space, and, in a UTF-8 locale, a text to match that holds
// one of the 33 characters whose upper case has another UTF-8 length (U+017F, U+0131 ...: EreProgram), on which
// glibc's case-blind matching misses matches in a way the tool does not reproduce. rate-limit-resume prints the resume
// time handle_claude_is_error worked out for a Claude 429 message and a newline, exit 0, or nothing with exit 1 where
// parse_reset_time found no reset time (RateLimitResume), reading TZDIR from the environment as date did; it refuses
// a --now or --buffer that is not a whole number, a zone file that is not a regular file, and what RateLimitResume
// refuses, and runs only on Linux.
public static class ClaudeTextQueries
{
    private const string TIME_ZONE_DIRECTORY = "TZDIR";

    public static PodmanResult Answer(PodmanTextCommand command, ReadOnlySpan<byte> input)
    {
        return Answer(command: command, input: input, environment: Environment.GetEnvironmentVariable);
    }

    // environment reads the tool's environment variables: only TZDIR, for rate-limit-resume
    public static PodmanResult Answer(
        PodmanTextCommand command,
        ReadOnlySpan<byte> input,
        Func<string, string?> environment
    )
    {
        SessionTextLocale locale = Locale(command);
        ReadOnlySpan<byte> text = Message(input: input, locale: locale);

        return command.Query switch
        {
            PodmanTextQuery.RATE_LIMIT_RESUME => RateLimit(
                command: command,
                text: text,
                locale: locale,
                directory: environment(TIME_ZONE_DIRECTORY)
            ),
            PodmanTextQuery.TOOL_DENIED_QUIT => Status(
                SessionTextHeuristics.ToolDeniedQuit(
                    text: text,
                    mention: command.Option(PodmanTextCommandParser.MENTION),
                    giveUp: command.Option(PodmanTextCommandParser.GIVE_UP),
                    workaround: command.Option(PodmanTextCommandParser.WORKAROUND),
                    negated: command.Option(PodmanTextCommandParser.NEGATED),
                    locale: locale
                )
            ),
            PodmanTextQuery.REVIEW_RESULT_MARKER => new(
                ExitCode: 0,
                Output: Encoding.ASCII.GetBytes(
                    SessionTextHeuristics.ReviewResultMarker(
                        text: text,
                        cleanMarker: Marker(command: command, name: PodmanTextCommandParser.CLEAN_MARKER),
                        findingsMarker: Marker(command: command, name: PodmanTextCommandParser.FINDINGS_MARKER),
                        locale: locale
                    )
                )
            ),
            PodmanTextQuery.CLEAN_REVIEW => Status(
                SessionTextHeuristics.CleanReview(text: text, patterns: Patterns(command), locale: locale)
            ),
            _ => Status(
                SessionTextHeuristics.Matches(
                    text: text,
                    pattern: command.Option(PodmanTextCommandParser.PATTERN),
                    locale: locale
                )
            ),
        };
    }

    private static PodmanResult RateLimit(
        PodmanTextCommand command,
        ReadOnlySpan<byte> text,
        SessionTextLocale locale,
        string? directory
    )
    {
        long now = WholeNumber(command: command, name: PodmanTextCommandParser.NOW);
        long buffer = WholeNumber(command: command, name: PodmanTextCommandParser.BUFFER);

        if (!OperatingSystem.IsLinux())
        {
            throw new PodmanRefusedException(
                "the resume time is worked out with glibc's time zone rules, only on Linux"
            );
        }

        long? resume = RateLimitResume.Answer(
            text: text,
            locale: locale,
            now: now,
            buffer: buffer,
            directory: directory
        );

        return resume is { } time
            ? new(ExitCode: 0, Output: Encoding.ASCII.GetBytes(time.ToString(CultureInfo.InvariantCulture) + "\n"))
            : new(ExitCode: 1, Output: ReadOnlyMemory<byte>.Empty);
    }

    // An option holding a whole number as bash prints one: an optional minus sign and ASCII digits, within 64 bits
    private static long WholeNumber(PodmanTextCommand command, string name)
    {
        string value = command.Option(name);
        ReadOnlySpan<char> digits = value.Length > 0 && value[0] == '-' ? value.AsSpan(1) : value.AsSpan();

        return
            !digits.IsEmpty
            && !digits.ContainsAnyExceptInRange(lowInclusive: '0', highInclusive: '9')
            && long.TryParse(
                s: value,
                style: NumberStyles.AllowLeadingSign,
                provider: CultureInfo.InvariantCulture,
                result: out long number
            )
            ? number
            : throw new PodmanRefusedException($"--{name} is not a whole number");
    }

    private static SessionTextLocale Locale(PodmanTextCommand command)
    {
        return SessionTextLocales.From(
            ctype: command.Option(PodmanTextCommandParser.CTYPE),
            collate: command.Option(PodmanTextCommandParser.COLLATE)
        ) ?? throw new PodmanRefusedException("the locale is not one whose matching the tool knows");
    }

    private static ReadOnlySpan<byte> Message(ReadOnlySpan<byte> input, SessionTextLocale locale)
    {
        if (input.IsEmpty || input[^1] != (byte)'\n')
        {
            throw new PodmanRefusedException("stdin does not end with the newline a here-string adds");
        }

        ReadOnlySpan<byte> text = input[..^1];

        if (text.Contains((byte)0))
        {
            throw new PodmanRefusedException("the message holds a NUL byte, which a bash variable cannot");
        }

        if (
            locale == SessionTextLocale.ASCII
            && text.IndexOfAnyExceptInRange(lowInclusive: (byte)0, highInclusive: (byte)0x7F) >= 0
        )
        {
            throw new PodmanRefusedException(
                "the message is not ASCII, and in this locale its matching depends on locale data the tool lacks"
            );
        }

        return text;
    }

    private static SessionTextPatterns Patterns(PodmanTextCommand command)
    {
        return new(
            CleanMarker: Marker(command: command, name: PodmanTextCommandParser.CLEAN_MARKER),
            FindingsMarker: Marker(command: command, name: PodmanTextCommandParser.FINDINGS_MARKER),
            Clean: command.Option(PodmanTextCommandParser.CLEAN),
            Findings: command.Option(PodmanTextCommandParser.FINDINGS),
            Negated: command.Option(PodmanTextCommandParser.NEGATED)
        );
    }

    private static string Marker(PodmanTextCommand command, string name)
    {
        string marker = command.Option(name);

        return marker.AsSpan().ContainsAnyExceptInRange(lowInclusive: ' ', highInclusive: '~')
            ? throw new PodmanRefusedException("a review result marker is not printable ASCII")
            : marker;
    }

    private static PodmanResult Status(bool answer)
    {
        return new(ExitCode: answer ? 0 : 1, Output: ReadOnlyMemory<byte>.Empty);
    }
}
