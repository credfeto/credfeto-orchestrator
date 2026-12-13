using System;
using System.Runtime.Versioning;
using System.Text;

namespace Credfeto.Orchestrator.State;

// The per-item state directories, whose bash is gone: ensure-item-dir takes ensure_item_state_dir's steps and
// link-pivot-dir link_pivot_pr_item_dir's, each step as its shell command or test does it (ShellSteps for mkdir -p and
// touch, ShellDirectorySteps for chmod, find, rmdir, ln -s and [ -L ], [ -d ] and [ -e ]), on the paths given as
// bytes, with ${D%/*} and ${I##*/} cut at the last slash as bash cuts them. What a step's failure does is what it did
// in the function: ensure-item-dir fails (StateStepFailedException, exit 1) when mkdir -p or either chmod fails, and
// link-pivot-dir, which always returns 0 as the function did, prints a word for each warning or info line bash showed.
[SupportedOSPlatform("linux")]
public static class StateShellDirectories
{
    // chmod 0700
    private const uint OWNER_ONLY = 0x1C0;

    private const byte SLASH = (byte)'/';
    private const byte DASH = (byte)'-';

    // The words link-pivot-dir prints, one a line, for the lines link_pivot_pr_item_dir showed
    public const string IssueDirectoryFailed = "issue-dir-failed";
    public const string ActivityFailed = "activity-failed";
    public const string Kept = "kept";
    public const string RemoveFailed = "remove-failed";
    public const string LinkFailed = "link-failed";

    public static StateResult Run(StateCommand command)
    {
        if (command.Query == StateQuery.ENSURE_ITEM_DIR)
        {
            byte[] directory = Bytes(command.Option(StateCommandParser.ItemDirectory));
            RefuseOptionWithoutSlash(path: directory, option: "--dir");

            string? failure = Ensure(directory);

            return failure is null
                ? new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: StateQueries.Answered)
                : throw new StateStepFailedException(failure);
        }

        string[] words = LinkPivot(
            issueDirectory: Bytes(command.Option(StateCommandParser.IssueDirectory)),
            pullRequestPath: Bytes(command.Option(StateCommandParser.PullRequestDirectory)),
            activity: Bytes(command.Option(StateCommandParser.Activity))
        );
        StringBuilder printed = new();

        foreach (string word in words)
        {
            printed.Append(word).Append('\n');
        }

        return new(Output: Encoding.ASCII.GetBytes(printed.ToString()), ExitCode: StateQueries.Answered);
    }

    // ensure_item_state_dir: mkdir -p of the directory and, only when that worked, chmod 0700 of ${dir%/*} and the
    // directory, both tried. Null when every step worked, else a line for each that failed.
    private static string? Ensure(byte[] directory)
    {
        return ShellSteps.MakeDirectoryParents(directory)
            ?? ShellDirectorySteps.ChangeMode(mode: OWNER_ONLY, operands: [Parent(directory), directory]);
    }

    // link_pivot_pr_item_dir's steps, giving the word for each line it showed: (1) the Issue's directory made as
    // ensure_item_state_dir makes it, or stop; (2) touch of the activity path; (3) a link at the PR's path, live or
    // dangling, is left; (4) a directory there that find takes as not empty is kept, an empty one removed (or stop
    // when rmdir fails), and anything else there left; (5) ln -s of ${issue_dir##*/} at the PR's path
    private static string[] LinkPivot(byte[] issueDirectory, byte[] pullRequestPath, byte[] activity)
    {
        RefuseUnreachable(issueDirectory: issueDirectory, pullRequestPath: pullRequestPath, activity: activity);

        if (Ensure(issueDirectory) is not null)
        {
            return [IssueDirectoryFailed];
        }

        string[] touched = ShellSteps.Touch(activity) is null ? [] : [ActivityFailed];

        if (ShellDirectorySteps.IsSymbolicLink(pullRequestPath))
        {
            return touched;
        }

        if (ShellDirectorySteps.IsDirectory(pullRequestPath))
        {
            if (ShellDirectorySteps.FindsAnything(pullRequestPath))
            {
                return [.. touched, Kept];
            }

            if (ShellDirectorySteps.RemoveDirectory(pullRequestPath) is not null)
            {
                return [.. touched, RemoveFailed];
            }
        }
        else if (ShellDirectorySteps.Exists(pullRequestPath))
        {
            return touched;
        }

        return ShellDirectorySteps.SymbolicLink(target: Name(issueDirectory), path: pullRequestPath) is null
            ? touched
            : [.. touched, LinkFailed];
    }

    // The arguments the lib never passes and the commands would take as options or expressions. Every path the lib
    // builds (transcript_dir_path, codegraph_index_dir_path) is ORCHESTRATOR_STATE_DIR, then a slash and more, so it
    // holds a slash, and the PR's path and the activity path start as the Issue's directory does: an Issue directory
    // with a leading dash fails at mkdir -p before any other is used, which the tool does too. Its last part is
    // Issue_ and the item's number, which ln -s would never read as an option.
    private static void RefuseUnreachable(byte[] issueDirectory, byte[] pullRequestPath, byte[] activity)
    {
        RefuseOptionWithoutSlash(path: issueDirectory, option: "--issue-dir");

        if (IsOption(issueDirectory))
        {
            return;
        }

        if (IsOption(pullRequestPath) || IsOption(activity))
        {
            throw new StateRefusedException(
                "--pr-dir or --activity starts with a dash, which the commands read as options, unlike --issue-dir"
            );
        }

        if (activity.AsSpan().SequenceEqual("-"u8))
        {
            throw new StateRefusedException("--activity '-', which touch takes as its standard output");
        }

        if (pullRequestPath.AsSpan().SequenceEqual("("u8) || pullRequestPath.AsSpan().SequenceEqual("!"u8))
        {
            throw new StateRefusedException(
                $"--pr-dir '{Encoding.UTF8.GetString(pullRequestPath)}', which find reads as an expression"
            );
        }

        if (IsOption(Name(issueDirectory)))
        {
            throw new StateRefusedException("--issue-dir's last part starts with a dash, which ln -s reads as options");
        }
    }

    // mkdir -p and chmod read a dash-led argument as options (--help and --version then print and succeed), and a
    // path the lib builds always holds a slash
    private static void RefuseOptionWithoutSlash(byte[] path, string option)
    {
        if (IsOption(path) && Array.IndexOf(array: path, value: SLASH) < 0)
        {
            throw new StateRefusedException(
                $"{option} '{Encoding.UTF8.GetString(path)}' has no slash and starts with a dash, so mkdir -p reads it"
                    + " as options"
            );
        }
    }

    // ${dir%/*}: everything before the last slash, or all of it when there is none
    private static byte[] Parent(byte[] path)
    {
        int slash = Array.LastIndexOf(array: path, value: SLASH);

        return slash < 0 ? path : path[..slash];
    }

    // ${dir##*/}: everything after the last slash, or all of it when there is none
    private static byte[] Name(byte[] path)
    {
        int slash = Array.LastIndexOf(array: path, value: SLASH);

        return slash < 0 ? path : path[(slash + 1)..];
    }

    // An argument getopt reads as options: a dash and something after it
    private static bool IsOption(byte[] text)
    {
        return text.Length > 1 && text[0] == DASH;
    }

    private static byte[] Bytes(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }
}
