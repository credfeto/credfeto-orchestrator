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
        string output = Path.Combine(AppContext.BaseDirectory, "s115-" + Guid.NewGuid().ToString("N"));
        StartUpTools tools = new(getVariable: static _ => null, environment: static () => [], error: TextWriter.Null);

        try
        {
            int input = tools.OpenHereString(content: "a\nb\nc\n"u8, settings: EnvSettings.None);
            byte[]? first = tools.ReadHereStringLine(input);
            int status = await tools.CommandAsync(
                command: new(
                    Name: "sh",
                    Arguments:
                    [
                        "-c"u8.ToArray(),
                        "read -r x && printf '%s' \"$x\" > \"$1\""u8.ToArray(),
                        "sh"u8.ToArray(),
                        Encoding.UTF8.GetBytes(output),
                    ],
                    DiscardOutput: false,
                    Values: Values(command: "/nonexistent-s115/tool"),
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
            Assert.Equal(
                expected: "b",
                actual: await File.ReadAllTextAsync(path: output, cancellationToken: this.CancellationToken())
            );
            Assert.Equal(expected: "c", actual: Encoding.UTF8.GetString(last!));
            Assert.Null(end);
        }
        finally
        {
            File.Delete(output);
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

    // The pipe's capacity is the test's answer, not the host's (one page once the user is over pipe-user-pages-soft),
    // so each case is a pipe or a file whatever else runs; every pipe case fits in one page
    [Theory]
    [InlineData(4, 4, "pipe")]
    [InlineData(4, 3, "unlinked file")]
    [InlineData(65537, int.MaxValue, "unlinked file")]
    public static void AHereStringThePipeCannotHoldIsAnUnlinkedFileInTmpdir(int length, int capacity, string carrier)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "s115-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            StartUpTools tools = new(
                getVariable: static _ => null,
                environment: () => [Encoding.UTF8.GetBytes("TMPDIR=" + directory)],
                error: TextWriter.Null
            )
            {
                PipeCapacity = _ => capacity,
            };

            int input = tools.OpenHereString(content: Content(length), settings: EnvSettings.None);
            string held = Carrier(descriptor: input, directory: directory);
            byte[]? line = tools.ReadHereStringLine(input);
            tools.CloseHereString(input);

            Assert.Equal(expected: carrier, actual: held);
            Assert.Empty(Directory.GetFileSystemEntries(directory));
            Assert.Equal(expected: length - 1, actual: line!.Length);
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    // With the kernel's own pipe capacity the carrier depends on the host, so only what the loop reads is checked
    [Theory]
    [InlineData(65536)]
    [InlineData(65537)]
    public static void AHereStringIsReadBackWhicheverCarrierHoldsIt(int length)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "s115-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            byte[] content = Content(length);
            content[0] = 0;
            content[1] = (byte)'\n';
            StartUpTools tools = new(
                getVariable: static _ => null,
                environment: () => [Encoding.UTF8.GetBytes("TMPDIR=" + directory)],
                error: TextWriter.Null
            );

            int input = tools.OpenHereString(content: content, settings: EnvSettings.None);
            byte[]? first = tools.ReadHereStringLine(input);
            byte[]? second = tools.ReadHereStringLine(input);
            byte[]? end = tools.ReadHereStringLine(input);
            tools.CloseHereString(input);

            Assert.Empty(first!);
            Assert.Equal(expected: length - 3, actual: second!.Length);
            Assert.Null(end);
            Assert.Empty(Directory.GetFileSystemEntries(directory));
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("/nonexistent-s115")]
    [InlineData("/proc")]
    [InlineData("")]
    public static void ATmpdirThatIsNotAWritableDirectoryMeansTmp(string tmpdir)
    {
        StartUpTools tools = new(
            getVariable: static _ => null,
            environment: () => [Encoding.UTF8.GetBytes("TMPDIR=" + tmpdir)],
            error: TextWriter.Null
        )
        {
            PipeCapacity = static _ => 0,
        };

        int input = tools.OpenHereString(content: "a\n"u8, settings: EnvSettings.None);
        string held = Carrier(descriptor: input, directory: "/tmp");
        tools.CloseHereString(input);

        Assert.Equal(expected: "unlinked file", actual: held);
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

    // A run of x ending in a newline
    private static byte[] Content(int length)
    {
        byte[] content = new byte[length];
        Array.Fill(array: content, value: (byte)'x');
        content[^1] = (byte)'\n';

        return content;
    }

    // What the descriptor reads: "pipe", "unlinked file" for an sh-thd file in directory that is gone, else its link
    private static string Carrier(int descriptor, string directory)
    {
        string target = new FileInfo("/proc/self/fd/" + descriptor.ToString(CultureInfo.InvariantCulture)).LinkTarget
            ?? string.Empty;

        if (target.StartsWith(value: "pipe:[", comparisonType: StringComparison.Ordinal))
        {
            return "pipe";
        }

        return
            target.StartsWith(value: directory + "/sh-thd.", comparisonType: StringComparison.Ordinal)
            && target.EndsWith(value: " (deleted)", comparisonType: StringComparison.Ordinal)
            ? "unlinked file"
            : target;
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
