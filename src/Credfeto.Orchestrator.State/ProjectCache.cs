using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.State;

// lib/workflow-board's disk-persisted Workflow project cache, <SESSION_BASE_DIR>/project-cache.json: load_project_cache
// reads it back and save_project_cache writes it. The load answers every file with what the function (bash 5.3, jq
// 1.8.2) would leave in its globals and return; the save gives the bytes jq -n writes, and refuses what it cannot be
// sure to write as bash would, so bash writes it.
//
// The load follows the function step by step: a test that the path is a regular file (following links), a command
// substitution of cat over it (a file cat cannot read is a miss), a test that it is not empty, then one jq -r run for
// each of cached_at, repo, cache_version, project_id and status_field_id ('.<field> // empty'), each checked in its
// turn ([[ =~ ^[0-9]+$ ]], [ = ] against REPO_FULL and PROJECT_CACHE_VERSION, the (( )) age check, [ -n ]), and
// the read loop (_wf_assoc_from_json before slice 85) over the lines of
// '.option_ids // {} | to_entries[] | "\(.key)\t\(.value)"'.
// jq's input is the file's text as $(cat) left it (NUL bytes dropped, the trailing newlines cut), read as jq reads
// stdin (JqFileInput: a byte order mark skipped, every JSON text in turn, a parse error part-way keeping the output of
// the texts before it); each program runs once a text (JqRun), and what it prints is cut by $(...) again (NUL bytes
// dropped, trailing newlines cut). jq prints only valid UTF-8, so [[ =~ ]], [ = ] and read work on it alike in every
// locale: a cached_at that is not all ASCII digits never passes (( )), even where [0-9] takes other digits.
public static class ProjectCache
{
    private const string FILE_NAME = "project-cache.json";

    private const char NEWLINE = '\n';
    private const char TAB = '\t';
    private const char NUL = '\0';
    private const char BACKSLASH = '\\';

    private const int OCTAL = 8;
    private const int DECIMAL = 10;

    // save_project_cache's --cached-at: longer numbers are refused, as jq prints a longer integer differently
    private const int LONGEST_SAFE_NUMBER = 15;

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    // project_cache_file_path
    public static string FilePath(string sessionDirectory)
    {
        return sessionDirectory + "/" + FILE_NAME;
    }

    // load_project_cache, given the clock (date +%s) and PROJECT_CACHE_TTL as bash's arithmetic evaluated them. On a
    // hit (0) it prints an empty line, then the project id and the Status field id, each on a line with every
    // backslash doubled and every newline written \n (printf %b gives them back), then for each line of the options
    // jq printed that read assigns (a name that is not empty), in jq's order and repeats included, the name on a line
    // and the id on the next (neither holds a newline or a NUL, the name no tab). On a miss (1) it prints nothing.
    // The warnings are bash's: a NUL byte a command substitution dropped, and (( )) failing on a cached_at with an 8
    // or a 9 after a leading 0.
    public static async ValueTask<StateResult> LoadAsync(
        string sessionDirectory,
        string repository,
        string cacheVersion,
        long ttl,
        long now,
        CancellationToken cancellationToken
    )
    {
        string path = FilePath(sessionDirectory);

        // [ -f "${cache_file}" ] || return 1
        if (!StateFile.IsRegularFile(path))
        {
            return Miss(warnings: []);
        }

        cancellationToken.ThrowIfCancellationRequested();

        // The command substitution of cat over the file (a file cat cannot read is a miss), then the test that
        // it gave text
        byte[] content = StateFile.ReadAsCat(path: path, failed: out bool failed);
        byte[] json = StateText.CommandSubstitutionDroppingNul(content: content, droppedNul: out bool droppedNul);
        List<string> warnings = droppedNul ? [IgnoredNul(path)] : [];

        if (failed || json.Length == 0)
        {
            return Miss(warnings);
        }

        ProjectCacheQuery query = new(Repository: repository, CacheVersion: cacheVersion, Ttl: ttl, Now: now);

        return await JqDeepThread.RunAsync(() =>
            Answer(texts: JqFileInput.Read(json), query: query, warnings: warnings)
        );
    }

    // load_project_cache's checks after the read, in its order
    private static StateResult Answer(JqInput texts, ProjectCacheQuery query, List<string> warnings)
    {
        if (!IsFresh(texts: texts, query: query, warnings: warnings))
        {
            return Miss(warnings);
        }

        // project_id=$(... jq -r '.project_id // empty'); [ -n "${project_id}" ] || return 1, and the Status field's
        string projectId = Field(texts: texts, name: "project_id", warnings: warnings);

        if (projectId.Length == 0)
        {
            return Miss(warnings);
        }

        string statusFieldId = Field(texts: texts, name: "status_field_id", warnings: warnings);

        if (statusFieldId.Length == 0)
        {
            return Miss(warnings);
        }

        StringBuilder answer = new();
        answer.Append(NEWLINE);
        AppendEscaped(builder: answer, text: projectId);
        AppendEscaped(builder: answer, text: statusFieldId);

        foreach ((string name, string id) in Options(texts))
        {
            answer.Append(name).Append(NEWLINE).Append(id).Append(NEWLINE);
        }

        return new(
            Output: Encoding.UTF8.GetBytes(answer.ToString()),
            ExitCode: StateQueries.Answered,
            Warning: Warning(warnings)
        );
    }

