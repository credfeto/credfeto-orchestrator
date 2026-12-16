using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Config.Tests;

public sealed class ConfigCommandRunnerTests : TestBase, IDisposable
{
    private readonly string _home;

    public ConfigCommandRunnerTests()
    {
        this._home = Path.Combine(Path.GetTempPath(), "config-env-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(this._home, ".config", "orchestrator"));
    }

    public void Dispose()
    {
        Directory.Delete(path: this._home, recursive: true);
    }

    [Fact]
    public async Task TheFileUnderHomeIsReadAsync()
    {
        await File.WriteAllTextAsync(
            path: Path.Combine(this._home, ".config", "orchestrator", ".env"),
            contents: "GIT_USER_NAME=Bot\n",
            cancellationToken: this.CancellationToken()
        );

        (int status, string output, string error) = await this.RunAsync(["config", "env"]);

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: "set GIT_USER_NAME=Bot\n", actual: output);
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Fact]
    public async Task NoFilePrintsNothingAsync()
    {
        (int status, string output, _) = await this.RunAsync(["config", "env"]);

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
    }

    [Fact]
    public async Task ADirectoryPrintsNothingAsync()
    {
        Directory.CreateDirectory(Path.Combine(this._home, ".config", "orchestrator", ".env"));

        (int status, string output, _) = await this.RunAsync(["config", "env"]);

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
    }

    [Fact]
    public async Task ANonAsciiHostIsRefusedAsync()
    {
        await File.WriteAllTextAsync(
            path: Path.Combine(this._home, ".config", "orchestrator", ".env"),
            contents: "GH_HOST=é\nGH_TOKEN=t\n",
            cancellationToken: this.CancellationToken()
        );

        (int status, string output, string error) = await this.RunAsync(["config", "env"]);

        Assert.Equal(expected: ConfigCommandRunner.Refused, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.False(condition: string.IsNullOrEmpty(error), userMessage: "the refusal is explained");
    }

    [Theory]
    [InlineData("config")]
    [InlineData("config other")]
    [InlineData("config env extra")]
    public async Task AnythingElseIsAUsageErrorAsync(string args)
    {
        (int status, string output, _) = await this.RunAsync(args.Split(' '));

        Assert.Equal(expected: ConfigCommandRunner.Usage, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
    }

    [Fact]
    public static void TheConfigHomeWinsWhenSet()
    {
        Assert.Equal(
            expected: "/cfg/orchestrator/.env",
            actual: ConfigCommandRunner.EnvFilePath(name =>
                name switch
                {
                    "XDG_CONFIG_HOME" => "/cfg",
                    "HOME" => "/home/u",
                    _ => null,
                }
            )
        );
    }

    [Fact]
    public static void AnEmptyConfigHomeFallsBackToHome()
    {
        Assert.Equal(
            expected: "/home/u/.config/orchestrator/.env",
            actual: ConfigCommandRunner.EnvFilePath(name =>
                name switch
                {
                    "XDG_CONFIG_HOME" => string.Empty,
                    "HOME" => "/home/u",
                    _ => null,
                }
            )
        );
    }

    private async Task<(int Status, string Output, string Error)> RunAsync(IReadOnlyList<string> args)
    {
        ConfigCommandRunner runner = new(name => StringComparer.Ordinal.Equals(x: name, y: "HOME") ? this._home : null);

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
