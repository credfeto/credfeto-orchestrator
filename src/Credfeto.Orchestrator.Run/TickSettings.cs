using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// Every lib/globals value and .env key the tick reads (slice 128 of 128 of #252), named as the bash variable in
// PascalCase. A new instance holds lib/globals' defaults with nothing in the environment; Load applies the environment
// overrides lib/globals reads (a value set and not empty replaces the default), its validation fallbacks, the values it
// derives (the timeouts in seconds, MAX_PR_TOTAL_INVOCATIONS from the review budgets, the CodeGraph timeout cap, the
// directories), then the .env keys load_env_config applies. Numbers stay text, as bash held them.
[System.Diagnostics.DebuggerDisplay("TickSettings")]
public sealed partial record TickSettings
{
    private const int UNTRACKED_PHASE_HEADROOM = 11;

    private const string IMAGE_DEFAULT = "ghcr.io/credfeto/development-agent:latest";

    private const string CLAUDE_HOOKS = "/containers/base/development-full/claude-hooks";

    private const string TOOL_BINARY = "Credfeto.Orchestrator.Cmd";

    private const string TOOL_FALLBACK = "credfeto-orchestrator";

    public string OrchestratorImage { get; init; } = IMAGE_DEFAULT;

    public string PrioritiesEndpoint { get; init; } = "https://git-workflow.markridgwell.com/priorities";

    public string GithubStatusEndpoint { get; init; } = "https://www.githubstatus.com/api/v2/summary.json";

    public IReadOnlyList<string> GithubHealthComponents { get; init; } =
    ["Git Operations", "Pull Requests", "Issues", "API Requests", "Webhooks", "Actions"];

    public IReadOnlyList<string> GithubHealthSeriousImpacts { get; init; } = ["major", "critical"];

    public IReadOnlyList<string> GithubHealthOutageStatuses { get; init; } = ["partial_outage", "major_outage"];

    public IReadOnlyList<string> GithubRegistryOwners { get; init; } = ["credfeto"];

    public IReadOnlyList<string> GithubRegistryComponents { get; init; } = ["Packages"];

    public string OrchestratorSkipRepos { get; init; } = "";

    public string PreflightGithubSshAuthText { get; init; } = "SSH key is not authorized to access GitHub";

    public string Work { get; init; } = "";

    public string OrchestratorStateDir { get; init; } = "";

    public string ContainerRepoPath { get; init; } = "/workspace/repo";

    public string ContainerRulesPath { get; init; } = "/workspace/rules";

    public string ContainerScratchPath { get; init; } = "/workspace/tmp";

    public string FingerprintSchemaVersion { get; init; } = "2";

    public string OrchestratorCmd { get; init; } = TOOL_FALLBACK;

    public string OrchestratorCheckoutDir { get; init; } = "";

    public string OrchestratorCfwfMcpEndpoint { get; init; } = "https://workflow-mcp.markridgwell.com/mcp";

    public string MaxPromptChars { get; init; } = "100000";

    public string PrUnaddressedCommentsMaxChars { get; init; } = "8000";

    public string PrUnaddressedCommentMaxChars { get; init; } = "2000";

    public string RateLimitResumeBufferSecs { get; init; } = "3600";

    public string SecretFilesDir { get; init; } = "";

    public string SecretFilesLocalDir { get; init; } = "";

    public IReadOnlyList<string> SecretFilesNeverSecret { get; init; } = [".env.example"];

    public string RateLimitIssueRepo { get; init; } = "credfeto/credfeto-orchestrator";

    public string RateLimitIssueTitle { get; init; } = "oneshot: Unparseable Claude rate-limit reset time";

    public string WfSetupIssueTitle { get; init; } = "chore(board): Workflow project setup required";

    public string AgentTimeoutMinutes { get; init; } = "90";

    public string AgentTimeoutSecs { get; init; } = "5400";

    public string PrecheckTimeoutMinutes { get; init; } = "20";

    public string PrecheckTimeoutSecs { get; init; } = "1200";

    public string AgentContainerKillAfter { get; init; } = "60s";

    public string PrecheckSummaryLines { get; init; } = "10";