    // The checks of the stamp, the repository, the cache version and the age, in the function's order
    private static bool IsFresh(JqInput texts, ProjectCacheQuery query, List<string> warnings)
    {
        // cached_at=$(... jq -r '.cached_at // empty'); [[ "${cached_at}" =~ ^[0-9]+$ ]] || return 1
        string cachedAt = Field(texts: texts, name: "cached_at", warnings: warnings);

        if (cachedAt.Length == 0 || !IsAsciiDigits(cachedAt))
        {
            return false;
        }

        // [ "${cached_repo}" = "${REPO_FULL}" ] || return 1, and the same for the cache version
        string repository = Field(texts: texts, name: "repo", warnings: warnings);

        if (!StringComparer.Ordinal.Equals(x: repository, y: query.Repository))
        {
            return false;
        }

        string version = Field(texts: texts, name: "cache_version", warnings: warnings);

        if (!StringComparer.Ordinal.Equals(x: version, y: query.CacheVersion))
        {
            return false;
        }

        // (( now_unix - cached_at <= PROJECT_CACHE_TTL )) || return 1
        if (!TryBashInteger(digits: cachedAt, value: out long cachedSeconds))
        {
            warnings.Add($"((: {cachedAt}: value too great for base (error token is \"{cachedAt}\")");

            return false;
        }

        return unchecked(query.Now - cachedSeconds) <= query.Ttl;
    }

    // x=$(printf '%s' "${cached_json}" | jq -r '.<name> // empty' 2>/dev/null): what jq printed over every text, its
    // NUL bytes dropped (bash warns) and its trailing newlines cut
    private static string Field(JqInput texts, string name, List<string> warnings)
    {
        JqRunResult run = JqRun.EachText(texts: texts, program: (input, output) =>
        {
            JqValue value = JqOps.Field(value: input, name: name);

            if (value.IsTruthy)
            {
                output.Add(JqRun.Raw(value));
            }
        });

        string printed = run.Output;

        if (printed.Contains(NUL, StringComparison.Ordinal))
        {
            warnings.Add($"warning: ignored a NUL byte in what jq printed for .{name}, as bash's $(...) does");
            printed = WithoutNul(printed);
        }

        return printed.TrimEnd(NEWLINE);
    }

    // The pre-slice-85 read loop: each line jq printed for .option_ids // {} | to_entries[] (an object's keys, or an
    // array's indexes, with each value as \(.value) gives it), read by IFS=$'\t' read -r name id: NUL bytes dropped,
    // the tabs at the start skipped, the name up to the next tab, the tabs after it skipped, and the id the rest
    // without the tabs at its end; a line whose name is empty is skipped
    private static List<(string Name, string Id)> Options(JqInput texts)
    {
        JqRunResult run = JqRun.EachText(texts: texts, program: OptionLines);
        List<(string Name, string Id)> options = [];
        string printed = WithoutNul(run.Output);
        int start = 0;

        while (start < printed.Length)
        {
            int length = printed.AsSpan(start).IndexOf(NEWLINE);

            if (length < 0)
            {
                // read fails on a last line with no newline, so the loop does not take it (jq ends each with one)
                break;
            }

            string line = printed.Substring(startIndex: start, length: length);
            start += length + 1;
            string fields = line.TrimStart(TAB);
            int tab = fields.IndexOf(TAB, StringComparison.Ordinal);

            if (fields.Length == 0)
            {
                continue;
            }

            options.Add(
                tab < 0 ? (fields, string.Empty) : (fields[..tab], fields[(tab + 1)..].TrimStart(TAB).TrimEnd(TAB))
            );
        }

        return options;
    }

    // jq -r '.option_ids // {} | to_entries[] | "\(.key)\t\(.value)"' over one text
    private static void OptionLines(JqValue input, ICollection<string> output)
    {
        JqValue options = JqOps.Field(value: input, name: "option_ids");

        if (!options.IsTruthy)
        {
            return;
        }

        switch (options.Kind)
        {
            case JqKind.DICTIONARY:
                foreach (JqProperty option in options.Properties)
                {
                    output.Add(option.Name + TAB + JqFormatter.Raw(option.Value) + NEWLINE);
                }

                return;
            case JqKind.ARRAY:
                for (int index = 0; index < options.Items.Count; index++)
                {
                    string key = index.ToString(CultureInfo.InvariantCulture);
                    output.Add(key + TAB + JqFormatter.Raw(options.Items[index]) + NEWLINE);
                }

                return;
            default:
                throw new JqException($"{options.TypeName()} has no keys");
        }
    }

