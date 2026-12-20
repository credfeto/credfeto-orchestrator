using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The stale-checkout check's real commands and files (slice 111 of ~119), run in this process
[SupportedOSPlatform("linux")]
public sealed class StartUpToolsNoticeTests : TestBase
{
    [Fact]
    public async Task CommitsBehindCountsWhatOriginMainHasAndHeadLacksAsync()
    {
        string repository = Directory.CreateTempSubdirectory("s111-").FullName;

        try
        {
            await GitAsync(repository, "init", "-q");
            await CommitAsync(repository);
            StartUpTools tools = Tools();

            ToolAnswer none = await tools.CommitsBehindAsync(
                repository: repository,
                cancellationToken: this.CancellationToken()
            );

            await GitAsync(repository, "branch", "first");
            await CommitAsync(repository);
            await CommitAsync(repository);
            await GitAsync(repository, "update-ref", "refs/remotes/origin/main", "HEAD");
            await GitAsync(repository, "checkout", "-q", "first");

            ToolAnswer behind = await tools.CommitsBehindAsync(
                repository: repository,
                cancellationToken: this.CancellationToken()
            );

            Assert.Equal(expected: 1, actual: none.Status);
            Assert.Equal(expected: 0, actual: none.Output.Length);
            Assert.Equal(expected: 0, actual: behind.Status);
            Assert.Equal(expected: "2", actual: Encoding.ASCII.GetString(behind.Output.Span));
        }
        finally
        {
            Directory.Delete(path: repository, recursive: true);
        }
    }