    public string PrecheckSummaryMaxHooks { get; init; } = "10";

    public string PrecheckContainerLog { get; init; } = "/workspace/tmp/pre-commit-check.log";

    public string PrecheckStartMarker { get; init; } = "orchestrator-precheck: running pre-commit-check";

    public string OrchestratorContainerMemory { get; init; } = "";

    public string OrchestratorContainerMemoryReserveMb { get; init; } = "1536";

    public string ContainerMemoryReserveDefaultMb { get; init; } = "1536";

    public string ContainerMemoryReservePercent { get; init; } = "10";

    public string ContainerMemoryFloorMb { get; init; } = "2048";

    public string ContainerMemoryFallback { get; init; } = "12g";

    public string HostMeminfoPath { get; init; } = "/proc/meminfo";

    public string MinDiskSpaceKb { get; init; } = "10485760";

    public string PullDurationHistorySize { get; init; } = "10";

    public string PullDurationThresholdMultiplier { get; init; } = "3";

    public string PullDurationMinSamples { get; init; } = "5";

    public string SessionDenialsRetentionDays { get; init; } = "30";

    public IReadOnlyList<string> ToolDenialMentionPatterns { get; init; } = TickPatterns.ToolDenialMention;

    public IReadOnlyList<string> ToolDeniedGiveUpPatterns { get; init; } = TickPatterns.ToolDeniedGiveUp;

    public IReadOnlyList<string> ToolDeniedWorkaroundPatterns { get; init; } = TickPatterns.ToolDeniedWorkaround;

    public IReadOnlyList<string> ToolDeniedNegatedWorkaroundPatterns { get; init; } =
        TickPatterns.ToolDeniedNegatedWorkaround;

    public string LoosePlanHeadingPattern { get; init; } = "##[[:space:]]*Implementation Plan";

    public string ApprovalLineKeywordPattern { get; init; } = TickPatterns.ApprovalLineKeyword;

    public string ApprovalNegationPattern { get; init; } = TickPatterns.ApprovalNegation;

    public string ApproverAssociations { get; init; } = "OWNER MEMBER COLLABORATOR";

    public string ReviewResultCleanMarker { get; init; } = "REVIEW RESULT: CLEAN";

    public string ReviewResultFindingsMarker { get; init; } = "REVIEW RESULT: FINDINGS";

    public IReadOnlyList<string> CleanReviewPatterns { get; init; } = TickPatterns.CleanReview;

    public IReadOnlyList<string> ReviewFindingsPatterns { get; init; } = TickPatterns.ReviewFindings;

    public IReadOnlyList<string> ReviewFindingsNegatedPatterns { get; init; } = TickPatterns.ReviewFindingsNegated;

    public string MaxCodeReviewIterations { get; init; } = "15";

    public string MaxSecurityReviewIterations { get; init; } = "15";

    public string MaxCoverageIterations { get; init; } = "6";

    public string MaxSimplifyIterations { get; init; } = "10";

    public string SimplifyThrashLimit { get; init; } = "3";

    public string MinReviewConvergenceRounds { get; init; } = "3";

    public string RoundMarkerSimplify { get; init; } = "Simplify: applied cleanups";

    public string RoundMarkerCodeReview { get; init; } = "Code review round:";

    public string RoundMarkerSecurityReview { get; init; } = "Security review round:";

    public string RoundMarkerCoverage { get; init; } = " - returning to Development";

    public string MaxPrTotalInvocations { get; init; } = "57";

    public string MaxIssueTotalInvocations { get; init; } = "15";

    public string MaxPrIdleInvocations { get; init; } = "5";

    public string MaxIssueIdleInvocations { get; init; } = "5";

    public string MaxPrEnvAutoUnblocks { get; init; } = "3";

    public string PreflightFailuresBeforeSkip { get; init; } = "2";

    public string AutostashMessagePrefix { get; init; } = "orchestrator-autostash";

    public string AutostashKeep { get; init; } = "20";

    public string MaxConsecutiveInfraFailures { get; init; } = "5";

    public string TranscriptItemRetentionDays { get; init; } = "14";

    public string TranscriptPivotActivityFileName { get; init; } = ".orchestrator-last-pivot";

