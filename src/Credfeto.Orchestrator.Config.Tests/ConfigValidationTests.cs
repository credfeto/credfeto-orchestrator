using System;
using System.IO;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Config.Tests;

[SupportedOSPlatform("linux")]
public sealed class ConfigValidationTests : TestBase, IDisposable
{
    private const char SPLIT = '\u001f';

    private readonly string _config;

    private readonly string _uid;

    public ConfigValidationTests()
    {
        this._config = Path.Combine(Path.GetTempPath(), "config-validate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(this._config, "orchestrator", "tokens"));
        Directory.CreateDirectory(Path.Combine(this._config, "gh"));
        this._uid = State.UnixFiles.EffectiveUser().ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public void Dispose()
    {
        Directory.Delete(path: this._config, recursive: true);
    }

    [Fact]
    public async Task AValidConfigPrintsNothingAsync()
    {
        await this.WriteAllAsync();

        Assert.Empty(this.Lines(owner: "credfeto"));
    }

    [Fact]
    public async Task AMissingEnvIsReportedWithItsHintAndTheSettingsAreNotCheckedAsync()
    {
        await this.WriteAllAsync();
        File.Delete(Path.Combine(this._config, "orchestrator", ".env"));

        Assert.Equal(
            expected:
            [
                "error " + this._config + "/orchestrator/.env is missing",
                "hint Create it with: GIT_USER_NAME, GIT_USER_EMAIL, GIT_SIGNING_KEY, DISCORD_WEBHOOK",
            ],
            actual: this.Lines(owner: null, missing: ["GIT_USER_NAME"])
        );
    }

    [Fact]
    public async Task EachEmptySettingIsReportedInValidateConfigsOrderAsync()
    {
        await this.WriteAllAsync();

        Assert.Equal(
            expected:
            [
                "error GIT_USER_NAME is not set in " + this._config + "/orchestrator/.env",
                "error GIT_SIGNING_KEY is not set in " + this._config + "/orchestrator/.env",
            ],
            actual: this.Lines(owner: null, missing: ["GIT_SIGNING_KEY", "GIT_USER_NAME"])
        );
    }

    [Fact]
    public async Task HostsYmlIsNeededOnlyWithoutTheProxyAsync()
    {
        await this.WriteAllAsync();
        File.Delete(Path.Combine(this._config, "gh", "hosts.yml"));

        Assert.Equal(
            expected: ["error " + this._config + "/gh/hosts.yml is missing - run 'gh auth login' first"],
            actual: this.Lines(owner: null)
        );
        Assert.Empty(this.Lines(owner: null, ghProxy: true));
    }

    [Fact]
    public async Task AMissingTokenFileIsReportedAsync()
    {
        await this.WriteAllAsync();
        string token = Path.Combine(this._config, "orchestrator", "tokens", "other");

        Assert.Equal(
            expected: ["error " + token + " is missing - create it with the Claude OAuth token (chmod 600)"],
            actual: this.Lines(owner: "other")
        );
    }

    [Theory]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserWrite, "")]
    [InlineData(UnixFileMode.UserRead, "")]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead, "wrong mode: permissions 640")]
    [InlineData(UnixFileMode.None, "wrong mode: permissions 0")]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.SetUser, "wrong mode: permissions 4600")]
    public async Task TheTokenModeMustBe600Or400Async(UnixFileMode mode, string problem)
    {
        await this.WriteAllAsync();
        string token = Path.Combine(this._config, "orchestrator", "tokens", "credfeto");
        File.SetUnixFileMode(path: token, mode: mode);

        Assert.Equal(expected: problem, actual: ConfigValidation.TokenFileProblem(tokenFile: token, uid: this._uid));
    }

    [Fact]
    public async Task ALinkedTokenFileIsRefusedEvenWhenItsTargetIsPrivateAsync()
    {
        await this.WriteAllAsync();
        string target = Path.Combine(this._config, "orchestrator", "tokens", "credfeto");
        string link = Path.Combine(this._config, "orchestrator", "tokens", "linked");
        File.CreateSymbolicLink(path: link, pathToTarget: target);

        Assert.Equal(
            expected:
            [
                "error "
                    + link
                    + " is unsafe (symlink) - must be a regular file you own with permissions 600 (run: chmod 600 "
                    + link
                    + ")",
            ],
            actual: this.Lines(owner: "linked")
        );
    }

    [Fact]
    public async Task AnotherOwnerIsRefusedAsync()
    {
        await this.WriteAllAsync();
        string token = Path.Combine(this._config, "orchestrator", "tokens", "credfeto");

        Assert.Equal(
            expected: "wrong owner: uid " + this._uid + ", expected uid 0" + this._uid,
            actual: ConfigValidation.TokenFileProblem(tokenFile: token, uid: "0" + this._uid)
        );
    }

    private string[] Lines(string? owner, string[]? missing = null, bool ghProxy = false)
    {
        return string.Join(
                SPLIT,
                ConfigValidation.Lines(
                    configDirectory: this._config,
                    uid: this._uid,
                    owner: owner,
                    missing: missing ?? [],
                    ghProxy: ghProxy
                )
            )
            .Split(SPLIT, StringSplitOptions.RemoveEmptyEntries);
    }

    private async Task WriteAllAsync()
    {
        await File.WriteAllTextAsync(
            path: Path.Combine(this._config, "orchestrator", ".env"),
            contents: "GIT_USER_NAME=x\n",
            cancellationToken: this.CancellationToken()
        );
        await File.WriteAllTextAsync(
            path: Path.Combine(this._config, "gh", "hosts.yml"),
            contents: "github.com:\n",
            cancellationToken: this.CancellationToken()
        );
        string token = Path.Combine(this._config, "orchestrator", "tokens", "credfeto");
        await File.WriteAllTextAsync(path: token, contents: "secret\n", cancellationToken: this.CancellationToken());
        File.SetUnixFileMode(path: token, mode: UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
