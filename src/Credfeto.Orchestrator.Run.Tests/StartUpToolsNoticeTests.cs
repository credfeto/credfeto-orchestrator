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

// The start-up checks' real commands and files (slices 111 and 112 of ~120), run in this process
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
                values: Values(path: SearchPath(), checkout: repository),
                settings: EnvSettings.None,
                cancellationToken: this.CancellationToken()
            );

            await GitAsync(repository, "branch", "first");
            await CommitAsync(repository);
            await CommitAsync(repository);
            await GitAsync(repository, "update-ref", "refs/remotes/origin/main", "HEAD");
            await GitAsync(repository, "checkout", "-q", "first");

            ToolAnswer behind = await tools.CommitsBehindAsync(
                values: Values(path: SearchPath(), checkout: repository),
                settings: EnvSettings.None,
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
    public async Task ACommandIsTheFirstRunnableOneInPathWithTheEnvironmentBashGaveItAsync()
    {
        string bin = Path.Combine(AppContext.BaseDirectory, "s112-cmd-" + Guid.NewGuid().ToString("N"));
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
            string curl = await this.ScriptAsync(directory: Path.Combine(bin, "second"), name: "curl", status: 7);
            StartUpTools tools = Tools(Inherited);

            int status = await tools.CommandAsync(
                command: new(
                    Name: "curl",
                    Arguments: [.. Arguments("--fail", "-d", "{\"a\": 1}"), new byte[] { 0x68, 0xff }],
                    DiscardOutput: true,
                    Values: Values(path: Path.Combine(bin, "first") + ":" + Path.Combine(bin, "second")),
                    Settings: Settings()
                ),
                cancellationToken: this.CancellationToken()
            );

            Assert.Equal(expected: 7, actual: status);
            Assert.Equal(
                expected: [.. "--fail\n-d\n{\"a\": 1}\nh"u8.ToArray(), 0xff, (byte)'\n'],
                actual: await File.ReadAllBytesAsync(path: curl + ".args", cancellationToken: this.CancellationToken())
            );
            Assert.Equal(
                expected: ["GIT_USER_NAME=new", "TRUSTED_APPS=", "GH_HOST=h=1", "KEEP=1", "_=" + curl, "GH_TOKEN=g"],
                actual: await File.ReadAllLinesAsync(path: curl + ".env", cancellationToken: this.CancellationToken())
            );
            Assert.Equal(
                expected: "/dev/null\n/dev/null\n",
                actual: await File.ReadAllTextAsync(path: curl + ".fds", cancellationToken: this.CancellationToken())
            );
        }
        finally
        {
            Directory.Delete(path: bin, recursive: true);
        }
    }

    [Fact]
    public async Task OnlyStderrIsThrownAwayWhenOutputIsKeptAsync()
    {
        string bin = Path.Combine(AppContext.BaseDirectory, "s112-cmd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(bin);

        try
        {
            string sshAdd = await this.ScriptAsync(directory: bin, name: "ssh-add", status: 0);

            int status = await Tools()
                .CommandAsync(
                    command: new(
                        Name: "ssh-add",
                        Arguments: Arguments("-q"),
                        DiscardOutput: false,
                        Values: Values(path: bin),
                        Settings: EnvSettings.None
                    ),
                    cancellationToken: this.CancellationToken()
                );

            string[] descriptors = await File.ReadAllLinesAsync(
                path: sshAdd + ".fds",
                cancellationToken: this.CancellationToken()
            );
            Assert.Equal(expected: 0, actual: status);
            Assert.False(
                condition: StringComparer.Ordinal.Equals(x: "/dev/null", y: descriptors[0]),
                userMessage: "stdout is kept"
            );
            Assert.Equal(expected: "/dev/null", actual: descriptors[1]);
        }
        finally
        {
            Directory.Delete(path: bin, recursive: true);
        }
    }

    [Fact]
    public async Task ACommandNotFoundOrKilledGetsBashsStatusAsync()
    {
        string bin = Path.Combine(AppContext.BaseDirectory, "s112-cmd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(bin);

        try
        {
            string gpg = Path.Combine(bin, "gpg");
            await File.WriteAllTextAsync(
                path: gpg,
                contents: "#!/bin/sh\nkill -TERM $$\n",
                cancellationToken: this.CancellationToken()
            );
            File.SetUnixFileMode(path: gpg, mode: (UnixFileMode)0b111_101_101);
            StartUpTools tools = Tools();

            int missing = await tools.CommandAsync(
                command: new(
                    Name: "gpg",
                    Arguments: [],
                    DiscardOutput: true,
                    Values: Values(path: "/nonexistent-s112"),
                    Settings: EnvSettings.None
                ),
                cancellationToken: this.CancellationToken()
            );
            int killed = await tools.CommandAsync(
                command: new(
                    Name: "gpg",
                    Arguments: [],
                    DiscardOutput: true,
                    Values: Values(path: bin),
                    Settings: EnvSettings.None
                ),
                cancellationToken: this.CancellationToken()
            );

            Assert.Equal(expected: 127, actual: missing);
            Assert.Equal(expected: 143, actual: killed);
        }
        finally
        {
            Directory.Delete(path: bin, recursive: true);
        }
    }

    // What bash gave the tool: the run's mark, settings load_env_config unsets, empties or sets, and one it leaves
    private static readonly string[] Inherited =
    [
        "ORCHESTRATOR_RUN_EXEC=1",
        "DISCORD_WEBHOOK_URL=https://example.invalid",
        "KB_MCP_TOKEN=t",
        "GIT_USER_NAME=old",
        "TRUSTED_APPS=old",
        "GH_HOST=old",
        "KEEP=1",
        "_=/t/tool",
    ];

    private static EnvSettings Settings()
    {
        return new(
            WebhookUrl: "https://a"u8.ToArray(),
            Exports: [new(Name: "GH_HOST", Value: "h=1"u8.ToArray()), new(Name: "GH_TOKEN", Value: "g"u8.ToArray())],
            Sets: [new(Name: "GIT_USER_NAME", Value: "new"u8.ToArray())]
        );
    }

    // A script that records its arguments, environment and where its stdout and stderr go, then exits with status
    private async Task<string> ScriptAsync(string directory, string name, int status)
    {
        string script = Path.Combine(directory, name);
        await File.WriteAllTextAsync(
            path: script,
            contents: "#!/bin/sh\nprintf '%s\\n' \"$@\" > \"$0.args\"\n"
                + "tr '\\000' '\\n' < /proc/$$/environ > \"$0.env\"\n"
                + "readlink /proc/$$/fd/1 /proc/$$/fd/2 | cat > \"$0.fds\"\nexit "
                + status.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "\n",
            cancellationToken: this.CancellationToken()
        );
        File.SetUnixFileMode(path: script, mode: (UnixFileMode)0b111_101_101);

        return script;
    }

    internal static StartUpValues Values(string path, string checkout = "/o")
    {
        return new(
            Command: "/t/tool"u8.ToArray(),
            EnvFile: "/c/.env"u8.ToArray(),
            OneshotDirectory: "/o",
            CheckoutDirectory: checkout,
            OneshotDirectoryBytes: "/o"u8.ToArray(),
            CheckoutDirectoryBytes: Encoding.UTF8.GetBytes(checkout),
            User: "me",
            StateDirectory: "/state",
            Owner: "acme",
            Path: path,
            Home: null,
            SshAuthSock: null,
            ConfigDirectory: "/c",
            ConfigDirectoryBytes: "/c"u8.ToArray(),
            SshAuthSockBytes: null,
            BlockedSignals: 0,
            Work: "/w",
            RetentionDays: "30"
        );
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

    private static StartUpTools Tools(params string[] environment)
    {
        return new(
            getVariable: static _ => null,
            environment: () => [.. environment.Select(static e => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(e))],
            error: TextWriter.Null
        );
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

    internal static string SearchPath()
    {
        return Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";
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