    public string CiCheckTimeoutMinutes { get; init; } = "1440";

    public string UnknownMergeStateTimeoutMinutes { get; init; } = "60";

    public string GhUserRetryAttempts { get; init; } = "3";

    public string GhUserRetryDelaySecs { get; init; } = "2";

    public string PrioritiesFetchRetryAttempts { get; init; } = "3";

    public string PrioritiesFetchRetryDelaySecs { get; init; } = "2";

    public string GhItemFetchRetryAttempts { get; init; } = "3";

    public string GhItemFetchRetryDelaySecs { get; init; } = "2";

    public string GhCollaboratorsRetryAttempts { get; init; } = "3";

    public string GhCollaboratorsRetryDelaySecs { get; init; } = "2";

    public string ClaudeCodeAutoCompactWindow { get; init; } = "160000";

    public string CodegraphInitTimeoutSecs { get; init; } = "900";

    public string PrCreatorLogin { get; init; } = "prpixie";

    public string WhitelistedUsers { get; init; } = "";

    public string TrustedApps { get; init; } = "";

    public string ProjectCacheTtl { get; init; } = "3600";

    public string ProjectCacheVersion { get; init; } = "2";

    public string DiscordWebhook { get; init; } = "";

    public string DiscordWebhookBlocked { get; init; } = "";

    public string DiscordWebhookBlockedIssue { get; init; } = "";

    public string DiscordWebhookBlockedPr { get; init; } = "";

    public string DiscordWebhookAwaitingApproval { get; init; } = "";

    public string DiscordWebhookPermissions { get; init; } = "";

    public string DiscordWebhookSlowPull { get; init; } = "";

    public string GitUserName { get; init; } = "";

    public string GitUserEmail { get; init; } = "";

    public string GitSigningKey { get; init; } = "";

    public string KbMcpToken { get; init; } = "";

    public string GhHost { get; init; } = "";

    public string GhEnterpriseToken { get; init; } = "";

    public string GhToken { get; init; } = "";

    // Added in slice 128: _WF_STATUS_ORDER, the board's statuses in order (work-prompts' wf-status records)
    public IReadOnlyList<string> WfStatusOrder { get; init; } =
    [
        "Not Started",
        "Planning",
        "Approved",
        "Development",
        "AI Simplify",
        "AI Review",
        "AI Security Review",
        "AI Coverage",
        "Human Review",
        "Complete",
    ];

    // Added in slice 128: XDG_CONFIG_HOME, else .config in HOME, where the .env and the owner tokens are
    public string ConfigDirectory { get; init; } = "";

    // Added in slice 128: BASEDIR, the directory the code that runs lives in (SECRET_FILES_DIR is under it)
    public string BaseDirectory { get; init; } = "";

    // lib/globals' values with the environment variable reads, then the .env answer (EnvSettings.None for none).
    // baseDirectory is BASEDIR, checkoutDirectory ORCHESTRATOR_CHECKOUT_DIR; isExecutable says whether a path is an
    // executable file (the self-installed tool's probe)
    public static TickSettings Load(
        Func<string, string?> variable,
        string baseDirectory,
        string checkoutDirectory,
        EnvSettings env,
        Func<string, bool> isExecutable
    )
    {
        TickVariables values = new(variable);
        TickSettings settings = Directories(
            values: values,
            baseDirectory: baseDirectory,
            checkoutDirectory: checkoutDirectory,
            isExecutable: isExecutable
        );
        settings = Timeouts(settings: settings, values: values);
        settings = Budgets(settings: settings, values: values);
        settings = Retries(settings: settings, values: values);

        return ApplyEnv(settings: settings, env: env, variable: variable);
    }

