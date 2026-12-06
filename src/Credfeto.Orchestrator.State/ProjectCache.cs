using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.State;

// lib/workflow-board's disk-persisted Workflow project cache, <SESSION_BASE_DIR>/project-cache.json: load_project_cache
// reads it back and save_project_cache writes it. The load answers with the project id, the Status field id and the
// option ids it would leave in its globals; the save gives the bytes jq -n writes. Anything the tool cannot be sure to
// read or write as bash would is refused, and bash does it.
public static class ProjectCache
{
    private const string FILE_NAME = "project-cache.json";

    private const char NEWLINE = '\n';
    private const char TAB = '\t';
    private const char NUL = '\0';
    private const char REPLACEMENT = '�';

    // (( now_unix - cached_at <= PROJECT_CACHE_TTL )) takes a longer number as more than bash's 64 bits hold, and jq
    // prints a longer integer differently
    private const int LONGEST_SAFE_NUMBER = 15;

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    private static readonly byte[] ByteOrderMark = [0xEF, 0xBB, 0xBF];

    // project_cache_file_path
    public static string FilePath(string sessionDirectory)
    {
        return sessionDirectory + "/" + FILE_NAME;
    }

    // load_project_cache: on a hit (0) "<project id>\n<status field id>\n" and then "<option name>\t<option id>\n" for
    // each option in the file's order; on a miss (1) nothing
    public static async ValueTask<StateResult> LoadAsync(
        string sessionDirectory,
        string repository,
        string cacheVersion,
        string ttl,
        string now,
        CancellationToken cancellationToken
    )
    {
        long nowSeconds = PlainNumber(value: now, name: "--" + StateCommandParser.Now);
        long ttlSeconds = PlainNumber(value: ttl, name: "--" + StateCommandParser.Ttl);
        string path = FilePath(sessionDirectory);

        // [ -f "${cache_file}" ] || return 1
        if (!StateFile.IsRegularFile(path))
        {
            return Miss();
        }

        byte[] content = await StateFile.ReadAsync(path: path, cancellationToken: cancellationToken);
        StateText.RefuseNul(content: content, path: path);

        // cached_json=$(cat "${cache_file}"); [ -n "${cached_json}" ] || return 1
        ReadOnlySpan<byte> json = StateText.CommandSubstitution(content);

        if (json.IsEmpty)
        {
            return Miss();
        }

        return Answer(
            root: ParseObject(json: json, path: path),
            repository: repository,
            cacheVersion: cacheVersion,
            ttlSeconds: ttlSeconds,
            nowSeconds: nowSeconds
        );
    }

    // load_project_cache's checks of the stamp, the repository, the cache version and the age, in its order
    private static bool IsFresh(JqValue root, string repository, string cacheVersion, long ttlSeconds, long nowSeconds)
    {
        // [[ "${cached_at}" =~ ^[0-9]+$ ]] || return 1
        string cachedAt = Field(root: root, name: "cached_at", numberAllowed: true);

        if (cachedAt.Any(character => character > '\u007f'))
        {
            throw new StateRefusedException(
                "cached_at holds a non-ASCII character, which bash matches by the locale's rules"
            );
        }

        if (!StateText.IsDigits(cachedAt.AsSpan()))
        {
            return false;
        }

        long cachedSeconds = PlainNumber(value: cachedAt, name: "cached_at");

        // [ "${cached_repo}" = "${REPO_FULL}" ] || return 1
        if (!StringComparer.Ordinal.Equals(x: Field(root: root, name: "repo", numberAllowed: false), y: repository))
        {
            return false;
        }

        if (
            !StringComparer.Ordinal.Equals(
                x: Field(root: root, name: "cache_version", numberAllowed: false),
                y: cacheVersion
            )
        )
        {
            return false;
        }

        // (( now_unix - cached_at <= PROJECT_CACHE_TTL )) || return 1
        return nowSeconds - cachedSeconds <= ttlSeconds;
    }

