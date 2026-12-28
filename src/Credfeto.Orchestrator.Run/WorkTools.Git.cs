using System;
using System.Collections.Generic;
using System.Linq;

namespace Credfeto.Orchestrator.Run;

// How WorkTools runs the tool's git commands and git itself (slice 127 of 128 of #252): as lib/git's _git_tool_did and
// _git_tool_answers, and force_push_keeps_remote_commits' git calls, their errors hidden
public sealed partial class WorkTools
{
    private const int NOT_FOUND = 127;

    public bool ResetOriginRemote(WorkContext context)
    {
        string url = "git@github.com:" + context.Owner + "/" + Name(context) + ".git";

        return this.GitWrite(
            context: context,
            arguments: ["reset-origin-remote", "--repo", context.CheckoutDirectory, "--url", url],
            what: "the origin remote's reset"
        );
    }

    public bool FetchPrune(WorkContext context)
    {
        return this.GitWrite(
            context: context,
            arguments: ["fetch-prune", "--repo", context.CheckoutDirectory],
            what: "the fetch"
        );
    }

    public bool CheckoutBranch(WorkContext context, string directory, string branch, bool quiet)
    {
        List<string> arguments = ["checkout-branch", "--repo", directory, "--branch", branch];

        if (quiet)
        {
            arguments.Add("--hide-errors");
        }

        return this.GitWrite(context: context, arguments: arguments, what: "the checkout");
    }

    public bool RebaseOntoOriginMain(WorkContext context)
    {
        return this.GitWrite(
            context: context,
            arguments:
            [
                "rebase-onto",
                "--repo",
                context.CheckoutDirectory,
                "--upstream",
                "origin/main",
                "--abort-on-failure",
            ],
            what: "the rebase"
        );
    }

    public bool Clone(WorkContext context, string url, string directory)
    {
        return this.GitWrite(
            context: context,
            arguments: ["clone", "--repo", directory, "--url", url],
            what: "the clone"
        );
    }

    public bool CheckoutTrackingBranch(WorkContext context, string branch)
    {
        return this.GitWrite(
            context: context,
            arguments:
            [
                "checkout-tracking-branch",
                "--repo",
                context.CheckoutDirectory,
                "--branch",
                branch,
                "--fallback",
                "main",
            ],
            what: "the tracking checkout"
        );
    }

    public bool PullFastForward(WorkContext context, string directory)
    {
        return this.GitWrite(context: context, arguments: ["pull-ff-only", "--repo", directory], what: "the pull");
    }

    public bool StashPush(WorkContext context, string message)
    {
        return this.GitWrite(
            context: context,
            arguments: ["stash-push", "--repo", context.CheckoutDirectory, "--message", message],
            what: "the stash"
        );
    }

    public bool DropStash(WorkContext context, string reference)
    {
        return this.GitWrite(
            context: context,
            arguments: ["stash-drop", "--repo", context.CheckoutDirectory, "--ref", reference],
            what: "the stash's drop"
        );
    }

    public bool PushWithLease(WorkContext context)
    {
        return this.GitWrite(
            context: context,
            arguments: ["push-with-lease", "--repo", context.CheckoutDirectory],
            what: "the push"
        );
    }

    public WorkGitAnswer? GitRead(WorkContext context, IReadOnlyList<string> arguments, bool quiet)
    {
        IReadOnlyList<string> words =
        [
            context.Command,
            "git",
            arguments[0],
            "--repo",
            context.CheckoutDirectory,
            .. arguments.Skip(1),
        ];
        ChildOutput output = quiet
            ? ChildProcess.ReadQuietly(
                path: Bytes(context.Command),
                arguments: Words(words),
                environment: ProcessEnvironment.ReadOwn(),
                blockedSignals: 0
            )
            : ChildProcess.Read(
                path: Bytes(context.Command),
                arguments: Words(words),
                environment: ProcessEnvironment.ReadOwn(),
                blockedSignals: 0
            );
        int status = Status(output);

        if (Array.IndexOf(array: GitAnswers, value: status) >= 0)
        {
            return new WorkGitAnswer(Status: status, Output: Text(output.Output.Span));
        }

        if (!quiet)
        {
            this.Warn(
                context.Command
                    + " git "
                    + arguments[0]
                    + " gave no answer (exit "
                    + Number(status)
                    + "); treating it as unreadable"
            );
        }

        return null;
    }