    private static TickSettings Directories(
        TickVariables values,
        string baseDirectory,
        string checkoutDirectory,
        Func<string, bool> isExecutable
    )
    {
        string home = values.Raw("HOME");
        string stateDirectory =
            values.Default(name: "XDG_STATE_HOME", fallback: home + "/.local/state") + "/orchestrator";

        return new()
        {
            OrchestratorImage = values.Default(name: "ORCHESTRATOR_IMAGE", fallback: IMAGE_DEFAULT),
            GithubStatusEndpoint = values.Default(
                name: "GITHUB_STATUS_URL",
                fallback: "https://www.githubstatus.com/api/v2/summary.json"
            ),
            OrchestratorSkipRepos = values.Raw("ORCHESTRATOR_SKIP_REPOS"),
            Work = values.Default(name: "XDG_PROJECTS_DIR", fallback: home + "/work"),
            OrchestratorStateDir = stateDirectory,
            OrchestratorCmd = Tool(values: values, stateDirectory: stateDirectory, isExecutable: isExecutable),
            OrchestratorCheckoutDir = checkoutDirectory,
            OrchestratorCfwfMcpEndpoint = values.Default(
                name: "ORCHESTRATOR_CFWF_MCP_URL",
                fallback: "https://workflow-mcp.markridgwell.com/mcp"
            ),
            SecretFilesDir = baseDirectory + CLAUDE_HOOKS,
            SecretFilesLocalDir = checkoutDirectory + CLAUDE_HOOKS,
            OrchestratorContainerMemory = values.Raw("ORCHESTRATOR_CONTAINER_MEMORY"),
            OrchestratorContainerMemoryReserveMb = values.Default(
                name: "ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB",
                fallback: "1536"
            ),
            HostMeminfoPath = values.Default(name: "HOST_MEMINFO_PATH", fallback: "/proc/meminfo"),
            ProjectCacheTtl = values.Default(name: "PROJECT_CACHE_TTL", fallback: "3600"),
            ConfigDirectory = values.Default(name: "XDG_CONFIG_HOME", fallback: home + "/.config"),
            BaseDirectory = baseDirectory,
        };
    }

    // ORCHESTRATOR_CMD from the environment, else the self-installed tool when it is an executable file, else the name
    private static string Tool(TickVariables values, string stateDirectory, Func<string, bool> isExecutable)
    {
        string fromEnvironment = values.Raw("ORCHESTRATOR_CMD");

        if (fromEnvironment.Length != 0)
        {
            return fromEnvironment;
        }

        string installed = stateDirectory + "/bin/current/" + TOOL_BINARY;

        return isExecutable(installed) ? installed : TOOL_FALLBACK;
    }

    private static TickSettings Timeouts(TickSettings settings, TickVariables values)
    {
        long agentMinutes = values.Positive(name: "AGENT_TIMEOUT_MINUTES", fallback: 90);
        long agentSeconds = agentMinutes * 60;
        long precheckMinutes = values.ZeroOrPositive(name: "PRECHECK_TIMEOUT_MINUTES", fallback: 20);
        long codegraph = values.Positive(name: "CODEGRAPH_INIT_TIMEOUT_SECS", fallback: 900);

        return settings with
        {
            AgentTimeoutMinutes = Text(agentMinutes),
            AgentTimeoutSecs = Text(agentSeconds),
            PrecheckTimeoutMinutes = Text(precheckMinutes),
            PrecheckTimeoutSecs = Text(precheckMinutes * 60),
            PrecheckSummaryLines = Text(values.Positive(name: "PRECHECK_SUMMARY_LINES", fallback: 10)),
            CodegraphInitTimeoutSecs = Text(Math.Min(val1: codegraph, val2: agentSeconds / 2)),
            CiCheckTimeoutMinutes = Text(values.Positive(name: "CI_CHECK_TIMEOUT_MINUTES", fallback: 1440)),
            UnknownMergeStateTimeoutMinutes = Text(
                values.Positive(name: "UNKNOWN_MERGE_STATE_TIMEOUT_MINUTES", fallback: 60)
            ),
            ClaudeCodeAutoCompactWindow = Text(
                values.Positive(name: "CLAUDE_CODE_AUTO_COMPACT_WINDOW", fallback: 160000)
            ),
            PrCreatorLogin = CreatorLogin(values.Default(name: "PR_CREATOR_LOGIN", fallback: "prpixie")),
        };
    }

