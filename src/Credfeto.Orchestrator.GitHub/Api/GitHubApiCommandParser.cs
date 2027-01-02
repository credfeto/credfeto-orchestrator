using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace Credfeto.Orchestrator.GitHub.Api;

// github-api: the GitHub calls oneshot made with gh, in the argument shapes it gave them, and the board calls, each one
// a typed call the tool makes through the cfwf MCP server (GitHubApiCommandRunner):
//   github-api pr|issue view <number> --repo <owner/repo> --json <fields> [--jq <program>]
//   github-api pr|issue edit <number> --repo <owner/repo> --add-label <label> | --remove-label <label>
//   github-api pr|issue comment <number> --repo <owner/repo> --body <text>
//   github-api pr merge <number> --repo <owner/repo> --auto --merge --match-head-commit <sha>
//   github-api issue list --repo <owner/repo> --state open --search <title> --limit <count> --json <fields>
//   github-api issue create --repo <owner/repo> --title <title> [--label <label>]... [--priority <p>] --body <text>
//   github-api label create <name> --repo <owner/repo> --color <colour> --description <text>
//   github-api repo view <owner/repo> --json <field> [--jq <program>]
//   github-api repo edit <owner/repo> --enable-projects
//   github-api invitation accept <id> --owner <owner>
//   github-api board projects --repo <owner/repo>
//   github-api board create --repo <owner/repo>
//   github-api board invite --repo <owner/repo> --login <login>
//   github-api board add --repo <owner/repo> --pr|--issue <number>
//   github-api board set --repo <owner/repo> --pr|--issue <number> --status <state>
public static class GitHubApiCommandParser
{
    public const string Verb = "github-api";

    private const string REPO = "--repo";
    private const string JSON = "--json";
    private const string JQ = "--jq";
    private const string BODY = "--body";
    private const string LABEL = "--label";
    private const string PR = "--pr";
    private const string ISSUE = "--issue";

    private static readonly string[] RepeatedOptions = [LABEL];

    // Every call shape, as "<noun> <verb>", the tool's --capabilities lists them
    public static IReadOnlyList<string> Names { get; } =
    [
        "board add",
        "board create",
        "board invite",
        "board projects",
        "board set",
        "invitation accept",
        "issue comment",
        "issue create",
        "issue edit",
        "issue list",
        "issue view",
        "label create",
        "pr comment",
        "pr edit",
        "pr merge",
        "pr view",
        "repo edit",
        "repo view",
    ];

    public static bool IsVerb(IReadOnlyList<string> args)
    {
        return args.Count > 0 && StringComparer.Ordinal.Equals(x: args[0], y: Verb);
    }

    public static GitHubApiCommand? Parse(IReadOnlyList<string> args, out string error)
    {
        if (args.Count < 3 || !IsVerb(args))
        {
            error = "expected: github-api <noun> <verb> [arguments]";

            return null;
        }

        Shape? shape = FindShape(noun: args[1], verb: args[2]);

        if (shape is null)
        {
            error = $"unknown github-api call '{args[1]} {args[2]}'";

            return null;
        }

        Parsed? parsed = ParseOptions(args: args, shape: shape, error: out error);

        return parsed is null ? null : Complete(shape: shape, parsed: parsed, error: out error);
    }

    private static Shape? FindShape(string noun, string verb)
    {
        return Shapes
            .Where(entry => IsShape(entry: entry, noun: noun, verb: verb))
            .Select(static entry => entry.Shape)
            .FirstOrDefault();
    }

    private static bool IsShape((string Noun, string Verb, Shape Shape) entry, string noun, string verb)
    {
        return StringComparer.Ordinal.Equals(x: entry.Noun, y: noun)
            && StringComparer.Ordinal.Equals(x: entry.Verb, y: verb);
    }

