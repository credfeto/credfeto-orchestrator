using System;
using System.Globalization;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The tool run as a process for the GitHub steps (slice 115 of ~122), and bash's =~ through glibc, for real
[SupportedOSPlatform("linux")]
public sealed class StartUpToolsReadTests : TestBase
{
    [Fact]
    public async Task TheToolIsRunAsLibGithubRanItAsync()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "s115-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            string tool = Path.Combine(directory, "tool");
            await File.WriteAllTextAsync(
                path: tool,
                contents: "#!/bin/sh\nprintf '%s|' \"$0\" \"$@\" \"$ORCHESTRATOR_CFWF_MCP_URL\" "
                    + "\"$(grep -z '^_=' /proc/$$/environ | tr -d '\\000')\" \"$KEPT\" "
                    + "\"$(readlink /proc/$$/fd/0)\" \"$(readlink /proc/$$/fd/2)\"\nprintf 'oops' >&2\nexit 3\n",
                cancellationToken: this.CancellationToken()
            );
            File.SetUnixFileMode(path: tool, mode: UnixFileMode.UserRead | UnixFileMode.UserExecute);
            StartUpTools tools = new(
                getVariable: static _ => null,
                environment: static () =>
                    ["KEPT=yes"u8.ToArray(), "ORCHESTRATOR_CFWF_MCP_URL=old"u8.ToArray(), "SHLVL=1"u8.ToArray()],
                error: TextWriter.Null
            );

            ToolAnswer answer = await tools.ToolReadAsync(
                arguments: ["github"u8.ToArray(), "whoami"u8.ToArray(), "a b"u8.ToArray(), Array.Empty<byte>()],
                values: Values(command: tool) with
                {
                    McpUrl = "https://mcp/mcp"u8.ToArray(),
                },
                settings: EnvSettings.None,
                cancellationToken: this.CancellationToken()
            );

            Assert.Equal(expected: 3, actual: answer.Status);
            Assert.Equal(
                expected: tool
                    + "|github|whoami|a b||https://mcp/mcp|_="
                    + tool
                    + "|yes|/dev/null|"
                    + new FileInfo("/proc/self/fd/2").LinkTarget
                    + "|",
                actual: Encoding.UTF8.GetString(answer.Output.Span)
            );
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    [Fact]
    public async Task TheToolsAnswerReplacesTheFileAsLibGithubRedirectedItAsync()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "s116-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            string tool = Path.Combine(directory, "tool");
            string answer = Path.Combine(directory, "answer");
            await File.WriteAllTextAsync(
                path: tool,
                contents: "#!/bin/sh\nprintf '%s|' \"$@\" \"$ORCHESTRATOR_CFWF_MCP_URL\" \"$KEPT\" "
                    + "\"$(readlink /proc/$$/fd/0)\"\nexit 4\n",
                cancellationToken: this.CancellationToken()
            );
            File.SetUnixFileMode(path: tool, mode: UnixFileMode.UserRead | UnixFileMode.UserExecute);
            await File.WriteAllTextAsync(
                path: answer,
                contents: new string(c: 'x', count: 4096),
                cancellationToken: this.CancellationToken()
            );
            StartUpTools tools = new(
                getVariable: static _ => null,
                environment: static () => ["KEPT=yes"u8.ToArray(), "ORCHESTRATOR_CFWF_MCP_URL=old"u8.ToArray()],
                error: TextWriter.Null
            );

            int status = await tools.ToolToFileAsync(
                arguments: ["discovery"u8.ToArray(), "work-queue"u8.ToArray(), "a b"u8.ToArray()],
                values: Values(command: tool) with
                {
                    McpUrl = "https://mcp/mcp"u8.ToArray(),
                },
                settings: EnvSettings.None,
                path: Encoding.UTF8.GetBytes(answer),
                cancellationToken: this.CancellationToken()
            );

            Assert.Equal(expected: 4, actual: status);
            Assert.Equal(
                expected: "discovery|work-queue|a b|https://mcp/mcp|yes|/dev/null|",
                actual: await File.ReadAllTextAsync(path: answer, cancellationToken: this.CancellationToken())
            );
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    [Fact]
    public async Task AnAnswerFileThatCannotBeOpenedRunsNothingAsync()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "s116-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            string tool = Path.Combine(directory, "tool");
            string ran = Path.Combine(directory, "ran");
            await File.WriteAllTextAsync(
                path: tool,
                contents: "#!/bin/sh\n: > '" + ran + "'\n",
                cancellationToken: this.CancellationToken()
            );
            File.SetUnixFileMode(path: tool, mode: UnixFileMode.UserRead | UnixFileMode.UserExecute);
            StartUpTools tools = new(
                getVariable: static _ => null,
                environment: static () => [],
                error: TextWriter.Null
            );

