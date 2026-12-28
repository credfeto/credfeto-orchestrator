using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// lib/secret-patterns' redact_secrets for the session-stalled notice's message: every token form replaced by the marker
// naming its kind, the text around it kept
internal static partial class SecretRedaction
{
    public static string Redact(string text)
    {
        string redacted = GitHubToken().Replace(input: text, replacement: "[REDACTED-GH-TOKEN]");
        redacted = GitHubPat().Replace(input: redacted, replacement: "[REDACTED-GH-PAT]");
        redacted = AnthropicKey().Replace(input: redacted, replacement: "[REDACTED-ANTHROPIC-KEY]");
        redacted = OpenAiKey().Replace(input: redacted, replacement: "[REDACTED-OPENAI-KEY]");
        redacted = SlackToken().Replace(input: redacted, replacement: "[REDACTED-SLACK-TOKEN]");
        redacted = DiscordWebhook().Replace(input: redacted, replacement: "[REDACTED-DISCORD-WEBHOOK]");
        redacted = AwsKeyId().Replace(input: redacted, replacement: "[REDACTED-AWS-KEY-ID]");

        return Credential().Replace(input: redacted, replacement: "${name}${separator}[REDACTED]");
    }

    [GeneratedRegex(
        pattern: "gh[pousr]_[A-Za-z0-9]{16,}",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex GitHubToken();

    [GeneratedRegex(
        pattern: "github_pat_[A-Za-z0-9_]{20,}",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex GitHubPat();

    [GeneratedRegex(
        pattern: "sk-ant-[A-Za-z0-9_-]{16,}",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex AnthropicKey();

    [GeneratedRegex(
        pattern: "sk-proj-[A-Za-z0-9_-]{16,}",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex OpenAiKey();

    [GeneratedRegex(
        pattern: "xox[abprs]-[A-Za-z0-9-]{10,}",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex SlackToken();

    [GeneratedRegex(
        pattern: @"(https?://)?([a-z]+\.)?[Dd]iscord(app)?\.com/api/webhooks/\S+",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex DiscordWebhook();

    [GeneratedRegex(
        pattern: "A[KS]IA[0-9A-Z]{16}",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex AwsKeyId();

    [GeneratedRegex(
        pattern: "(?<name>[Bb]earer|BEARER|[Tt]oken|TOKEN|[Aa]uthorization|AUTHORIZATION)"
            + @"(?<separator>[=:\s]+)[A-Za-z0-9._~+/-]{12,}",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Credential();
}