    private static readonly IReadOnlyList<(string Noun, string Verb, Shape Shape)> Shapes =
    [
        .. new[] { "pr", "issue" }.SelectMany(static noun =>
            new (string Noun, string Verb, Shape Shape)[]
            {
                (noun, "view", new(GitHubApiOperation.VIEW, Start: 3, Positional: true, [REPO, JSON, JQ])),
                (
                    noun,
                    "edit",
                    new(
                        GitHubApiOperation.LABEL_ADD,
                        Start: 3,
                        Positional: true,
                        [REPO, "--add-label", "--remove-label"]
                    )
                ),
                (noun, "comment", new(GitHubApiOperation.COMMENT, Start: 3, Positional: true, [REPO, BODY])),
            }
        ),
        (
            "pr",
            "merge",
            new(
                GitHubApiOperation.MERGE,
                Start: 3,
                Positional: true,
                [REPO, "--auto", "--merge", "--match-head-commit"]
            )
        ),
        (
            "issue",
            "list",
            new(
                GitHubApiOperation.ISSUE_LIST,
                Start: 3,
                Positional: false,
                [REPO, "--state", "--search", "--limit", JSON]
            )
        ),
        (
            "issue",
            "create",
            new(
                GitHubApiOperation.ISSUE_CREATE,
                Start: 3,
                Positional: false,
                [REPO, "--title", LABEL, "--priority", BODY]
            )
        ),
        (
            "label",
            "create",
            new(GitHubApiOperation.LABEL_CREATE, Start: 3, Positional: true, [REPO, "--color", "--description"])
        ),
        ("repo", "view", new(GitHubApiOperation.REPOSITORY_VIEW, Start: 3, Positional: true, [JSON, JQ])),
        ("repo", "edit", new(GitHubApiOperation.REPOSITORY_EDIT, Start: 3, Positional: true, ["--enable-projects"])),
        ("invitation", "accept", new(GitHubApiOperation.INVITATION_ACCEPT, Start: 3, Positional: true, ["--owner"])),
        ("board", "projects", new(GitHubApiOperation.BOARD_PROJECTS, Start: 3, Positional: false, [REPO])),
        ("board", "create", new(GitHubApiOperation.BOARD_CREATE, Start: 3, Positional: false, [REPO])),
        ("board", "invite", new(GitHubApiOperation.BOARD_INVITE, Start: 3, Positional: false, [REPO, "--login"])),
        ("board", "add", new(GitHubApiOperation.BOARD_ADD, Start: 3, Positional: false, [REPO, PR, ISSUE])),
        ("board", "set", new(GitHubApiOperation.BOARD_SET, Start: 3, Positional: false, [REPO, PR, ISSUE, "--status"])),
    ];

    private static readonly string[] Flags = ["--auto", "--merge", "--enable-projects"];

    private static Parsed? ParseOptions(IReadOnlyList<string> args, Shape shape, out string error)
    {
        Parsed parsed = new(args[1]);
        int index = shape.Start;

        while (index < args.Count)
        {
            string arg = args[index];
            ++index;

            bool known = shape.Options.Contains(value: arg, comparer: StringComparer.Ordinal);

            if (known && Flags.Contains(value: arg, comparer: StringComparer.Ordinal))
            {
                parsed.Flags.Add(arg);

                continue;
            }

            if (known)
            {
                if (index >= args.Count)
                {
                    error = $"{arg} needs a value";

                    return null;
                }

                parsed.Add(option: arg, value: args[index]);
                ++index;

                continue;
            }

            if (!shape.Positional || parsed.Positional is not null || arg.Length == 0 || arg[0] == '-')
            {
                error = $"unexpected argument '{arg}'";

                return null;
            }

            parsed.Positional = arg;
        }

        error = string.Empty;

        return parsed;
    }

    private static GitHubApiCommand? Complete(Shape shape, Parsed parsed, out string error)
    {
        GitHubApiCommand? command = shape.Operation switch
        {
            GitHubApiOperation.VIEW => View(parsed),
            GitHubApiOperation.LABEL_ADD => LabelEdit(parsed),
            GitHubApiOperation.COMMENT => Comment(parsed),
            GitHubApiOperation.MERGE => Merge(parsed),
            GitHubApiOperation.ISSUE_LIST => IssueList(parsed),
            GitHubApiOperation.ISSUE_CREATE => IssueCreate(parsed),
            GitHubApiOperation.LABEL_CREATE => LabelCreate(parsed),
            GitHubApiOperation.REPOSITORY_VIEW => RepositoryView(parsed),
            GitHubApiOperation.REPOSITORY_EDIT => RepositoryEdit(parsed),
            GitHubApiOperation.INVITATION_ACCEPT => InvitationAccept(parsed),
            GitHubApiOperation.BOARD_PROJECTS or GitHubApiOperation.BOARD_CREATE => Board(parsed, shape.Operation),
            GitHubApiOperation.BOARD_INVITE => BoardInvite(parsed),
            _ => BoardItem(parsed: parsed, operation: shape.Operation),
        };

        error = command is null ? "missing or conflicting arguments for github-api " + parsed.Noun : string.Empty;

        return command;
    }