            int status = await tools.ToolToFileAsync(
                arguments: ["discovery"u8.ToArray(), "work-queue"u8.ToArray()],
                values: Values(command: tool),
                settings: EnvSettings.None,
                path: Encoding.UTF8.GetBytes(Path.Combine(directory, "missing", "answer")),
                cancellationToken: this.CancellationToken()
            );

            Assert.Equal(expected: 1, actual: status);
            Assert.False(condition: File.Exists(ran), userMessage: "the tool did not run");
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    [Fact]
    public async Task AToolThatIsNotThereCannotBeFoundAsync()
    {
        StartUpTools tools = new(getVariable: static _ => null, environment: static () => [], error: TextWriter.Null);

        ToolAnswer answer = await tools.ToolReadAsync(
            arguments: ["github"u8.ToArray(), "whoami"u8.ToArray()],
            values: Values(command: "/nonexistent-s115/tool"),
            settings: EnvSettings.None,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 127, actual: answer.Status);
        Assert.True(condition: answer.Output.IsEmpty, userMessage: "nothing printed");
    }

    [Fact]
    public async Task ACommandInTheLoopReadsTheRestOfTheHereStringAsync()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "s115-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            string reader = Path.Combine(directory, "reader");
            await File.WriteAllTextAsync(
                path: reader,
                contents: "#!/bin/sh\nread -r x\nprintf '%s|%s' \"$x\" \"$(readlink /proc/$$/fd/0)\" > \"$1\"\n",
                cancellationToken: this.CancellationToken()
            );
            File.SetUnixFileMode(path: reader, mode: UnixFileMode.UserRead | UnixFileMode.UserExecute);
            StartUpTools tools = new(
                getVariable: static _ => null,
                environment: static () => [],
                error: TextWriter.Null
            );
            string output = Path.Combine(directory, "out");

            int input = tools.OpenHereString(content: "a\nb\nc\n"u8, settings: EnvSettings.None);
            byte[]? first = tools.ReadHereStringLine(input);
            int status = await tools.CommandAsync(
                command: new(
                    Name: "reader",
                    Arguments: [Encoding.UTF8.GetBytes(output)],
                    DiscardOutput: false,
                    Values: Values(command: reader) with
                    {
                        Path = directory,
                    },
                    Settings: EnvSettings.None
                )
                {
                    Input = input,
                },
                cancellationToken: this.CancellationToken()
            );
            byte[]? last = tools.ReadHereStringLine(input);
            byte[]? end = tools.ReadHereStringLine(input);
            tools.CloseHereString(input);

            Assert.Equal(expected: 0, actual: status);
            Assert.Equal(expected: "a", actual: Encoding.UTF8.GetString(first!));
            Assert.StartsWith(
                expectedStartString: "b|pipe:[",
                actualString: await File.ReadAllTextAsync(path: output, cancellationToken: this.CancellationToken()),
                comparisonType: StringComparison.Ordinal
            );
            Assert.Equal(expected: "c", actual: Encoding.UTF8.GetString(last!));
            Assert.Null(end);
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    [Fact]
    public static void AVariableGivenTwiceIsTheLastAsBashKeepsIt()
    {
        StartUpTools tools = new(
            getVariable: static _ => null,
            environment: static () => ["_GH_ME=first"u8.ToArray(), "X=1"u8.ToArray(), "_GH_ME=last"u8.ToArray()],
            error: TextWriter.Null
        );

        Assert.Equal(expected: "last", actual: Encoding.UTF8.GetString(tools.VariableBytes("_GH_ME")!.Value.Span));
        Assert.Null(tools.VariableBytes("_GH"));
    }

    [Fact]
    public static void ALastLineWithoutANewlineEndsTheLoop()
    {
        StartUpTools tools = new(getVariable: static _ => null, environment: static () => [], error: TextWriter.Null);

        int input = tools.OpenHereString(content: "a\nb"u8, settings: EnvSettings.None);
        byte[]? first = tools.ReadHereStringLine(input);
        byte[]? end = tools.ReadHereStringLine(input);
        tools.CloseHereString(input);

        Assert.Equal(expected: "a", actual: Encoding.UTF8.GetString(first!));
        Assert.Null(end);
    }