    // The review budgets (1 to 6 digits each), their sum plus the untracked phases' headroom as
    // MAX_PR_TOTAL_INVOCATIONS' default (1 to 7 digits), and the other invocation limits
    private static TickSettings Budgets(TickSettings settings, TickVariables values)
    {
        long codeReview = values.Budget(name: "MAX_CODE_REVIEW_ITERATIONS", fallback: 15, digits: 6);
        long securityReview = values.Budget(name: "MAX_SECURITY_REVIEW_ITERATIONS", fallback: 15, digits: 6);
        long coverage = values.Budget(name: "MAX_COVERAGE_ITERATIONS", fallback: 6, digits: 6);
        long simplify = values.Budget(name: "MAX_SIMPLIFY_ITERATIONS", fallback: 10, digits: 6);
        long total = codeReview + securityReview + coverage + simplify + UNTRACKED_PHASE_HEADROOM;

        return settings with
        {
            MaxCodeReviewIterations = Text(codeReview),
            MaxSecurityReviewIterations = Text(securityReview),
            MaxCoverageIterations = Text(coverage),
            MaxSimplifyIterations = Text(simplify),
            SimplifyThrashLimit = values.Default(name: "SIMPLIFY_THRASH_LIMIT", fallback: "3"),
            MinReviewConvergenceRounds = Text(
                values.Budget(name: "MIN_REVIEW_CONVERGENCE_ROUNDS", fallback: 3, digits: 6)
            ),
            MaxPrTotalInvocations = Text(values.Budget(name: "MAX_PR_TOTAL_INVOCATIONS", fallback: total, digits: 7)),
            MaxIssueTotalInvocations = Text(values.Positive(name: "MAX_ISSUE_TOTAL_INVOCATIONS", fallback: 15)),
            MaxPrIdleInvocations = Text(values.Positive(name: "MAX_PR_IDLE_INVOCATIONS", fallback: 5)),
            MaxIssueIdleInvocations = Text(values.Positive(name: "MAX_ISSUE_IDLE_INVOCATIONS", fallback: 5)),
            MaxPrEnvAutoUnblocks = Text(values.Positive(name: "MAX_PR_ENV_AUTO_UNBLOCKS", fallback: 3)),
            PreflightFailuresBeforeSkip = Text(values.Positive(name: "PREFLIGHT_FAILURES_BEFORE_SKIP", fallback: 2)),
            AutostashKeep = Text(values.Positive(name: "AUTOSTASH_KEEP", fallback: 20)),
            MaxConsecutiveInfraFailures = Text(values.Positive(name: "MAX_CONSECUTIVE_INFRA_FAILURES", fallback: 5)),
        };
    }

    private static TickSettings Retries(TickSettings settings, TickVariables values)
    {
        (string userAttempts, string userDelay) = Retry(values: values, prefix: "GH_USER");
        (string prioritiesAttempts, string prioritiesDelay) = Retry(values: values, prefix: "PRIORITIES_FETCH");
        (string itemAttempts, string itemDelay) = Retry(values: values, prefix: "GH_ITEM_FETCH");
        (string collaboratorsAttempts, string collaboratorsDelay) = Retry(values: values, prefix: "GH_COLLABORATORS");

        return settings with
        {
            GhUserRetryAttempts = userAttempts,
            GhUserRetryDelaySecs = userDelay,
            PrioritiesFetchRetryAttempts = prioritiesAttempts,
            PrioritiesFetchRetryDelaySecs = prioritiesDelay,
            GhItemFetchRetryAttempts = itemAttempts,
            GhItemFetchRetryDelaySecs = itemDelay,
            GhCollaboratorsRetryAttempts = collaboratorsAttempts,
            GhCollaboratorsRetryDelaySecs = collaboratorsDelay,
        };
    }

    // Every retry setting defaults to three attempts two seconds apart
    private static (string Attempts, string Delay) Retry(TickVariables values, string prefix)
    {
        return (
            Text(values.Positive(name: prefix + "_RETRY_ATTEMPTS", fallback: 3)),
            Text(values.NonNegative(name: prefix + "_RETRY_DELAY_SECS", fallback: 2))
        );
    }

