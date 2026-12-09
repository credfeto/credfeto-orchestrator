using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Credfeto.Orchestrator.State;

// The per-item state directories: ensure_item_state_dir, which makes a transcript or CodeGraph index directory as
// mkdir -p does and restricts it and its parent to the owner (chmod 0700), and link_pivot_pr_item_dir, which on the
// Issue-to-PR pivot makes the Issue's directory the same way, touches its activity path and links the PR's directory
// to it. Every check comes before the first change, so anything the tool cannot be sure to do as bash would is refused
// with nothing changed; a step that fails after a change stops the command part-way, and bash, which then runs the
// whole function, can take each step again.
[SupportedOSPlatform("linux")]
public static class StateDirectories
{
    // chmod 0700
    private const uint OWNER_ONLY = 0x1C0;

    // R_OK | X_OK and W_OK | X_OK
    private const int READ_AND_SEARCH = 0x4 | 0x1;
    private const int WRITE_AND_SEARCH = 0x2 | 0x1;
    private const int WRITE = 0x2;

    private const string PULL_REQUEST_PREFIX = "PullRequest_";
    private const string ISSUE_PREFIX = "Issue_";

    private static readonly byte[] Kept = Encoding.ASCII.GetBytes("kept\n");

    // What the command prints: only link-pivot-dir prints anything, kept when it kept the PR's own directory
    public static ReadOnlyMemory<byte> Run(StateCommand command)
    {
        if (command.Query == StateQuery.ENSURE_ITEM_DIR)
        {
            Ensure(Plan(directory: command.Option(StateCommandParser.ItemDirectory), option: "--dir", pivotLink: true));

            return ReadOnlyMemory<byte>.Empty;
        }

        return LinkPivot(
            issueDirectory: command.Option(StateCommandParser.IssueDirectory),
            pullRequestPath: command.Option(StateCommandParser.PullRequestDirectory),
            activity: command.Option(StateCommandParser.Activity)
        )
            ? Kept
            : ReadOnlyMemory<byte>.Empty;
    }

    // link_pivot_pr_item_dir: the Issue's directory made as ensure_item_state_dir makes it, its activity path touched,
    // then the PR's path left as it is when it is a link (live or dangling) or anything but a directory, kept when it
    // is a directory that is not empty (true), and otherwise, an empty directory removed first, made a link to the
    // Issue directory's name
    private static bool LinkPivot(string issueDirectory, string pullRequestPath, string activity)
    {
        DirectoryPlan issue = Plan(directory: issueDirectory, option: "--issue-dir", pivotLink: false);
        string? activityFile = ActivityFile(issue: issue, activity: activity);
        RequireSibling(issue: issue, pullRequestPath: pullRequestPath);
        PullRequestStep step = PlanPullRequest(pullRequestPath);

        Ensure(issue);
        Touch(path: activityFile ?? issue.Directory, directory: activityFile is null);

        if (step == PullRequestStep.REPLACE)
        {
            Changed(
                error: UnixFiles.RemoveDirectory(pullRequestPath),
                what: "remove the empty directory " + pullRequestPath
            );
        }

        if (step is PullRequestStep.REPLACE or PullRequestStep.LINK)
        {
            Changed(
                error: UnixFiles.MakeSymbolicLink(target: issue.Name, path: pullRequestPath),
                what: $"link {pullRequestPath} to {issue.Name}"
            );
        }

        return step == PullRequestStep.KEEP;
    }