    [Fact]
    public async Task DiscordBuildsThePayloadTheToolBuildsAsync()
    {
        StartUpTools tools = Tools();

        ToolAnswer built = await tools.DiscordAsync(
            arguments: Payload("3"),
            cancellationToken: this.CancellationToken()
        );
        ToolAnswer refused = await tools.DiscordAsync(
            arguments: Payload("x"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: built.Status);
        string payload = Encoding.UTF8.GetString(built.Output.Span);
        Assert.StartsWith(expectedStartString: "{", actualString: payload, comparisonType: StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "abc", actualString: payload, comparisonType: StringComparison.Ordinal);
        Assert.NotEqual(expected: 0, actual: refused.Status);
        Assert.Equal(expected: 0, actual: refused.Output.Length);
    }

    [Fact]
    public async Task CurlIsTheFirstRunnableOneInPathWithTheExportsAsync()
    {
        string bin = Path.Combine(AppContext.BaseDirectory, "s111-curl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(bin, "first"));
        Directory.CreateDirectory(Path.Combine(bin, "second"));

        try
        {
            // a curl that cannot be run comes first, which bash passes over
            await File.WriteAllTextAsync(
                path: Path.Combine(bin, "first", "curl"),
                contents: "#!/bin/sh\nexit 0\n",
                cancellationToken: this.CancellationToken()
            );
            string curl = Path.Combine(bin, "second", "curl");
            await File.WriteAllTextAsync(
                path: curl,
                contents: "#!/bin/sh\nprintf '%s\\n' \"$@\" > \"$0.args\"\n"
                    + "tr '\\000' '\\n' < /proc/$$/environ > \"$0.env\"\nexit 7\n",
                cancellationToken: this.CancellationToken()
            );
            File.SetUnixFileMode(path: curl, mode: (UnixFileMode)0b111_101_101);
            Environment.SetEnvironmentVariable(variable: "ORCHESTRATOR_RUN_EXEC", value: "1");
            Environment.SetEnvironmentVariable(variable: "DISCORD_WEBHOOK_URL", value: "https://example.invalid");

            int status = await Tools()
                .CurlAsync(
                    arguments: Arguments("--fail", "-d", "{\"a\": 1}", "https://example.invalid/x y"),
                    path: Path.Combine(bin, "first") + ":" + Path.Combine(bin, "second"),
                    home: null,
                    exports: [new(Name: "GH_HOST", Value: "h=1"u8.ToArray())],
                    cancellationToken: this.CancellationToken()
                );

            Assert.Equal(expected: 7, actual: status);
            Assert.Equal(
                expected: "--fail\n-d\n{\"a\": 1}\nhttps://example.invalid/x y\n",
                actual: await File.ReadAllTextAsync(path: curl + ".args", cancellationToken: this.CancellationToken())
            );
            string[] environment = await File.ReadAllLinesAsync(
                path: curl + ".env",
                cancellationToken: this.CancellationToken()
            );
            Assert.Contains(expected: "GH_HOST=h=1", collection: environment, comparer: StringComparer.Ordinal);
            Assert.Contains(expected: "_=" + curl, collection: environment, comparer: StringComparer.Ordinal);
            Assert.DoesNotContain(collection: environment, filter: static line => IsUnexported(line));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable: "ORCHESTRATOR_RUN_EXEC", value: null);
            Environment.SetEnvironmentVariable(variable: "DISCORD_WEBHOOK_URL", value: null);
            Directory.Delete(path: bin, recursive: true);
        }
    }

    [Fact]
    public async Task NoCurlOrAnArgumentThatIsNotUtf8RunsNothingAsync()
    {
        StartUpTools tools = Tools();

        int missing = await tools.CurlAsync(
            arguments: Arguments("-d", "x"),
            path: "/nonexistent-s111",
            home: null,
            exports: [],
            cancellationToken: this.CancellationToken()
        );
        int notUtf8 = await tools.CurlAsync(
            arguments: [new byte[] { 0x68, 0xff }],
            path: "/usr/local/bin:/usr/bin:/bin",
            home: null,
            exports: [],
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 127, actual: missing);
        Assert.Equal(expected: 126, actual: notUtf8);
    }

    [Fact]
    public async Task TheRecordIsWrittenAndItsFirstLineReadBackAsync()
    {
        string root = Directory.CreateTempSubdirectory("s111-").FullName;

        try
        {
            string directory = Path.Combine(root, "state", "orchestrator");
            string file = Path.Combine(directory, ".self_update_stale_acme.state");
            StartUpTools tools = Tools();

            Assert.False(condition: tools.IsRegularFile(file), userMessage: "no file yet");
            Assert.Empty(tools.ReadFirstLine(file));

            tools.Record(directory: directory, path: file, content: "1766000000\n"u8.ToArray());
            await File.AppendAllTextAsync(
                path: file,
                contents: "second\n",
                cancellationToken: this.CancellationToken()
            );

            Assert.True(condition: tools.IsRegularFile(file), userMessage: "the record is a file");
            Assert.Equal(expected: "1766000000", actual: Encoding.ASCII.GetString(tools.ReadFirstLine(file)));
            Assert.False(condition: tools.IsRegularFile(directory), userMessage: "a directory is no record");
        }
        finally
        {
            Directory.Delete(path: root, recursive: true);
        }
    }

    private static bool IsUnexported(string line)
    {
        return line.StartsWith(value: "ORCHESTRATOR_RUN_EXEC=", comparisonType: StringComparison.Ordinal)
            || line.StartsWith(value: "DISCORD_WEBHOOK_URL=", comparisonType: StringComparison.Ordinal);
    }

    private static StartUpTools Tools()
    {
        return new(getVariable: static _ => null, error: TextWriter.Null);
    }

    private static ReadOnlyMemory<byte>[] Payload(string behind)
    {
        return Arguments(
            "discord",
            "payload",
            "self-update-stale",
            "--title",
            "T",
            "--head-sha",
            "abc",
            "--behind",
            behind
        );
    }

    private static ReadOnlyMemory<byte>[] Arguments(params string[] arguments)
    {
        return [.. arguments.Select(static a => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(a))];
    }

    private static Task CommitAsync(string repository)
    {
        return GitAsync(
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
    }

    private static async Task GitAsync(string repository, params string[] arguments)
    {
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