    // A line of the answer: the text with each backslash doubled and each newline written \n
    private static void AppendEscaped(StringBuilder builder, string text)
    {
        foreach (char character in text)
        {
            _ = character switch
            {
                BACKSLASH => builder.Append(BACKSLASH).Append(BACKSLASH),
                NEWLINE => builder.Append(BACKSLASH).Append('n'),
                _ => builder.Append(character),
            };
        }

        builder.Append(NEWLINE);
    }

    private static bool IsAsciiDigits(string text)
    {
        return !text.AsSpan().ContainsAnyExceptInRange(lowInclusive: '0', highInclusive: '9');
    }

    // ASCII digits as bash's arithmetic reads them: octal after a leading 0, else decimal, wrapping modulo 2^64; false
    // for an 8 or a 9 in an octal number ("value too great for base")
    private static bool TryBashInteger(string digits, out long value)
    {
        int radix = digits.Length > 1 && digits[0] == '0' ? OCTAL : DECIMAL;
        ulong result = 0;
        value = 0;

        foreach (char character in digits)
        {
            int digit = character - '0';

            if (digit >= radix)
            {
                return false;
            }

            result = unchecked(result * (ulong)radix + (ulong)digit);
        }

        value = unchecked((long)result);

        return true;
    }

    private static string WithoutNul(string text)
    {
        return text.Replace(oldValue: "\0", newValue: string.Empty, comparisonType: StringComparison.Ordinal);
    }

    private static string IgnoredNul(string path)
    {
        return "warning: ignored a NUL byte in " + path + ", as bash's command substitution does";
    }

    private static string? Warning(List<string> warnings)
    {
        return warnings.Count == 0
            ? null
            : string.Join(separator: NEWLINE + StateCommandRunner.WARNING_PREFIX, values: warnings);
    }

    private static StateResult Miss(List<string> warnings)
    {
        return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: StateQueries.NotFound, Warning: Warning(warnings));
    }

    // save_project_cache: what jq -n writes for the project, its Status field and its options, given on stdin as
    // "<name>\t<id>\n" lines in the order bash's array gives them (the order _wf_assoc_to_json adds them in)
    public static byte[] Content(
        string repository,
        string projectId,
        string statusFieldId,
        string optionLines,
        string cacheVersion,
        string cachedAt
    )
    {
        if (!IsPlainNumber(cachedAt))
        {
            throw new StateRefusedException("--cached-at is not a plain number");
        }

        JqValue document = JqValue.FromObject([
            new(Name: "repo", Value: JqValue.FromString(repository)),
            new(Name: "project_id", Value: JqValue.FromString(projectId)),
            new(Name: "status_field_id", Value: JqValue.FromString(statusFieldId)),
            new(Name: "option_ids", Value: JqValue.FromObject(OptionProperties(optionLines))),
            new(Name: "cache_version", Value: JqValue.FromString(cacheVersion)),
            new(Name: "cached_at", Value: JqValue.FromNumberLiteral(cachedAt)),
        ]);

        return Encoding.UTF8.GetBytes(JqFormatter.ToIndentedJson(document) + NEWLINE);
    }

    // The option lines on stdin: strict UTF-8, each "<name>\t<id>\n" with a name and no further tab, each name once
    public static string DecodeOptionLines(ReadOnlySpan<byte> input)
    {
        return Decode(bytes: input, what: "the option lines on stdin");
    }

    private static List<JqProperty> OptionProperties(string optionLines)
    {
        List<JqProperty> properties = [];
        HashSet<string> names = [with(StringComparer.Ordinal)];

        if (optionLines.Length == 0)
        {
            return properties;
        }

        if (optionLines[^1] != NEWLINE)
        {
            throw new StateRefusedException("the option lines on stdin do not end with a newline");
        }

        foreach (string line in optionLines[..^1].Split(NEWLINE))
        {
            int tab = line.IndexOf(TAB, StringComparison.Ordinal);

            if (tab <= 0 || line.AsSpan(tab + 1).Contains(TAB))
            {
                throw new StateRefusedException("an option line is not \"<name>\\t<id>\"");
            }

            string name = line[..tab];

            if (!names.Add(name))
            {
                throw new StateRefusedException("an option name is given twice");
            }

            properties.Add(new(Name: name, Value: JqValue.FromString(line[(tab + 1)..])));
        }

        return properties;
    }

    private static string Decode(ReadOnlySpan<byte> bytes, string what)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new StateRefusedException(message: what + " is not UTF-8", innerException: exception);
        }
    }

    // Digits only, without a leading zero bash would read as octal, and short enough for 64 bits
    private static bool IsPlainNumber(string value)
    {
        return StateText.IsDigits(value.AsSpan())
            && value.Length <= LONGEST_SAFE_NUMBER
            && (value.Length == 1 || value[0] != '0');
    }
}
