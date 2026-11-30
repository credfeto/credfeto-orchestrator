using System;
using System.Collections.Generic;
using System.Linq;

namespace Credfeto.Orchestrator.Git;

// git reset-origin-remote --repo <dir> --url <url> [--dry-run]
// git fetch-prune --repo <dir> [--hide-errors] [--dry-run]
// git checkout-branch --repo <dir> --branch <branch> [--force] [--hide-errors] [--dry-run]
// git rebase-onto --repo <dir> --upstream <ref> [--abort-on-failure] [--dry-run]
// git checkout-tracking-branch --repo <dir> --branch <branch> --fallback <branch> [--dry-run]
// git push-with-lease --repo <dir> [--dry-run]
// git stash-push --repo <dir> --message <text> [--dry-run]
// git stash-drop --repo <dir> --ref <stash> [--dry-run]
// git clone --repo <dir> --url <url> [--dry-run]
// git pull-ff-only --repo <dir> [--dry-run]
// git clean-ignored --repo <dir> [--dry-run]
// git checkout-detached --repo <dir> --commit <commit> [--dry-run]
// git restore-checkout --repo <dir> --ref <ref> [--dry-run]
// Options come in any order, each at most once; every option with a value is required and may be empty, as the lib/git
// function's argument may be (the runner refuses an empty --repo)
public static class GitWriteCommandParser
{
    public const string Verb = "git";

    private const string REPO = "--repo";
    private const string URL = "--url";
    private const string BRANCH = "--branch";
    private const string UPSTREAM = "--upstream";
    private const string FALLBACK = "--fallback";
    private const string MESSAGE = "--message";
    private const string REF = "--ref";
    private const string COMMIT = "--commit";
    private const string FORCE = "--force";
    private const string HIDE_ERRORS = "--hide-errors";
    private const string ABORT_ON_FAILURE = "--abort-on-failure";
    private const string DRY_RUN = "--dry-run";

    private const string WRITES =
        "reset-origin-remote, fetch-prune, checkout-branch, rebase-onto, checkout-tracking-branch, push-with-lease, "
        + "stash-push, stash-drop, clone, pull-ff-only, clean-ignored, checkout-detached or restore-checkout";

    // Every write name Parse accepts; the tool's --capabilities lists them (Names)
    private static readonly IReadOnlyDictionary<string, GitWrite> ByName = new Dictionary<string, GitWrite>(
        StringComparer.Ordinal
    )
    {
        ["reset-origin-remote"] = GitWrite.RESET_ORIGIN_REMOTE,
        ["fetch-prune"] = GitWrite.FETCH_PRUNE,
        ["checkout-branch"] = GitWrite.CHECKOUT_BRANCH,
        ["rebase-onto"] = GitWrite.REBASE_ONTO,
        ["checkout-tracking-branch"] = GitWrite.CHECKOUT_TRACKING_BRANCH,
        ["push-with-lease"] = GitWrite.PUSH_WITH_LEASE,
        ["stash-push"] = GitWrite.STASH_PUSH,
        ["stash-drop"] = GitWrite.STASH_DROP,
        ["clone"] = GitWrite.CLONE,
        ["pull-ff-only"] = GitWrite.PULL_FAST_FORWARD,
        ["clean-ignored"] = GitWrite.CLEAN_IGNORED,
        ["checkout-detached"] = GitWrite.CHECKOUT_DETACHED,
        ["restore-checkout"] = GitWrite.RESTORE_CHECKOUT,
    };

    public static IReadOnlyList<string> Names { get; } = [.. ByName.Keys.Order(StringComparer.Ordinal)];

    // Whether the arguments name one of the writes, rather than one of the read-only git queries
    public static bool IsWrite(IReadOnlyList<string> args)
    {
        return args.Count > 1 && StringComparer.Ordinal.Equals(x: args[0], y: Verb) && ByName.ContainsKey(args[1]);
    }