    // load_project_cache's checks after the read, in its order
    private static StateResult Answer(
        JqValue root,
        string repository,
        string cacheVersion,
        long ttlSeconds,
        long nowSeconds
    )
    {
        if (
            !IsFresh(
                root: root,
                repository: repository,
                cacheVersion: cacheVersion,
                ttlSeconds: ttlSeconds,
                nowSeconds: nowSeconds
            )
        )
        {
            return Miss();
        }

        string projectId = Field(root: root, name: "project_id", numberAllowed: false);

        if (projectId.Length == 0)
        {
            return Miss();
        }

        string statusFieldId = Field(root: root, name: "status_field_id", numberAllowed: false);

        if (statusFieldId.Length == 0)
        {
            return Miss();
        }

        StringBuilder answer = new();
        answer.Append(projectId).Append(NEWLINE).Append(statusFieldId).Append(NEWLINE);

        foreach ((string name, string id) in Options(root))
        {
            answer.Append(name).Append(TAB).Append(id).Append(NEWLINE);
        }

        return new(Output: Encoding.UTF8.GetBytes(answer.ToString()), ExitCode: StateQueries.Answered);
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

    private static JqValue ParseObject(ReadOnlySpan<byte> json, string path)
    {
        if (json.StartsWith(ByteOrderMark))
        {
            throw new StateRefusedException(path + " starts with a byte order mark");
        }

        JqValue root;

        try
        {
            root = JqParser.Parse(Decode(bytes: json, what: path));
        }
        catch (JqException exception)
        {
            throw new StateRefusedException(
                message: path + " is not one JSON text: " + exception.Message,
                innerException: exception
            );
        }

        if (root.Kind != JqKind.DICTIONARY)
        {
            throw new StateRefusedException(path + " does not hold a JSON object");
        }

        return root;
    }

    // jq -r '.<name> // empty', its trailing newlines dropped by $(...): a missing, null or false field is empty, and a
    // string is its text; a number (where allowed) prints as jq prints it. Anything else, or text bash would not hold
    // as jq printed it, is refused.
    private static string Field(JqValue root, string name, bool numberAllowed)
    {
        JqValue? value = Property(root: root, name: name);

        if (value is null || !value.IsTruthy)
        {
            return string.Empty;
        }

        if (value.Kind == JqKind.NUMBER && numberAllowed)
        {
            return value.Text;
        }

        if (value.Kind != JqKind.TEXT)
        {
            throw new StateRefusedException($"{name} is a {value.TypeName()}, not a string");
        }

        RefuseUnsafeText(text: value.Text, what: name, tabAllowed: true);

        return value.Text;
    }

    // _wf_assoc_from_json's .option_ids // {} | to_entries[] lines, read back with IFS=$'\t' read -r name id: only an
    // object of string ids whose names and ids hold no tab or newline is answered
    private static IEnumerable<(string Name, string Id)> Options(JqValue root)
    {
        JqValue? options = Property(root: root, name: "option_ids");

        if (options is null || !options.IsTruthy)
        {
            return [];
        }

        if (options.Kind != JqKind.DICTIONARY)
        {
            throw new StateRefusedException($"option_ids is a {options.TypeName()}, not an object");
        }

        List<(string Name, string Id)> entries = [];

        foreach (JqProperty option in options.Properties)
        {
            if (option.Name.Length == 0)
            {
                throw new StateRefusedException("option_ids has an empty name, which read takes the id for");
            }

            if (option.Value.Kind != JqKind.TEXT)
            {
                throw new StateRefusedException($"option {option.Name} is a {option.Value.TypeName()}, not a string");
            }

            RefuseUnsafeText(text: option.Name, what: "an option name", tabAllowed: false);
            RefuseUnsafeText(text: option.Value.Text, what: "an option id", tabAllowed: false);
            entries.Add((option.Name, option.Value.Text));
        }

        return entries;
    }

    private static JqValue? Property(JqValue root, string name)
    {
        return root
            .Properties.Where(property => StringComparer.Ordinal.Equals(x: property.Name, y: name))
            .Select(property => property.Value)
            .FirstOrDefault();
    }

    // A NUL is dropped by bash, a newline splits the lines read back (and $(...) drops trailing ones), a tab splits a
    // read, and U+FFFD or a lone surrogate is a character jq does not print as it was given
    private static void RefuseUnsafeText(string text, string what, bool tabAllowed)
    {
        for (int index = 0; index < text.Length; index++)
        {
            if (IsUnsafe(text: text, index: index, tabAllowed: tabAllowed))
            {
                throw new StateRefusedException(what + " holds a character bash would not keep as jq prints it");
            }
        }
    }

    private static bool IsUnsafe(string text, int index, bool tabAllowed)
    {
        char character = text[index];

        if (character is NUL or NEWLINE or REPLACEMENT)
        {
            return true;
        }

        if (character == TAB)
        {
            return !tabAllowed;
        }

        if (char.IsHighSurrogate(character))
        {
            return index + 1 == text.Length || !char.IsLowSurrogate(text[index + 1]);
        }

        return char.IsLowSurrogate(character) && (index == 0 || !char.IsHighSurrogate(text[index - 1]));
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

    private static long PlainNumber(string value, string name)
    {
        return IsPlainNumber(value)
            ? long.Parse(s: value, style: NumberStyles.None, provider: CultureInfo.InvariantCulture)
            : throw new StateRefusedException($"{name} is not a plain number bash reads as decimal");
    }

    // Digits only, without a leading zero bash would read as octal, and short enough for 64 bits
    private static bool IsPlainNumber(string value)
    {
        return StateText.IsDigits(value.AsSpan())
            && value.Length <= LONGEST_SAFE_NUMBER
            && (value.Length == 1 || value[0] != '0');
    }

    private static StateResult Miss()
    {
        return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: StateQueries.NotFound);
    }
}