    [Theory]
    [InlineData("/nonexistent-s115")]
    [InlineData("/proc")]
    [InlineData("")]
    public static void ATmpdirThatIsNotAWritableDirectoryMeansTmp(string tmpdir)
    {
        byte[] content = new byte[65537];
        Array.Fill(array: content, value: (byte)'\n');
        StartUpTools tools = new(
            getVariable: static _ => null,
            environment: () => [Encoding.UTF8.GetBytes("TMPDIR=" + tmpdir)],
            error: TextWriter.Null
        );

        int input = tools.OpenHereString(content: content, settings: EnvSettings.None);
        string target = new FileInfo("/proc/self/fd/" + input.ToString(CultureInfo.InvariantCulture)).LinkTarget
            ?? string.Empty;
        tools.CloseHereString(input);

        Assert.StartsWith(
            expectedStartString: "/tmp/sh-thd.",
            actualString: target,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(65536, false)]
    [InlineData(65537, true)]
    public static void AHereStringAboveThePipesSizeIsAnUnlinkedFileInTmpdir(int length, bool file)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "s115-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            byte[] content = new byte[length];
            Array.Fill(array: content, value: (byte)'x');
            content[0] = 0;
            content[1] = (byte)'\n';
            content[^1] = (byte)'\n';
            StartUpTools tools = new(
                getVariable: static _ => null,
                environment: () => [Encoding.UTF8.GetBytes("TMPDIR=" + directory)],
                error: TextWriter.Null
            );

            int input = tools.OpenHereString(content: content, settings: EnvSettings.None);
            string target = new FileInfo("/proc/self/fd/" + input.ToString(CultureInfo.InvariantCulture)).LinkTarget
                ?? string.Empty;
            byte[]? first = tools.ReadHereStringLine(input);
            byte[]? second = tools.ReadHereStringLine(input);
            byte[]? end = tools.ReadHereStringLine(input);
            tools.CloseHereString(input);

            Assert.Equal(
                expected: file,
                actual: target.StartsWith(value: directory + "/sh-thd.", comparisonType: StringComparison.Ordinal)
                    && target.EndsWith(value: " (deleted)", comparisonType: StringComparison.Ordinal)
            );
            Assert.Equal(
                expected: !file,
                actual: target.StartsWith(value: "pipe:", comparisonType: StringComparison.Ordinal)
            );
            Assert.Empty(Directory.GetFileSystemEntries(directory));
            Assert.Empty(first!);
            Assert.Equal(expected: length - 3, actual: second!.Length);
            Assert.Null(end);
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("^[0-9]+$", "123", true)]
    [InlineData("^[0-9]+$", "0", true)]
    [InlineData("^[0-9]+$", "", false)]
    [InlineData("^[0-9]+$", "12a", false)]
    [InlineData("^[0-9]+$", "1\n2", false)]
    [InlineData("^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$", "acme/a.b_c-d", true)]
    [InlineData("^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$", "a-b/c", true)]
    [InlineData("^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$", "a_b/c", false)]
    [InlineData("^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$", "a/b/c", false)]
    [InlineData("^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$", "a b/c", false)]
    [InlineData("[", "[", false)]
    public static void TheShellsRegexMatchesAsGlibcDoes(string pattern, string text, bool matches)
    {
        StartUpTools tools = new(getVariable: static _ => null, environment: static () => [], error: TextWriter.Null);

        Assert.Equal(
            expected: matches,
            actual: tools.Matches(pattern: Encoding.UTF8.GetBytes(pattern), text: Encoding.UTF8.GetBytes(text))
        );
    }

    private static StartUpValues Values(string command)
    {
        return new(
            Command: Encoding.UTF8.GetBytes(command),
            EnvFile: "/c/.env"u8.ToArray(),
            OneshotDirectory: "/o",
            CheckoutDirectory: "/o",
            OneshotDirectoryBytes: "/o"u8.ToArray(),
            CheckoutDirectoryBytes: "/o"u8.ToArray(),
            User: "me",
            StateDirectory: "/state",
            Owner: "acme",
            Path: "/usr/bin:/bin",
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
}