    private static GitHubApiCommand? View(Parsed parsed)
    {
        return Item(parsed) is { } item && parsed.One(JSON) is { Length: > 0 } fields
            ? item with
            {
                Operation = GitHubApiOperation.VIEW,
                Fields = fields,
                Jq = parsed.One(JQ) ?? string.Empty,
            }
            : null;
    }

    private static GitHubApiCommand? LabelEdit(Parsed parsed)
    {
        string? add = parsed.One("--add-label");
        string? remove = parsed.One("--remove-label");

        if (Item(parsed) is not { } item || add is null == remove is null)
        {
            return null;
        }

        return item with
        {
            Operation = add is null ? GitHubApiOperation.LABEL_REMOVE : GitHubApiOperation.LABEL_ADD,
            Text = add ?? remove ?? string.Empty,
        };
    }

    private static GitHubApiCommand? Comment(Parsed parsed)
    {
        return Item(parsed) is { } item && parsed.One(BODY) is { } body
            ? item with
            {
                Operation = GitHubApiOperation.COMMENT,
                Body = body,
            }
            : null;
    }

    private static GitHubApiCommand? Merge(Parsed parsed)
    {
        bool flags = parsed.Flags.Contains("--auto") && parsed.Flags.Contains("--merge");

        return flags && Item(parsed) is { } item && parsed.One("--match-head-commit") is { Length: > 0 } head
            ? item with
            {
                Operation = GitHubApiOperation.MERGE,
                Head = head,
            }
            : null;
    }

    // The pr or issue the call names: its number and repository
    private static GitHubApiCommand? Item(Parsed parsed)
    {
        return parsed.Positional is { } number && IsNumber(number) && parsed.One(REPO) is { Length: > 0 } repository
            ? new(GitHubApiOperation.VIEW)
            {
                PullRequest = StringComparer.Ordinal.Equals(x: parsed.Noun, y: "pr"),
                Number = number,
                Repository = repository,
            }
            : null;
    }

    private static GitHubApiCommand? IssueList(Parsed parsed)
    {
        bool open = StringComparer.Ordinal.Equals(x: parsed.One("--state"), y: "open");

        return
            open
            && parsed.One(REPO) is { Length: > 0 } repository
            && parsed.One("--search") is { Length: > 0 } search
            && int.TryParse(
                s: parsed.One("--limit"),
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out int limit
            )
            && limit is > 0 and <= 100
            && parsed.One(JSON) is { Length: > 0 } fields
            ? new(GitHubApiOperation.ISSUE_LIST)
            {
                Repository = repository,
                Text = search,
                Limit = limit,
                Fields = fields,
            }
            : null;
    }

    private static GitHubApiCommand? IssueCreate(Parsed parsed)
    {
        return
            parsed.One(REPO) is { Length: > 0 } repository
            && parsed.One("--title") is { Length: > 0 } title
            && parsed.One(BODY) is { } body
            ? new(GitHubApiOperation.ISSUE_CREATE)
            {
                Repository = repository,
                Text = title,
                Body = body,
                Labels = parsed.All(LABEL),
                Priority = parsed.One("--priority") ?? string.Empty,
            }
            : null;
    }

    private static GitHubApiCommand? LabelCreate(Parsed parsed)
    {
        return
            parsed.Positional is { Length: > 0 } name
            && parsed.One(REPO) is { Length: > 0 } repository
            && parsed.One("--color") is { Length: > 0 } color
            && parsed.One("--description") is { } description
            ? new(GitHubApiOperation.LABEL_CREATE)
            {
                Repository = repository,
                Text = name,
                Color = color,
                Description = description,
            }
            : null;
    }