    // load_env_config: the webhook, git, trust and KB settings are emptied and take only what the .env sets; a setting
    // lib/globals read from the environment keeps that value unless the .env sets it (the .env value is not validated
    // again); the GH_* exports replace what the environment held
    private static TickSettings ApplyEnv(TickSettings settings, EnvSettings env, Func<string, string?> variable)
    {
        return settings with
        {
            DiscordWebhook = Setting(env: env, name: "DISCORD_WEBHOOK_URL"),
            DiscordWebhookBlocked = Setting(env: env, name: "DISCORD_WEBHOOK_URL_BLOCKED"),
            DiscordWebhookBlockedIssue = Setting(env: env, name: "DISCORD_WEBHOOK_URL_BLOCKED_ISSUE"),
            DiscordWebhookBlockedPr = Setting(env: env, name: "DISCORD_WEBHOOK_URL_BLOCKED_PR"),
            DiscordWebhookAwaitingApproval = Setting(env: env, name: "DISCORD_WEBHOOK_URL_AWAITING_APPROVAL"),
            DiscordWebhookPermissions = Setting(env: env, name: "DISCORD_WEBHOOK_URL_PERMISSIONS"),
            DiscordWebhookSlowPull = Setting(env: env, name: "DISCORD_WEBHOOK_URL_SLOW_PULL"),
            GitUserName = Setting(env: env, name: "GIT_USER_NAME"),
            GitUserEmail = Setting(env: env, name: "GIT_USER_EMAIL"),
            GitSigningKey = Setting(env: env, name: "GIT_SIGNING_KEY"),
            WhitelistedUsers = Setting(env: env, name: "WHITELISTED_USERS"),
            TrustedApps = Setting(env: env, name: "TRUSTED_APPS"),
            KbMcpToken = Setting(env: env, name: "KB_MCP_TOKEN"),
            CiCheckTimeoutMinutes = Kept(
                env: env,
                name: "CI_CHECK_TIMEOUT_MINUTES",
                value: settings.CiCheckTimeoutMinutes
            ),
            OrchestratorContainerMemory = Kept(
                env: env,
                name: "ORCHESTRATOR_CONTAINER_MEMORY",
                value: settings.OrchestratorContainerMemory
            ),
            OrchestratorContainerMemoryReserveMb = Kept(
                env: env,
                name: "ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB",
                value: settings.OrchestratorContainerMemoryReserveMb
            ),
            OrchestratorSkipRepos = Kept(
                env: env,
                name: "ORCHESTRATOR_SKIP_REPOS",
                value: settings.OrchestratorSkipRepos
            ),
            GhHost = Exported(env: env, name: "GH_HOST", variable: variable),
            GhEnterpriseToken = Exported(env: env, name: "GH_ENTERPRISE_TOKEN", variable: variable),
            GhToken = Exported(env: env, name: "GH_TOKEN", variable: variable),
        };
    }

    private static string Setting(EnvSettings env, string name)
    {
        return Encoding.UTF8.GetString(env.Setting(name).Span);
    }

    private static string Kept(EnvSettings env, string name, string value)
    {
        return env.SetValue(name) is { } set ? Encoding.UTF8.GetString(set.Span) : value;
    }

    // The last export line's value, else the environment's
    private static string Exported(EnvSettings env, string name, Func<string, string?> variable)
    {
        EnvExport? export = env.Exports.LastOrDefault(entry => StringComparer.Ordinal.Equals(x: entry.Name, y: name));

        return export is null ? variable(name) ?? string.Empty : Encoding.UTF8.GetString(export.Value.Span);
    }

    // lib/globals' pattern for PR_CREATOR_LOGIN: an optional app/ prefix, a GitHub login, an optional [bot] suffix
    private static string CreatorLogin(string login)
    {
        return CreatorPattern().IsMatch(login) ? login : "prpixie";
    }

    // Whether a path is a regular file with an execute bit set, as the shell's file tests saw it
    public static bool IsExecutableFile(string path)
    {
        return OperatingSystem.IsLinux()
            && File.Exists(path)
            && (
                File.GetUnixFileMode(path)
                & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)
            ) != UnixFileMode.None;
    }

    private static string Text(long value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(
        pattern: @"^(app/)?[A-Za-z0-9]([A-Za-z0-9_-]*[A-Za-z0-9])?(\[bot\])?\z",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex CreatorPattern();
}