    // mkdir -p of a directory whose parent is there (the levels in between mkdir -p makes get modes of its own), then
    // chmod 0700 of the parent and the directory, which needs both to be the user's; a link, which both follow, or
    // something other than a directory at either is left to bash, except (pivotLink) the link link_pivot_pr_item_dir
    // makes from a PR's directory to its Issue's beside it, which mkdir -p and chmod follow to that directory
    private static DirectoryPlan Plan(string directory, string option, bool pivotLink)
    {
        int slash = directory.AsSpan().LastIndexOf('/');

        if (slash <= 0)
        {
            throw new StateRefusedException($"{option} '{directory}' has no parent directory part");
        }

        string name = directory[(slash + 1)..];

        if (IsSpecialName(name))
        {
            throw new StateRefusedException($"{option} '{directory}' does not end with a directory name");
        }

        string parent = directory[..slash];
        UnixFileStatus parentStatus = UnixFiles.Status(parent)
            ?? throw new StateRefusedException($"no directory {parent} yet: bash makes it with mkdir -p");
        RequireOwnDirectory(path: parent, status: parentStatus);

        if (UnixFiles.Status(directory) is not { } existing)
        {
            if (!UnixFiles.IsAccessible(path: parent, access: WRITE_AND_SEARCH))
            {
                throw new StateRefusedException($"cannot make a directory in {parent}, so neither can mkdir");
            }

            return new(Directory: directory, Parent: parent, Name: name, Create: true);
        }

        if (pivotLink && existing.IsSymbolicLink)
        {
            RequirePivotLink(directory: directory, parent: parent, name: name);
        }
        else
        {
            RequireOwnDirectory(path: directory, status: existing);
        }

        return new(Directory: directory, Parent: parent, Name: name, Create: false);
    }

    // Only the link link_pivot_pr_item_dir makes: a PullRequest_ name whose target is one Issue_ name beside it (no
    // slash, so the same parent: the same kind of state for the same repository), which is the user's own directory
    // rather than another link. Any other link is left to bash.
    private static void RequirePivotLink(string directory, string parent, string name)
    {
        string? target = new FileInfo(directory).LinkTarget;

        if (
            !name.StartsWith(value: PULL_REQUEST_PREFIX, comparisonType: StringComparison.Ordinal)
            || target is null
            || !target.StartsWith(value: ISSUE_PREFIX, comparisonType: StringComparison.Ordinal)
            || target.Contains('/', StringComparison.Ordinal)
        )
        {
            throw new StateRefusedException(
                $"{directory} is not a directory: a link, which mkdir -p and chmod follow, or a file they fail on"
            );
        }

        string issue = parent + "/" + target;
        UnixFileStatus issueStatus = UnixFiles.Status(issue)
            ?? throw new StateRefusedException($"{directory} links to {target}, which is not there, so mkdir -p fails");
        RequireOwnDirectory(path: issue, status: issueStatus);
    }

    private static void RequireOwnDirectory(string path, UnixFileStatus status)
    {
        if (!status.IsDirectory)
        {
            throw new StateRefusedException(
                $"{path} is not a directory: a link, which mkdir -p and chmod follow, or a file they fail on"
            );
        }

        if (status.Owner != UnixFiles.EffectiveUser())
        {
            throw new StateRefusedException($"{path} belongs to another user, so chmod fails on it");
        }
    }

    // The first change either command makes
    private static void Ensure(DirectoryPlan plan)
    {
        if (plan.Create)
        {
            Step(error: UnixFiles.MakeDirectory(plan.Directory), what: "make " + plan.Directory, changed: false);
        }

        Step(
            error: UnixFiles.SetMode(path: plan.Parent, mode: OWNER_ONLY),
            what: "restrict " + plan.Parent,
            changed: plan.Create
        );
        Changed(error: UnixFiles.SetMode(path: plan.Directory, mode: OWNER_ONLY), what: "restrict " + plan.Directory);
    }

    // The activity path is the Issue's directory itself (null: CodeGraph's own directory, whose mtime counts as use)
    // or one name in it (touch then makes it, or sets an existing regular file's times); a link, which touch follows,
    // or anything else is left to bash
    private static string? ActivityFile(DirectoryPlan issue, string activity)
    {
        if (StringComparer.Ordinal.Equals(x: activity, y: issue.Directory))
        {
            return null;
        }

        string prefix = issue.Directory + "/";
        string name = activity.StartsWith(value: prefix, comparisonType: StringComparison.Ordinal)
            ? activity[prefix.Length..]
            : string.Empty;

        if (IsSpecialName(name) || name.Contains('/', StringComparison.Ordinal))
        {
            throw new StateRefusedException($"--activity '{activity}' is neither {issue.Directory} nor a name in it");
        }

        if (issue.Create || UnixFiles.Status(activity) is not { } existing)
        {
            // Made in a directory that is the user's and 0700 by then
            return activity;
        }

        if (!existing.IsRegularFile)
        {
            throw new StateRefusedException($"{activity} is not a regular file, which touch follows or leaves alone");
        }

        if (existing.Owner != UnixFiles.EffectiveUser() && !UnixFiles.IsAccessible(path: activity, access: WRITE))
        {
            throw new StateRefusedException($"cannot set the times of {activity}, so neither can touch");
        }

        return activity;
    }

