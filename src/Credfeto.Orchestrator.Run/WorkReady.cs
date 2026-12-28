namespace Credfeto.Orchestrator.Run;

// run work-ready (slice 127 of 128 of #252): the Work block after the pre-flight park, as main took it: the owner's rate
// limit (a limit whose time has come cleared), the rules clone brought up to date, and the .ai-instructions file
// found. Verdicts: continue with the file's path; skip (the rate limit could not be read); rate-limited, which main
// reports once a run; or no-instructions with the reason main's Blocked write gives
public sealed class WorkReady
{
    public const string Step = "work-ready";

    public const int ValueCount = 1;

    public const string RATE_LIMITED = "rate-limited";

    public const string NO_INSTRUCTIONS = "no-instructions";

    public const string NO_INSTRUCTIONS_REASON =
        "No .ai-instructions file was found for this repository (checked both the repo checkout and the rules clone), so the automation cannot determine what rules to follow. Blocking until this is resolved.";

    private const string INSTRUCTIONS = "/.ai-instructions";

    private readonly IWorkTools _tools;

    public WorkReady(IWorkTools tools)
    {
        this._tools = tools;
    }

    public WorkAnswer Decide(WorkReadyRequest request)
    {
        WorkContext context = request.Context;
        WorkTally tally = new(Step);

        switch (this.RateLimit(request))
        {
            case 0:
                return tally.Answer(verdict: RATE_LIMITED, values: [string.Empty]);
            case 1:
                break;
            default:
                this._tools.Warn(
                    "Skipping "
                        + context.Named
                        + ": could not read whether owner "
                        + context.Owner
                        + " is rate-limited - retrying next tick"
                );
                tally.Error("could not read whether the owner is rate-limited - skipping this item for now");

                return tally.Answer(verdict: WorkTally.SKIP, values: [string.Empty]);
        }

        this.EnsureRulesCurrent(request);
        string repoFile = context.CheckoutDirectory + INSTRUCTIONS;
        string rulesFile = request.RulesDirectory + INSTRUCTIONS;

        if (this._tools.IsFile(repoFile))
        {
            return tally.Answer(verdict: WorkTally.CONTINUE, values: [repoFile]);
        }

        if (this._tools.IsFile(rulesFile))
        {
            return tally.Answer(verdict: WorkTally.CONTINUE, values: [rulesFile]);
        }

        this._tools.Warn("No .ai-instructions found at " + repoFile + " or " + rulesFile);
        this._tools.Warn("Skipping " + context.Named + ": no .ai-instructions found - marking as blocked");

        return tally.Answer(verdict: NO_INSTRUCTIONS, values: [NO_INSTRUCTIONS_REASON]);
    }

    // is_owner_rate_limited: 0 rate-limited, 1 not (a limit whose time has come is cleared), 2 could not read
    private int RateLimit(WorkReadyRequest request)
    {
        WorkContext context = request.Context;
        WorkStateAnswer? answer = this._tools.StateRead(
            context: context,
            query: "rate-limit",
            arguments:
            [
                "--state-dir",
                request.StateDirectory,
                "--owner",
                context.Owner,
                "--ctype",
                context.CharacterType,
                "--collate",
                context.Collation,
            ]
        );

        switch (answer?.Status)
        {
            case null:
                return 2;
            case 4:
                _ = this._tools.StateWrite(
                    context: context,
                    command: "clear-rate-limit",
                    arguments: ["--state-dir", request.StateDirectory, "--owner", context.Owner]
                );

                return 1;
            default:
                return answer.Value.Status;
        }
    }

    // ensure_rules_current: a failure is warned and the item carries on, as the repository's own file may do
    private void EnsureRulesCurrent(WorkReadyRequest request)
    {
        WorkContext context = request.Context;
        string rules = request.RulesDirectory;

        if (!this._tools.IsDirectory(rules + "/.git"))
        {
            this._tools.Info("Cloning rules (cs-template) to " + rules + "...");

            if (!this._tools.Clone(context: context, url: "git@github.com:credfeto/cs-template.git", directory: rules))
            {
                this._tools.Warn("Failed to clone cs-template to " + rules);
            }

            return;
        }

        this._tools.Info("Updating rules (cs-template) at " + rules + "...");

        if (!this._tools.CheckoutBranch(context: context, directory: rules, branch: "main", quiet: false))
        {
            this._tools.Warn("Failed to switch cs-template to main at " + rules);
        }
        else if (!this._tools.PullFastForward(context: context, directory: rules))
        {
            this._tools.Warn("Failed to update cs-template at " + rules);
        }
    }
}
