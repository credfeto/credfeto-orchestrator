using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Config.Tests;

public sealed class ConfigCommandQueryTests : TestBase, IDisposable
{
    private readonly string _root;

    public ConfigCommandQueryTests()
    {
        this._root = Path.Combine(Path.GetTempPath(), "config-query-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._root);
    }

    public void Dispose()
    {
        Directory.Delete(path: this._root, recursive: true);
    }

    [Fact]
    public async Task AnEmptyPathDirectoryNamesTheFirstToolAsync()
    {
        (int status, string output, _) = await this.RunAsync(["config", "required-tools", "--path", this._root]);

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: "missing curl\n", actual: output);
    }

    [Fact]
    public async Task ATildeFormBashExpandsAnotherWayIsRefusedAsync()
    {
        (int status, string output, string error) = await this.RunAsync([
            "config",
            "required-tools",
            "--path",
            "~root/bin",
            "--home",
            "/home/u",
        ]);

        Assert.Equal(expected: ConfigCommandRunner.Refused, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.False(condition: string.IsNullOrEmpty(error), userMessage: "the refusal is explained");
    }

    [Fact]
    public async Task AnEmptyConfigDirectoryReportsEveryFileAsync()
    {
        (int status, string output, _) = await this.RunAsync([
            "config",
            "validate",
            "--config-dir",
            this._root,
            "--uid",
            "1000",
            "--owner",
            "o",
        ]);

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(
            expected: "error "
                + this._root
                + "/orchestrator/.env is missing\n"
                + "hint Create it with: GIT_USER_NAME, GIT_USER_EMAIL, GIT_SIGNING_KEY, DISCORD_WEBHOOK\n"
                + "error "
                + this._root
                + "/gh/hosts.yml is missing - run 'gh auth login' first\n"
                + "error "
                + this._root
                + "/orchestrator/tokens/o is missing - create it with the Claude OAuth token (chmod 600)\n",
            actual: output
        );
    }

    [Fact]
    public async Task TheDiskSpaceOfAWorkDirectoryIsOneNumberAsync()
    {
        (int status, string output, _) = await this.RunAsync([
            "config",
            "disk-space",
            "--work",
            this._root,
            "--home",
            Path.Combine(this._root, "missing"),
        ]);

        Assert.Equal(expected: 0, actual: status);
        Assert.Matches(expectedRegexPattern: "^[0-9]+\n$", actualString: output);
    }

    [Fact]
    public async Task NoDiskSpaceToReadPrintsNothingAsync()
    {
        (int status, string output, _) = await this.RunAsync([
            "config",
            "disk-space",
            "--work",
            string.Empty,
            "--home",
            Path.Combine(this._root, "missing"),
        ]);

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
    }

    [Theory]
    [InlineData("--work")]
    [InlineData("--home")]
    public async Task ADiskSpaceValueThatIsNotUtf8IsRefusedAsync(string option)
    {
        (int status, string output, string error) = await this.RunAsync([
            "config",
            "disk-space",
            option,
            "/tmp/\uFFFD",
        ]);

        Assert.Equal(expected: ConfigCommandRunner.Refused, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.False(condition: string.IsNullOrEmpty(error), userMessage: "the refusal is explained");
    }

    [Fact]
    public async Task ANewlineInTheOwnerIsRefusedAsync()
    {
        (int status, string output, _) = await this.RunAsync([
            "config",
            "validate",
            "--config-dir",
            this._root,
            "--uid",
            "1000",
            "--owner",
            "a\nb",
        ]);

        Assert.Equal(expected: ConfigCommandRunner.Refused, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
    }

    [Theory]
    [InlineData("config disk-space extra")]
    [InlineData("config disk-space --work")]
    [InlineData("config disk-space --work a --work b")]
    [InlineData("config disk-space --home a --home b")]
    [InlineData("config disk-space --path a")]
    [InlineData("config required-tools extra")]
    [InlineData("config required-tools --path")]
    [InlineData("config required-tools --path a --path b")]
    [InlineData("config required-tools --other a")]
    [InlineData("config validate")]
    [InlineData("config validate --config-dir /c")]
    [InlineData("config validate --uid 1000")]
    [InlineData("config validate --config-dir /c --uid x1")]
    [InlineData("config validate --config-dir /c --uid 1000 --owner")]
    [InlineData("config validate --config-dir /c --uid 1000 --missing DISCORD_WEBHOOK")]
    [InlineData("config validate --config-dir /c --uid 1000 --missing GIT_USER_NAME --missing GIT_USER_NAME")]
    [InlineData("config validate --config-dir /c --uid 1000 --gh-proxy --gh-proxy")]
    [InlineData("config validate --config-dir /c --config-dir /d --uid 1000")]
    public async Task AMalformedQueryIsAUsageErrorAsync(string args)
    {
        (int status, string output, _) = await this.RunAsync(args.Split(' '));

        Assert.Equal(expected: ConfigCommandRunner.Usage, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
    }

    [Theory]
    [InlineData("config disk-space")]
    [InlineData("config disk-space --work  --home ")]
    [InlineData("config disk-space --home /h --work /w")]
    [InlineData("config required-tools")]
    [InlineData("config required-tools --path  --home ")]
    [InlineData("config validate --config-dir /c --uid 1000 --gh-proxy --missing GIT_SIGNING_KEY --owner o")]
    public static void AWellFormedQueryParses(string args)
    {
        Assert.True(condition: ConfigCommandParser.TryParse(args.Split(' '), out string error), userMessage: error);
    }

    [Fact]
    public static void AnEmptyPathIsKeptApartFromAnUnsetOne()
    {
        ConfigCommand? set = ConfigCommandParser.Parse(["config", "required-tools", "--path", string.Empty], out _);
        ConfigCommand? unset = ConfigCommandParser.Parse(["config", "required-tools"], out _);

        Assert.Equal(expected: string.Empty, actual: set?.Path);
        Assert.Null(unset?.Path);
        Assert.NotNull(unset);
    }

    private async Task<(int Status, string Output, string Error)> RunAsync(IReadOnlyList<string> args)
    {
        ConfigCommandRunner runner = new(_ => null);

        await using MemoryStream output = new();
        await using StringWriter error = new();

        int status = await runner.RunAsync(
            args: args,
            output: output,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        return (status, Encoding.UTF8.GetString(output.ToArray()), error.ToString());
    }
}