    private static GitHubApiCommand? RepositoryView(Parsed parsed)
    {
        return parsed.Positional is { Length: > 0 } repository && parsed.One(JSON) is { Length: > 0 } fields
            ? new(GitHubApiOperation.REPOSITORY_VIEW)
            {
                Repository = repository,
                Fields = fields,
                Jq = parsed.One(JQ) ?? string.Empty,
            }
            : null;
    }

    private static GitHubApiCommand? RepositoryEdit(Parsed parsed)
    {
        return parsed.Positional is { Length: > 0 } repository && parsed.Flags.Contains("--enable-projects")
            ? new(GitHubApiOperation.REPOSITORY_EDIT) { Repository = repository }
            : null;
    }

    private static GitHubApiCommand? InvitationAccept(Parsed parsed)
    {
        return parsed.Positional is { } id && IsNumber(id) && parsed.One("--owner") is { Length: > 0 } owner
            ? new(GitHubApiOperation.INVITATION_ACCEPT) { Number = id, Owner = owner }
            : null;
    }

    private static GitHubApiCommand? Board(Parsed parsed, GitHubApiOperation operation)
    {
        return parsed.One(REPO) is { Length: > 0 } repository ? new(operation) { Repository = repository } : null;
    }

    private static GitHubApiCommand? BoardInvite(Parsed parsed)
    {
        return parsed.One(REPO) is { Length: > 0 } repository && parsed.One("--login") is { Length: > 0 } login
            ? new(GitHubApiOperation.BOARD_INVITE) { Repository = repository, Login = login }
            : null;
    }

    // board add and board set: the item is exactly one of --pr or --issue; set also needs the state's name
    private static GitHubApiCommand? BoardItem(Parsed parsed, GitHubApiOperation operation)
    {
        string? pullRequest = parsed.One(PR);
        string? issue = parsed.One(ISSUE);
        string? number = pullRequest ?? issue;
        string? status = parsed.One("--status");
        bool set = operation == GitHubApiOperation.BOARD_SET;

        bool valid =
            parsed.One(REPO) is { Length: > 0 }
            && pullRequest is null != issue is null
            && number is not null
            && IsNumber(number)
            && (set ? status is { Length: > 0 } : status is null);

        return valid
            ? new(operation)
            {
                Repository = parsed.One(REPO) ?? string.Empty,
                PullRequest = pullRequest is not null,
                Number = number ?? string.Empty,
                Text = status ?? string.Empty,
            }
            : null;
    }

    private static bool IsNumber(string text)
    {
        return text.Length is > 0 and < 20 && text.All(char.IsAsciiDigit);
    }

    // A call shape: where its options start, whether it takes one positional argument and the options it takes
    [DebuggerDisplay("{Operation}")]
    private sealed record Shape(
        GitHubApiOperation Operation,
        int Start,
        bool Positional,
        IReadOnlyList<string> Options
    );

    // What the arguments held: the noun, each option's values in order, the flags given and the positional argument
    [DebuggerDisplay("{Noun}")]
    private sealed class Parsed
    {
        public Parsed(string noun)
        {
            this.Noun = noun;
        }

        public string Noun { get; }

        public string? Positional { get; set; }

        public List<(string Option, string Value)> Values { get; } = [];

        public HashSet<string> Flags { get; } = [with(StringComparer.Ordinal)];

        public void Add(string option, string value)
        {
            this.Values.Add((option, value));
        }

        // The option's value; null when it was not given, or given more than once where it cannot be repeated
        public string? One(string option)
        {
            IReadOnlyList<string> values = this.All(option);

            return
                values.Count == 1
                || values.Count > 1 && RepeatedOptions.Contains(value: option, comparer: StringComparer.Ordinal)
                ? values[^1]
                : null;
        }

        public IReadOnlyList<string> All(string option)
        {
            return
            [
                .. this.Values.Where(v => StringComparer.Ordinal.Equals(x: v.Option, y: option)).Select(v => v.Value),
            ];
        }
    }
}
