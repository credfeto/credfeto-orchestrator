using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The real commands, run in this process: what they print is what the tool run from bash printed
public sealed class StartUpToolsTests : TestBase
{
    [Fact]
    public async Task ConfigEnvReadsTheFileUnderTheConfigHomeItIsGivenAsync()
    {
        string home = Directory.CreateTempSubdirectory("s110-").FullName;

        try
        {
            Directory.CreateDirectory(Path.Combine(home, "orchestrator"));
            await File.WriteAllTextAsync(
                path: Path.Combine(home, "orchestrator", ".env"),
                contents: "GIT_USER_NAME=me\nCI_CHECK_TIMEOUT_MINUTES=x\n",
                cancellationToken: this.CancellationToken()
            );
            StartUpTools tools = new(
                getVariable: Variables(("XDG_CONFIG_HOME", home)),
                environment: static () => [],
                error: TextWriter.Null
            );

            ToolAnswer answer = await tools.ConfigAsync(
                arguments: ["config", "env"],
                cancellationToken: this.CancellationToken()
            );

            Assert.Equal(expected: 0, actual: answer.Status);
            string text = Encoding.UTF8.GetString(answer.Output.Span);
            Assert.StartsWith(
                expectedStartString: "set GIT_USER_NAME=me\nwarn ",
                actualString: text,
                comparisonType: StringComparison.Ordinal
            );
        }
        finally
        {
            Directory.Delete(path: home, recursive: true);
        }
    }

    [Fact]
    public async Task ConfigRequiredToolsAnswersForThePathItIsGivenAsync()
    {
        StartUpTools tools = new(getVariable: Variables(), environment: static () => [], error: TextWriter.Null);

        ToolAnswer answer = await tools.ConfigAsync(
            arguments: ["config", "required-tools", "--path", "/nonexistent-s110"],
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: answer.Status);
        Assert.Equal(expected: "missing curl\n", actual: Encoding.UTF8.GetString(answer.Output.Span));
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task AGitNotInPathCannotBeRunAsync()
    {
        StartUpTools tools = new(getVariable: Variables(), environment: static () => [], error: TextWriter.Null);

        ToolAnswer head = await tools.GitAsync(
            repository: "/",
            arguments: ["rev-parse", "--short", "HEAD"],
            values: StartUpToolsNoticeTests.Values(path: "/nonexistent-s112"),
            settings: EnvSettings.None,
            cancellationToken: this.CancellationToken()
        );
        ToolAnswer behind = await tools.CommitsBehindAsync(
            values: StartUpToolsNoticeTests.Values(path: "/nonexistent-s112", checkout: "/"),
            settings: EnvSettings.None,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 127, actual: head.Status);
        Assert.Equal(expected: 0, actual: head.Output.Length);
        Assert.NotEqual(expected: 0, actual: behind.Status);
        Assert.Equal(expected: 0, actual: behind.Output.Length);
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task GitPrintsTheShortHeadOfARepositoryAsync()
    {
        string repository = Directory.CreateTempSubdirectory("s110-").FullName;

        try
        {
            await GitAsync(repository, "init", "-q");
            await GitAsync(
                repository,
                "-c",
                "user.name=t",
                "-c",
                "user.email=t@example.com",
                "commit",
                "-q",
                "--allow-empty",
                "-m",
                "x"
            );
            StartUpTools tools = new(getVariable: Variables(), environment: static () => [], error: TextWriter.Null);

            ToolAnswer head = await tools.GitAsync(
                repository: repository,
                arguments: ["rev-parse", "--short", "HEAD"],
                values: StartUpToolsNoticeTests.Values(path: StartUpToolsNoticeTests.SearchPath()),
                settings: EnvSettings.None,
                cancellationToken: this.CancellationToken()
            );
            ToolAnswer none = await tools.GitAsync(
                repository: Path.Combine(repository, "missing"),
                arguments: ["rev-parse", "--short", "HEAD"],
                values: StartUpToolsNoticeTests.Values(path: StartUpToolsNoticeTests.SearchPath()),
                settings: EnvSettings.None,
                cancellationToken: this.CancellationToken()
            );

            Assert.Equal(expected: 0, actual: head.Status);
            Assert.Matches(
                expectedRegexPattern: "^[0-9a-f]{4,40}\n$",
                actualString: Encoding.ASCII.GetString(head.Output.Span)
            );
            Assert.NotEqual(expected: 0, actual: none.Status);
            Assert.Equal(expected: 0, actual: none.Output.Length);
        }
        finally
        {
            Directory.Delete(path: repository, recursive: true);
        }
    }

    [Fact]
    public async Task StoppingAnAgentNobodyRunsSucceedsAsync()
    {
        StartUpTools tools = new(getVariable: Variables(), environment: static () => [], error: TextWriter.Null);

        int status = await tools.StopSshAgentAsync(
            socket: "/nonexistent-s110/agent.sock",
            user: Environment.UserName,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: status);
    }

    private static Func<string, string?> Variables(params (string Name, string Value)[] variables)
    {
        Dictionary<string, string> values = [with(StringComparer.Ordinal)];

        foreach ((string name, string value) in variables)
        {
            values[name] = value;
        }

        return name => values.GetValueOrDefault(name);
    }

    private static async Task GitAsync(string repository, params string[] arguments)
    {
        // No system or global config, so no hooks or signing settings of the machine apply
        ProcessStartInfo info = new("git")
        {
            UseShellExecute = false,
            WorkingDirectory = repository,
            Environment = { ["GIT_CONFIG_NOSYSTEM"] = "1", ["GIT_CONFIG_GLOBAL"] = "/dev/null" },
        };

        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(info) ?? throw new InvalidOperationException("git did not start");
        await process.WaitForExitAsync(Xunit.TestContext.Current.CancellationToken);
        Assert.Equal(expected: 0, actual: process.ExitCode);
    }
}
