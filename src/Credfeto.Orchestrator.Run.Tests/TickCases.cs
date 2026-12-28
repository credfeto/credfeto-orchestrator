namespace Credfeto.Orchestrator.Run.Tests;

// The repository and settings the tick tests share
internal static class TickCases
{
    public const string STATE_DIR = "/state";

    public const string SESSION_DIR = "/sessions/acme/widgets";

    public const string WORK_DIR = "/work/acme/widgets";

    public static TickRepository Repository { get; } =
        new(
            Owner: "acme",
            Repo: "widgets",
            RepoFull: "acme/widgets",
            RepoWorkDir: WORK_DIR,
            RulesDir: "/rules",
            SessionBaseDir: SESSION_DIR,
            ClaudeStateDir: "/claude",
            OrchestratorCacheDir: "/cache"
        );

    public static TickSettings Settings(string webhook = "https://hook/general")
    {
        return new()
        {
            DiscordWebhook = webhook,
            OrchestratorStateDir = STATE_DIR,
            OrchestratorImage = "registry/agent:latest",
            PreflightFailuresBeforeSkip = "2",
            MaxPrTotalInvocations = "10",
            MaxPrIdleInvocations = "3",
            MaxIssueTotalInvocations = "8",
            MaxIssueIdleInvocations = "4",
            MaxCodeReviewIterations = "5",
            RoundMarkerCodeReview = "Code review round",
            MinDiskSpaceKb = "10485760",
            PrioritiesEndpoint = "https://priorities/feed",
            PrioritiesFetchRetryAttempts = "3",
            PullDurationMinSamples = "3",
            PullDurationThresholdMultiplier = "3",
            PullDurationHistorySize = "10",
            WhitelistedUsers = "helper",
            PrCreatorLogin = "bot",
            GhCollaboratorsRetryAttempts = "3",
            GhCollaboratorsRetryDelaySecs = "2",
            PrecheckTimeoutMinutes = "10",
            PrecheckTimeoutSecs = "600",
            PrecheckSummaryLines = "5",
            PrecheckSummaryMaxHooks = "3",
            PrecheckStartMarker = "PRECHECK START",
            PrecheckContainerLog = "/workspace/precheck.log",
            AgentContainerKillAfter = "60",
            SecretFilesDir = "/secrets",
            SecretFilesLocalDir = "/secrets-local",
            ContainerRepoPath = "/workspace/repo",
            ContainerRulesPath = "/workspace/rules",
            ContainerScratchPath = "/workspace/scratch",
            OrchestratorContainerMemory = "4g",
        };
    }
}