    public string? RemoteHeads(WorkContext context, string branch)
    {
        ChildOutput? output = Git(
            arguments: ["-C", context.CheckoutDirectory, "ls-remote", "--heads", "origin", "refs/heads/" + branch]
        );

        return output is { Started: true, Status: 0 } listed ? Text(listed.Output.Span) : null;
    }

    public bool FetchBranch(WorkContext context, string branch)
    {
        ChildOutput? output = Git(
            arguments:
            [
                "-C",
                context.CheckoutDirectory,
                "fetch",
                "--quiet",
                "origin",
                "+refs/heads/" + branch + ":refs/remotes/origin/" + branch,
            ]
        );

        return output is { Started: true, Status: 0 };
    }

    public IReadOnlyList<string> HeldCommits(WorkContext context, string branch)
    {
        string reference = "refs/heads/" + branch;
        ChildOutput? head = Git(arguments: ["-C", context.CheckoutDirectory, "rev-parse", reference]);
        ChildOutput? log = Git(
            arguments: ["-C", context.CheckoutDirectory, "reflog", "show", "--format=%H", reference, "--"]
        );
        List<string> held = [];
        HashSet<string> seen = [with(StringComparer.Ordinal)];

        held.AddRange(Lines(head));
        held.AddRange(Lines(log).Where(seen.Add));

        return held;
    }

    public bool IsAncestor(WorkContext context, string ancestor, string commit)
    {
        ChildOutput? output = Git(
            arguments: ["-C", context.CheckoutDirectory, "merge-base", "--is-ancestor", ancestor, commit]
        );

        return output is { Started: true, Status: 0 };
    }

    private static IEnumerable<string> Lines(ChildOutput? output)
    {
        string text = output is { Started: true } ran ? Text(ran.Output.Span) : string.Empty;

        return text.Length == 0 ? [] : text.Split('\n');
    }

    // git with its stderr thrown away and stdin /dev/null, as bash's 2> /dev/null calls ran it; null when git is not on
    // the PATH
    private static ChildOutput? Git(IReadOnlyList<string> arguments)
    {
        byte[]? git = FindOnPath("git");

        return git is null
            ? null
            : ChildProcess.ReadQuietly(
                path: git,
                arguments: Words(["git", .. arguments]),
                environment: ProcessEnvironment.ReadOwn(),
                blockedSignals: 0
            );
    }

    // _git_tool_did: whether git succeeded; a status that is not git's answer warns that the write was not done
    private bool GitWrite(WorkContext context, IReadOnlyList<string> arguments, string what)
    {
        int status = ChildProcess.RunFromNull(
            path: Bytes(context.Command),
            arguments: Words([context.Command, "git", .. arguments]),
            environment: ProcessEnvironment.ReadOwn(),
            blockedSignals: 0
        );

        if (Array.IndexOf(array: GitAnswers, value: status) < 0)
        {
            this.Warn(
                context.Command
                    + " git "
                    + arguments[0]
                    + " failed (exit "
                    + Number(status)
                    + "); "
                    + what
                    + " not done"
            );
        }

        return status == 0;
    }

    private static string Name(WorkContext context)
    {
        int slash = context.Repository.IndexOf('/', StringComparison.Ordinal);

        return slash < 0 ? context.Repository : context.Repository[(slash + 1)..];
    }

    // The status bash gave the command: 127 for one that could not be started
    private static int Status(ChildOutput output)
    {
        return output.Started ? output.Status : NOT_FOUND;
    }
}