    // ln -s makes the link to the Issue directory's name, so the PR's path is another name beside it
    private static void RequireSibling(DirectoryPlan issue, string pullRequestPath)
    {
        int slash = pullRequestPath.AsSpan().LastIndexOf('/');

        if (
            slash < 0
            || !StringComparer.Ordinal.Equals(x: pullRequestPath[..slash], y: issue.Parent)
            || IsSpecialName(pullRequestPath[(slash + 1)..])
            || StringComparer.Ordinal.Equals(x: pullRequestPath[(slash + 1)..], y: issue.Name)
        )
        {
            throw new StateRefusedException(
                $"--pr-dir '{pullRequestPath}' is not another name in {issue.Parent}, beside {issue.Name}"
            );
        }
    }

    // [ -L ], [ -d ] and find -mindepth 1 -print -quit, which counts a directory it cannot read as not empty; the tool
    // leaves such a directory to bash
    private static PullRequestStep PlanPullRequest(string path)
    {
        if (UnixFiles.Status(path) is not { } existing)
        {
            return PullRequestStep.LINK;
        }

        if (!existing.IsDirectory)
        {
            return PullRequestStep.LEAVE;
        }

        if (!UnixFiles.IsAccessible(path: path, access: READ_AND_SEARCH))
        {
            throw new StateRefusedException($"cannot read {path}, which find takes as not empty");
        }

        try
        {
            return Directory.EnumerateFileSystemEntries(path).Any() ? PullRequestStep.KEEP : PullRequestStep.REPLACE;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new StateRefusedException(
                message: $"cannot read {path}, which find takes as not empty: {exception.Message}",
                innerException: exception
            );
        }
    }

    // touch: a new empty file with the umask's mode, or the times of the existing file or directory set to now
    private static void Touch(string path, bool directory)
    {
        if (directory || UnixFiles.Status(path) is not null)
        {
            Changed(error: UnixFiles.TouchTimes(path), what: "touch " + path);

            return;
        }

        try
        {
            // No mode given, so the umask decides it, as for the file touch creates
            using SafeFileHandle handle = File.OpenHandle(
                path: path,
                mode: FileMode.CreateNew,
                access: FileAccess.Write,
                share: FileShare.None
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException(message: $"cannot make {path}, part-way", innerException: exception);
        }
    }

    private static void Step(int error, string what, bool changed)
    {
        if (error == 0)
        {
            return;
        }

        if (!changed)
        {
            throw new StateRefusedException($"cannot {what}, so neither can bash: " + UnixFiles.Describe(error));
        }

        Changed(error: error, what: what);
    }

    // A failure after something changed: bash takes every step again
    private static void Changed(int error, string what)
    {
        if (error != 0)
        {
            throw new IOException($"cannot {what}, part-way: " + UnixFiles.Describe(error));
        }
    }

    // "", "." and "..", which name no new directory or link
    private static bool IsSpecialName(string name)
    {
        return name.Length == 0
            || StringComparer.Ordinal.Equals(x: name, y: ".")
            || StringComparer.Ordinal.Equals(x: name, y: "..");
    }

    private enum PullRequestStep
    {
        LINK,
        LEAVE,
        KEEP,
        REPLACE,
    }

    [DebuggerDisplay("Directory={Directory}, Create={Create}")]
    private sealed record DirectoryPlan(string Directory, string Parent, string Name, bool Create);
}
