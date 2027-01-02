using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// run work-prompts (slice 127 of 128 of #252): the Work block after the pre-check, as main took it: for an Issue the
// stalled branch it resumes (#1262), for a pull request the trusted comments no session has addressed (quoted, capped),
// then the launch prompt and the CLAUDE.md the tool's prompt command builds, as lib/prompts asked it, and whether an
// Issue's board card may be set to Not Started (no infra failure yet; the board sync then writes it only over no
// status, #2062). A text that cannot be built skips the item before the board sync and the session, so no session
// starts with an empty or partial CLAUDE.md; an empty prompt dies. Values: the prompt, the CLAUDE.md, the resumable
// branch and 1 when the board sync may set Not Started (else 0)
public sealed class WorkPrompts
{
    public const string Step = "work-prompts";

    public const int ValueCount = 4;

    private const string TRUNCATED = "\n[further comments truncated: read the rest on the PR]";

    private readonly IWorkTools _tools;

    public WorkPrompts(IWorkTools tools)
    {
        this._tools = tools;
    }

    public WorkAnswer Decide(WorkPromptsRequest request)
    {
        WorkContext context = request.Context;
        WorkTally tally = new(Step);
        string stale = context.IsPullRequest ? string.Empty : this.ResumableBranch(context);
        IReadOnlyList<string> launch =
        [
            "repo-full=" + context.Repository,
            "item=" + context.Number,
            "repo-path=" + request.ContainerRepository,
        ];
        string kind = context.IsPullRequest ? "pr" : "issue";
        string? prompt = this._tools.Prompt(context: context, kind: kind + "-launch", records: launch);
        string? claudeMd = prompt is null
            ? null
            : this._tools.Prompt(
                context: context,
                kind: kind + "-claude-md",
                records: this.ClaudeMdRecords(request: request, stale: stale)
            );

        if (prompt is null || claudeMd is null)
        {
            this._tools.Warn(
                "Could not build the session prompt for " + context.Named + " - skipping this item for now"
            );
            tally.Error();

            return tally.Answer(verdict: WorkTally.SKIP, values: new string[ValueCount]);
        }

        if (prompt.Length == 0)
        {
            return tally.Death(message: "prompt is empty for " + context.Named, valueCount: ValueCount);
        }

        string notStarted = !context.IsPullRequest && this.MayStartOnBoard(context) ? "1" : "0";

        return tally.Answer(verdict: WorkTally.CONTINUE, values: [prompt, claudeMd, stale, notStarted]);
    }

    private IReadOnlyList<string> ClaudeMdRecords(WorkPromptsRequest request, string stale)
    {
        WorkContext context = request.Context;
        string stall = OrFalse(request.BackgroundStall);

        if (!context.IsPullRequest)
        {
            return
            [
                .. request.BoardRecords,
                "item=" + context.Number,
                "ai-instructions=" + request.Instructions,
                "repo-path=" + request.ContainerRepository,
                "plan-approved=" + OrFalse(request.PlanApproved),
                "trusted-logins=" + request.TrustedLogins,
                "dirty-branch=" + request.Dirty,
                "stale-branch=" + stale,
                "background-stall=" + stall,
                "precheck-section=" + request.PrecheckSection,
            ];
        }

        WorkPromptsPullRequest pullRequest = request.PullRequest;
        string dependency = OrFalse(pullRequest.DependencyPrompt);

        return
        [
            .. request.BoardRecords,
            .. request.ReviewRecords,
            "item=" + context.Number,
            "ai-instructions=" + request.Instructions,
            "merge-state=" + (pullRequest.MergeState.Length == 0 ? "UNKNOWN" : pullRequest.MergeState),
            "branch=" + pullRequest.Branch,
            "repo-path=" + request.ContainerRepository,
            "dirty-branch=" + request.Dirty,
            "dependency-pr=" + dependency,
            "trusted-logins=" + request.TrustedLogins,
            "background-stall=" + stall,
            "unaddressed-comments=" + this.Unaddressed(request),
            "next-phase=" + pullRequest.NextPhase,
            "precheck-section=" + request.PrecheckSection,
            "dependency-branch="
                + (pullRequest.DependencyBranch.Length == 0 ? dependency : pullRequest.DependencyBranch),
        ];
    }

    // pr_json_unaddressed_trusted_comments_text: quoted into the CLAUDE.md so the agent sees what a trusted commenter
    // asked since the last session read the pull request; best-effort, a failure only loses the quote
    private string Unaddressed(WorkPromptsRequest request)
    {
        WorkContext context = request.Context;
        WorkPromptsPullRequest pullRequest = request.PullRequest;
        string lastSeen = (
            this._tools.IsFile(context.SessionFile("last-agent-comment-seen"))
                ? this._tools.ReadFile(context.SessionFile("last-agent-comment-seen"))
                : null
        ) ?? string.Empty;
        WorkUnaddressedQuery query = new(
            PullRequestJson: pullRequest.Json,
            TrustedLogins: request.TrustedLogins.Length == 0 ? "null" : request.TrustedLogins,
            ReviewComments: pullRequest.ReviewComments.Length == 0 ? "[]" : pullRequest.ReviewComments,
            IssueComments: pullRequest.IssueComments.Length == 0 ? "[]" : pullRequest.IssueComments,
            ExcludeLogin: pullRequest.Me,
            LastSeen: lastSeen.TrimEnd('\n'),
            PerCommentMax: pullRequest.PerCommentMax
        );
        string? text = this._tools.UnaddressedComments(context: context, query: query);

        return text is null ? string.Empty : Capped(text: text, max: pullRequest.CommentsMax);
    }

    // At most max characters, then a line saying the rest is on the pull request
    public static string Capped(string text, int max)
    {
        int count = 0;
        int length = 0;

        foreach (Rune character in text.EnumerateRunes())
        {
            if (count == max)
            {
                return text[..length] + TRUNCATED;
            }

            length += character.Utf16SequenceLength;
            ++count;
        }

        return text;
    }

    // resolve_resumable_issue_branch: a branch of the Issue with commits ahead of main and no open pull request (an
    // open-PR count that is not a number counts as one)
    private string ResumableBranch(WorkContext context)
    {
        if (!this._tools.IsDirectory(context.CheckoutDirectory + "/.git"))
        {
            return string.Empty;
        }

        string[] arguments =
        [
            "stale-issue-branch",
            "--issue",
            context.Number,
            "--ctype",
            context.CharacterType,
            "--collate",
            context.Collation,
        ];
        string branch = this._tools.GitRead(context: context, arguments: arguments, quiet: true) is (0, { } found)
            ? found
            : string.Empty;

        if (branch.Length == 0)
        {
            return string.Empty;
        }

        string? count = this._tools.OpenPullRequestCount(context: context, branch: branch);
        bool none = count is { Length: > 0 } && IsDigits(count) && count.TrimStart('0').Length == 0;

        return none ? branch : string.Empty;
    }

    // No saved fingerprint is no sign the board holds no status (an Issue planned in interactive sessions has none),
    // so only the infra-failure guard is read here and the board sync reads the card itself (#2062)
    private bool MayStartOnBoard(WorkContext context)
    {
        return !this._tools.IsFile(context.SessionFile("infra-failures"));
    }

    private static bool IsDigits(string text)
    {
        return text.All(char.IsAsciiDigit);
    }

    private static string OrFalse(string flag)
    {
        return flag.Length == 0 ? "false" : flag;
    }
}