    public static GitWriteCommand? Parse(IReadOnlyList<string> args, out string error)
    {
        if (!IsWrite(args))
        {
            error = $"expected: git <write> [options], the write one of {WRITES}";

            return null;
        }

        GitWrite write = ByName[args[1]];
        IReadOnlyList<string> required = ValueOptions(write);
        IReadOnlyList<string> flags = FlagOptions(write);
        Dictionary<string, string>? options = ParseOptions(
            args: args,
            values: required,
            flags: flags,
            error: out error
        );

        if (options is null)
        {
            return null;
        }

        string? missing = required.FirstOrDefault(option => !options.ContainsKey(option));

        if (missing is not null)
        {
            error = $"git {args[1]} needs {missing}";

            return null;
        }

        return Complete(write: write, options: options);
    }

    private static IReadOnlyList<string> ValueOptions(GitWrite write)
    {
        return write switch
        {
            GitWrite.RESET_ORIGIN_REMOTE or GitWrite.CLONE => [REPO, URL],
            GitWrite.CHECKOUT_BRANCH => [REPO, BRANCH],
            GitWrite.REBASE_ONTO => [REPO, UPSTREAM],
            GitWrite.CHECKOUT_TRACKING_BRANCH => [REPO, BRANCH, FALLBACK],
            GitWrite.STASH_PUSH => [REPO, MESSAGE],
            GitWrite.STASH_DROP or GitWrite.RESTORE_CHECKOUT => [REPO, REF],
            GitWrite.CHECKOUT_DETACHED => [REPO, COMMIT],
            _ => [REPO],
        };
    }

    private static IReadOnlyList<string> FlagOptions(GitWrite write)
    {
        return write switch
        {
            GitWrite.FETCH_PRUNE => [HIDE_ERRORS, DRY_RUN],
            GitWrite.CHECKOUT_BRANCH => [FORCE, HIDE_ERRORS, DRY_RUN],
            GitWrite.REBASE_ONTO => [ABORT_ON_FAILURE, DRY_RUN],
            _ => [DRY_RUN],
        };
    }

    private static Dictionary<string, string>? ParseOptions(
        IReadOnlyList<string> args,
        IReadOnlyList<string> values,
        IReadOnlyList<string> flags,
        out string error
    )
    {
        Dictionary<string, string> options = [with(StringComparer.Ordinal)];
        int index = 2;

        while (index < args.Count)
        {
            string option = args[index];
            bool isFlag = flags.Contains(value: option, comparer: StringComparer.Ordinal);

            if (!isFlag && !values.Contains(value: option, comparer: StringComparer.Ordinal))
            {
                error = $"unknown option '{option}'";

                return null;
            }

            if (options.ContainsKey(option))
            {
                error = $"{option} given twice";

                return null;
            }

            if (isFlag)
            {
                options[option] = string.Empty;
                index++;

                continue;
            }

            if (index + 1 >= args.Count)
            {
                error = $"{option} needs a value";

                return null;
            }

            options[option] = args[index + 1];
            index += 2;
        }

        error = string.Empty;

        return options;
    }

    private static GitWriteCommand Complete(GitWrite write, Dictionary<string, string> options)
    {
        GitWriteFlags flags = new(
            Force: options.ContainsKey(FORCE),
            HideErrors: options.ContainsKey(HIDE_ERRORS),
            AbortOnFailure: options.ContainsKey(ABORT_ON_FAILURE),
            DryRun: options.ContainsKey(DRY_RUN)
        );

        return new(
            Write: write,
            Repository: options[REPO],
            Name: options.GetValueOrDefault(key: BRANCH, defaultValue: string.Empty),
            Value: Value(write: write, options: options),
            Flags: flags
        );
    }

    private static string Value(GitWrite write, Dictionary<string, string> options)
    {
        return write switch
        {
            GitWrite.RESET_ORIGIN_REMOTE or GitWrite.CLONE => options[URL],
            GitWrite.REBASE_ONTO => options[UPSTREAM],
            GitWrite.CHECKOUT_TRACKING_BRANCH => options[FALLBACK],
            GitWrite.STASH_PUSH => options[MESSAGE],
            GitWrite.STASH_DROP or GitWrite.RESTORE_CHECKOUT => options[REF],
            GitWrite.CHECKOUT_DETACHED => options[COMMIT],
            _ => string.Empty,
        };
    }
}
