using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Prompts;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// The .NET prompts against the golden texts. scripts/prompts/regenerate writes the fixtures' expected texts with the
// tool, so a case that fails after a template change means they were not regenerated: run it and review and commit
// what it changes
public sealed class PromptParityTests : TestBase
{
    private const string RegenerateHint =
        " (when a template was changed on purpose, run scripts/prompts/regenerate and commit what it changes)";

    public static Task<TheoryData<int, string>> IssueClaudeMdCasesAsync()
    {
        return PromptParityFixture.CaseNamesAsync(
            fixture: PromptParityFixture.MainFixture,
            collection: PromptParityFixture.IssueClaudeMd
        );
    }

    public static Task<TheoryData<int, string>> PullRequestClaudeMdCasesAsync()
    {
        return PromptParityFixture.CaseNamesAsync(
            fixture: PromptParityFixture.PullRequestFixture,
            collection: PromptParityFixture.PullRequestClaudeMd
        );
    }

    public static Task<TheoryData<int, string>> LaunchPromptCasesAsync()
    {
        return PromptParityFixture.CaseNamesAsync(
            fixture: PromptParityFixture.MainFixture,
            collection: PromptParityFixture.LaunchPrompts
        );
    }

    public static Task<TheoryData<int, string>> PrecheckSectionCasesAsync()
    {
        return PromptParityFixture.CaseNamesAsync(
            fixture: PromptParityFixture.MainFixture,
            collection: PromptParityFixture.PrecheckSections
        );
    }

    public static Task<TheoryData<int, string>> CheckLengthCasesAsync()
    {
        return PromptParityFixture.CaseNamesAsync(
            fixture: PromptParityFixture.MainFixture,
            collection: PromptParityFixture.CheckLength
        );
    }

    public static Task<TheoryData<int, string>> RecordedCasesAsync()
    {
        return PromptParityFixture.CaseNamesAsync(
            fixture: PromptParityFixture.RecordedFixture,
            collection: PromptParityFixture.Recorded
        );
    }

    public static Task<TheoryData<int, string>> RecordedCheckLengthCasesAsync()
    {
        return PromptParityFixture.CaseNamesAsync(
            fixture: PromptParityFixture.RecordedFixture,
            collection: PromptParityFixture.CheckLength
        );
    }

    [Theory]
    [MemberData(nameof(IssueClaudeMdCasesAsync))]
    public Task IssueClaudeMdMatchesTheShellVersionAsync(int index, string name)
    {
        return this.CheckAsync(
            fixture: PromptParityFixture.MainFixture,
            collection: PromptParityFixture.IssueClaudeMd,
            index: index,
            name: name
        );
    }

    [Theory]
    [MemberData(nameof(PullRequestClaudeMdCasesAsync))]
    public Task PullRequestClaudeMdMatchesTheShellVersionAsync(int index, string name)
    {
        return this.CheckAsync(
            fixture: PromptParityFixture.PullRequestFixture,
            collection: PromptParityFixture.PullRequestClaudeMd,
            index: index,
            name: name
        );
    }

    [Theory]
    [MemberData(nameof(LaunchPromptCasesAsync))]
    public Task LaunchPromptMatchesTheShellVersionAsync(int index, string name)
    {
        return this.CheckAsync(
            fixture: PromptParityFixture.MainFixture,
            collection: PromptParityFixture.LaunchPrompts,
            index: index,
            name: name
        );
    }

    [Theory]
    [MemberData(nameof(PrecheckSectionCasesAsync))]
    public Task PrecheckSectionMatchesTheShellVersionAsync(int index, string name)
    {
        return this.CheckAsync(
            fixture: PromptParityFixture.MainFixture,
            collection: PromptParityFixture.PrecheckSections,
            index: index,
            name: name
        );
    }

    [Theory]
    [MemberData(nameof(CheckLengthCasesAsync))]
    public Task CheckLengthMatchesTheShellVersionAsync(int index, string name)
    {
        return this.CheckLengthAsync(fixture: PromptParityFixture.MainFixture, index: index, name: name);
    }

    [Theory]
    [MemberData(nameof(RecordedCheckLengthCasesAsync))]
    public Task RecordedCheckLengthMatchesTheShellVersionAsync(int index, string name)
    {
        return this.CheckLengthAsync(fixture: PromptParityFixture.RecordedFixture, index: index, name: name);
    }

    [Theory]
    [MemberData(nameof(RecordedCasesAsync))]
    public async Task RecordedCallMatchesTheShellVersionAsync(int index, string name)
    {
        PromptRecordedParityCase parity = await PromptParityFixture.RecordedCaseAsync(
            index: index,
            cancellationToken: this.CancellationToken()
        );

        (int exitCode, byte[] output) = await this.RunAsync(
            environment: new Dictionary<string, string>(StringComparer.Ordinal),
            stdin: parity.Records,
            "prompt",
            parity.Kind
        );

        Assert.Equal(
            expected: name
                + RegenerateHint
                + ": "
                + parity.Length.ToString(CultureInfo.InvariantCulture)
                + " "
                + parity.Sha256,
            actual: name
                + RegenerateHint
                + ": "
                + output.Length.ToString(CultureInfo.InvariantCulture)
                + " "
                + Convert.ToHexStringLower(SHA256.HashData(output))
        );
        Assert.Equal(expected: ExitCodes.Success, actual: exitCode);
    }

    private async Task CheckLengthAsync(string fixture, int index, string name)
    {
        PromptLengthParityCase parity = await PromptParityFixture.LengthCaseAsync(
            fixture: fixture,
            index: index,
            cancellationToken: this.CancellationToken()
        );
        Dictionary<string, string> environment = new(StringComparer.Ordinal) { ["LC_ALL"] = parity.Locale };

        (int exitCode, byte[] output) = await this.RunAsync(
            environment: environment,
            stdin: parity.Prompt,
            "prompt",
            "check-length",
            "--max",
            parity.Max
        );

        Assert.Equal(
            expected: name + ": " + parity.Length + "\n" + (parity.TooLong ? "too long" : "fits"),
            actual: name
                + ": "
                + Encoding.UTF8.GetString(output)
                + (exitCode == PromptCommandRunner.TooLong ? "too long" : "fits")
        );
    }

    private async Task CheckAsync(string fixture, string collection, int index, string name)
    {
        PromptParityCase parity = await PromptParityFixture.CaseAsync(
            fixture: fixture,
            collection: collection,
            index: index,
            cancellationToken: this.CancellationToken()
        );

        (int exitCode, byte[] output) = await this.RunAsync(
            environment: new Dictionary<string, string>(StringComparer.Ordinal),
            stdin: parity.Records,
            "prompt",
            parity.Kind
        );

        // RawText shows each byte that is not UTF-8 as a character of its own, so a difference there shows too
        Assert.Equal(
            expected: name + RegenerateHint + ": " + RawText.Decode(parity.Expected),
            actual: name + RegenerateHint + ": " + RawText.Decode(output)
        );
        Assert.Equal(expected: ExitCodes.Success, actual: exitCode);
    }

    private async Task<(int ExitCode, byte[] Output)> RunAsync(
        IReadOnlyDictionary<string, string> environment,
        byte[] stdin,
        params string[] args
    )
    {
        PromptCommandRunner runner = new(name =>
            environment.TryGetValue(key: name, value: out string? value) ? value : null
        );
        using MemoryStream input = new(stdin);
        using MemoryStream output = new();
        await using StringWriter error = new();

        int exitCode = await runner.RunAsync(
            args: args,
            input: input,
            output: output,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        return (exitCode, output.ToArray());
    }
}
