using System;
using System.Globalization;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// What the parity fixture does not reach: the load's clock and TTL (integers as bash prints them, else a usage
// error), files bash reads in ways worth pinning (load_project_cache's jq programs over every JSON text, $(...) and
// read), the save through the runner, and stdin or a stamp bash cannot send, which the save refuses
[SupportedOSPlatform("linux")]
public sealed class ProjectCacheTests : TestBase
{
    private const string FRESH =
        "{\"repo\":\"o/r\",\"project_id\":\"P\",\"status_field_id\":\"F\",\"option_ids\":{\"a\":\"1\"},"
        + "\"cache_version\":\"2\",\"cached_at\":1000}\n";

    private const string PREFIX =
        "{\"repo\":\"o/r\",\"project_id\":\"P\",\"status_field_id\":\"F\",\"cache_version\":\"2\"";

    private const string NUL_IN_PROJECT_ID =
        "warning: ignored a NUL byte in what jq printed for .project_id, as bash's $(...) does";

    [Theory]
    [InlineData("1100", "3600", StateQueries.Answered)]
    [InlineData("1100", "99", StateQueries.NotFound)]
    [InlineData("4600", "3600", StateQueries.Answered)]
    [InlineData("4601", "3600", StateQueries.NotFound)]
    [InlineData("0", "0", StateQueries.Answered)]
    [InlineData("-1", "3600", StateQueries.Answered)]
    [InlineData("1100", "-1", StateQueries.NotFound)]
    [InlineData("-9223372036854775808", "0", StateQueries.NotFound)]
    [InlineData("-9223372036854775808", "9223372036854775807", StateQueries.Answered)]
    [InlineData("9223372036854775807", "-9223372036854775808", StateQueries.NotFound)]
    [InlineData("01100", "3600", StateCommandRunner.Usage)]
    [InlineData("1100", "0x10", StateCommandRunner.Usage)]
    [InlineData("-0", "3600", StateCommandRunner.Usage)]
    [InlineData("+1100", "3600", StateCommandRunner.Usage)]
    [InlineData("", "3600", StateCommandRunner.Usage)]
    [InlineData("1100", " 3600", StateCommandRunner.Usage)]
    [InlineData("1100", "3600\n", StateCommandRunner.Usage)]
    [InlineData("9223372036854775808", "3600", StateCommandRunner.Usage)]
    [InlineData("1100", "-9223372036854775809", StateCommandRunner.Usage)]
    [InlineData("1100", "\u0663", StateCommandRunner.Usage)]
    public async Task TheClockAndTtlAreIntegersAsBashPrintsThemAsync(string now, string ttl, int expected)
    {
        (int status, byte[] printed, _) = await this.LoadAsync(content: FRESH, now: now, ttl: ttl);

        Assert.Equal(expected: expected, actual: status);

        if (status == StateQueries.Answered)
        {
            Assert.Equal(expected: "\nP\nF\na\n1\n", actual: Encoding.UTF8.GetString(printed));
        }
        else
        {
            Assert.Empty(printed);
        }
    }

    // cached_at as bash's arithmetic reads it: octal after a leading 0, decimal wrapping modulo 2^64, the age worked
    // out in 64 bits
    [Theory]
    [InlineData("\"0777\"", "4111", StateQueries.Answered)]
    [InlineData("\"0777\"", "4112", StateQueries.NotFound)]
    [InlineData("\"00\"", "3600", StateQueries.Answered)]
    [InlineData("\"0\"", "3601", StateQueries.NotFound)]
    [InlineData("\"99999999999999999999\"", "7766279631452245519", StateQueries.Answered)]
    [InlineData("\"99999999999999999999\"", "7766279631452245520", StateQueries.NotFound)]
    [InlineData("\"18446744073709551615\"", "3599", StateQueries.Answered)]
    [InlineData("\"18446744073709551615\"", "3600", StateQueries.NotFound)]
    [InlineData("\"01777777777777777777777\"", "3599", StateQueries.Answered)]
    [InlineData("\"01777777777777777777777\"", "3600", StateQueries.NotFound)]
    [InlineData("9223372036854775807", "-9223372036854775808", StateQueries.Answered)]
    [InlineData("\"9223372036854775808\"", "9223372036854775807", StateQueries.Answered)]
    [InlineData("\"9223372036854775808\"", "-1", StateQueries.NotFound)]
    public async Task TheStampIsReadAsBashArithmeticReadsItAsync(string cachedAt, string now, int expected)
    {
        (int status, _, string error) = await this.LoadAsync(
            content: PREFIX + ",\"cached_at\":" + cachedAt + "}",
            now: now,
            ttl: "3600"
        );

        Assert.Equal(expected: expected, actual: status);
        Assert.Equal(expected: string.Empty, actual: error);
    }

    // Each case: the file (each character a byte, as Latin-1), then the answer (empty for a miss) and stderr's line
    // after the prefix
    [Theory]
    [InlineData(PREFIX + ",\"cached_at\":\"01750\",\"option_ids\":{\"a\":\"1\"}}", "\nP\nF\na\n1\n", "")]
    [InlineData(PREFIX + ",\"cached_at\":\"18446744073709552616\"}", "\nP\nF\n", "")]
    [InlineData(
        PREFIX + ",\"cached_at\":\"0128\"}",
        "",
        "((: 0128: value too great for base (error token is \"0128\")"
    )]
    [InlineData("{\"repo\":\"x\",\"cached_at\":\"09\"}", "", "")]
    [InlineData(PREFIX + ",\"cached_at\":\"\\u0661\"}", "", "")]
    [InlineData(PREFIX + ",\"cached_at\":\"1000\\n\"}", "\nP\nF\n", "")]
    [InlineData(PREFIX + ",\"cached_at\":1E+3}", "", "")]
    [InlineData(PREFIX + ",\"cached_at\":00001000}", "\nP\nF\n", "")]
    [InlineData("\u00ef\u00bb\u00bf" + PREFIX + ",\"cached_at\":1000}", "\nP\nF\n", "")]
    [InlineData("\u00ef" + PREFIX + ",\"cached_at\":1000}", "", "")]
    [InlineData(
        PREFIX + ",\"cached_at\":1000}\0\n",
        "\nP\nF\n",
        "warning: ignored a NUL byte in @FILE@, as bash's command substitution does"
    )]
    [InlineData(PREFIX + ",\"cached_at\":1000} null [1] \"s\"", "\nP\nF\n", "")]
    [InlineData(PREFIX + ",\"cached_at\":1000}" + PREFIX + ",\"cached_at\":1000}", "", "")]
    [InlineData(PREFIX + ",\"cached_at\":1000} {\"option_ids\":{\"b\":2}} {", "\nP\nF\nb\n2\n", "")]
    [InlineData(
        "{\"cached_at\":1000}{\"repo\":\"o/r\"}{\"cache_version\":2}{\"project_id\":\"P\",\"status_field_id\":\"F\"}",
        "\nP\nF\n",
        ""
    )]
    [InlineData(PREFIX + ",\"cached_at\":1000,\"repo\":\"o/r\\n\\n\"}", "\nP\nF\n", "")]
    [InlineData(
        PREFIX + ",\"cached_at\":1000,\"project_id\":\"a\\\\b\\nc\\u0000\\n\"}",
        "\na\\\\b\\nc\nF\n",
        NUL_IN_PROJECT_ID
    )]
    [InlineData(
        PREFIX + ",\"cached_at\":1000,\"project_id\":{\"x\":[1,\"\\t\"]}}",
        "\n{\\n  \"x\": [\\n    1,\\n    \"\\\\t\"\\n  ]\\n}\nF\n",
        ""
    )]
    [InlineData(PREFIX + ",\"cached_at\":1000,\"project_id\":\"\\u0000\"}", "", NUL_IN_PROJECT_ID)]
    [InlineData(
        PREFIX
            + ",\"cached_at\":1000,\"option_ids\":"
            + "{\"\\tx\":\"\\t1\\t2\\t\\t\",\"\":\"e\",\"\\t\":\"z\",\"a\\nb\":\"c\\nd\"}}",
        "\nP\nF\nx\n1\t2\ne\n\nz\n\na\n\nb\nc\nd\n\n",
        ""
    )]
    [InlineData(
        PREFIX + ",\"cached_at\":1000,\"option_ids\":{\"a\":1,\"b\":null,\"c\":[true],\"d\":{\"e\":1.0},\"a\":\"x\"}}",
        "\nP\nF\na\nx\nb\nnull\nc\n[true]\nd\n{\"e\":1.0}\n",
        ""
    )]
    [InlineData(PREFIX + ",\"cached_at\":1000,\"option_ids\":[\"x\",2]}", "\nP\nF\n0\nx\n1\n2\n", "")]
    [InlineData(PREFIX + ",\"cached_at\":1000,\"option_ids\":\"x\"}", "\nP\nF\n", "")]
    [InlineData(
        PREFIX + ",\"cached_at\":1000,\"option_ids\":{\"\\u0000a\\u0001\":\"\\u007f\\u0001\\t\"}}",
        "\nP\nF\na\u0001\n\u007f\u0001\n",
        ""
    )]
    [InlineData(PREFIX + ",\"cached_at\":1000,\"project_id\":\"\u00ff\\udc00\"}", "\n\ufffd\ufffd\nF\n", "")]
    [InlineData(PREFIX + ",\"cached_at\":1000,\"project_id\":\"\\ud800\"}", "", "")]
    public async Task TheLoadReadsTheFileAsBashDoesAsync(string content, string answer, string error)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-");

        try
        {
            string path = ProjectCache.FilePath(root.FullName);
            await File.WriteAllBytesAsync(
                path: path,
                bytes: Encoding.Latin1.GetBytes(content),
                cancellationToken: this.CancellationToken()
            );

            (int status, byte[] printed, string printedError) = await this.LoadAsync(
                root: root,
                now: "1100",
                ttl: "3600"
            );

            Assert.Equal(expected: answer.Length == 0 ? StateQueries.NotFound : StateQueries.Answered, actual: status);
            Assert.Equal(expected: answer, actual: Encoding.UTF8.GetString(printed));
            Assert.Equal(
                expected: error.Length == 0
                    ? string.Empty
                    : "credfeto-orchestrator: state: "
                        + error.Replace(oldValue: "@FILE@", newValue: path, comparisonType: StringComparison.Ordinal)
                        + "\n",
                actual: printedError.ReplaceLineEndings("\n")
            );
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ADirectoryAFifoAndAMissingFileAreMissesAsync()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-");

        try
        {
            string path = ProjectCache.FilePath(root.FullName);
            Assert.Equal(expected: StateQueries.NotFound, actual: await this.LoadStatusAsync(root));

            Directory.CreateDirectory(path);
            Assert.Equal(expected: StateQueries.NotFound, actual: await this.LoadStatusAsync(root));
            Directory.Delete(path);

            NativeMethods.Fifo(path);
            Assert.Equal(expected: StateQueries.NotFound, actual: await this.LoadStatusAsync(root));
            File.Delete(path);

            await File.WriteAllTextAsync(
                path: root.FullName + "/target",
                contents: FRESH,
                cancellationToken: this.CancellationToken()
            );
            File.CreateSymbolicLink(path: path, pathToTarget: "target");
            Assert.Equal(expected: StateQueries.Answered, actual: await this.LoadStatusAsync(root));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    // jq's parser holds at most 10000 arrays, objects and object keys open at once: the root object and its key, the
    // options and the option's key leave room for 9996 arrays; a second text nested deeper is a parse error after the
    // first, so only its options are lost
    [Theory]
    [InlineData(9996, true)]
    [InlineData(9997, false)]
    public async Task OptionsNestedAsDeepAsJqReadsAreAnsweredAsync(int depth, bool read)
    {
        string nested = new string(c: '[', count: depth) + new string(c: ']', count: depth);
        string content = PREFIX + ",\"cached_at\":1000}{\"option_ids\":{\"a\":" + nested + "}}";
        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-");

        try
        {
            await File.WriteAllTextAsync(
                path: ProjectCache.FilePath(root.FullName),
                contents: content,
                cancellationToken: this.CancellationToken()
            );

            (int status, byte[] printed, _) = await this.LoadAsync(root: root, now: "1100", ttl: "3600");

            Assert.Equal(expected: StateQueries.Answered, actual: status);
            Assert.Equal(
                expected: "\nP\nF\n" + (read ? "a\n" + nested + "\n" : string.Empty),
                actual: Encoding.UTF8.GetString(printed)
            );
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("", "1000", "{}")]
    [InlineData("b\t2\na\t1\n", "1000", "{\n    \"b\": \"2\",\n    \"a\": \"1\"\n  }")]
    [InlineData("a\t\n", "0", "{\n    \"a\": \"\"\n  }")]
    public async Task TheSaveWritesWhatJqWritesAsync(string lines, string cachedAt, string options)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-");

        try
        {
            (int status, _, string error) = await this.SaveAsync(root: root, lines: lines, cachedAt: cachedAt);

            Assert.Equal(expected: StateQueries.Answered, actual: status);
            Assert.Equal(expected: string.Empty, actual: error);
            Assert.Equal(
                expected: "{\n  \"repo\": \"o/r\",\n  \"project_id\": \"P\",\n  \"status_field_id\": \"F\",\n  \"option_ids\": "
                    + options
                    + ",\n  \"cache_version\": \"2\",\n  \"cached_at\": "
                    + cachedAt
                    + "\n}\n",
                actual: await File.ReadAllTextAsync(
                    path: ProjectCache.FilePath(root.FullName),
                    cancellationToken: this.CancellationToken()
                )
            );
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("a\t1", "1000")]
    [InlineData("a\t1\n\n", "1000")]
    [InlineData("a1\n", "1000")]
    [InlineData("\t1\n", "1000")]
    [InlineData("a\t1\t2\n", "1000")]
    [InlineData("a\t1\na\t2\n", "1000")]
    [InlineData("a\t1\n", "01000")]
    [InlineData("a\t1\n", "1e3")]
    [InlineData("a\t1\n", "")]
    public async Task OptionLinesOrAStampBashWouldNotPassAreRefusedAsync(string lines, string cachedAt)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-");

        try
        {
            (int status, _, _) = await this.SaveAsync(root: root, lines: lines, cachedAt: cachedAt);

            Assert.Equal(expected: StateCommandRunner.Refused, actual: status);
            Assert.False(
                condition: File.Exists(ProjectCache.FilePath(root.FullName)),
                userMessage: "a refused save wrote the file"
            );
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task OptionBytesThatAreNotUtf8AreReadAsJqReadsThemAsync()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-");

        try
        {
            (int status, _, string error) = await this.RunSaveAsync(
                root: root,
                input: [(byte)'a', (byte)'\t', 0xFF, (byte)'\n'],
                cachedAt: "1000"
            );

            Assert.Equal(expected: StateQueries.Answered, actual: status);
            Assert.Equal(expected: string.Empty, actual: error);
            Assert.Contains(
                expectedSubstring: "\"option_ids\": {\n    \"a\": \"\uFFFD\"\n  },",
                actualString: await File.ReadAllTextAsync(
                    path: ProjectCache.FilePath(root.FullName),
                    cancellationToken: this.CancellationToken()
                ),
                comparisonType: StringComparison.Ordinal
            );
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private async Task<(int Status, byte[] Printed, string Error)> LoadAsync(string content, string now, string ttl)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-");

        try
        {
            await File.WriteAllTextAsync(
                path: ProjectCache.FilePath(root.FullName),
                contents: content,
                cancellationToken: this.CancellationToken()
            );

            return await this.LoadAsync(root: root, now: now, ttl: ttl);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private async Task<int> LoadStatusAsync(DirectoryInfo root)
    {
        (int status, _, _) = await this.LoadAsync(root: root, now: "0", ttl: "0");

        return status;
    }

    private Task<(int Status, byte[] Printed, string Error)> LoadAsync(DirectoryInfo root, string now, string ttl)
    {
        return this.RunAsync(
            args:
            [
                "state",
                "project-cache",
                "--session-dir",
                root.FullName,
                "--repo",
                "o/r",
                "--cache-version",
                "2",
                "--ttl",
                ttl,
                "--now",
                now,
            ],
            input: []
        );
    }

    private Task<(int Status, byte[] Printed, string Error)> SaveAsync(
        DirectoryInfo root,
        string lines,
        string cachedAt
    )
    {
        return this.RunSaveAsync(root: root, input: Encoding.UTF8.GetBytes(lines), cachedAt: cachedAt);
    }

    private Task<(int Status, byte[] Printed, string Error)> RunSaveAsync(
        DirectoryInfo root,
        byte[] input,
        string cachedAt
    )
    {
        return this.RunAsync(
            args:
            [
                "state",
                "save-project-cache",
                "--session-dir",
                root.FullName,
                "--repo",
                "o/r",
                "--project-id",
                "P",
                "--status-field-id",
                "F",
                "--cache-version",
                "2",
                "--cached-at",
                cachedAt,
            ],
            input: input
        );
    }

    private async Task<(int Status, byte[] Printed, string Error)> RunAsync(string[] args, byte[] input)
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using MemoryStream output = new();
        StateCommandRunner runner = new(queries: new StateQueries(TimeProvider.System), input: () =>
            new MemoryStream(input)
        );
        int status = await runner.RunAsync(
            args: args,
            output: output,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        return (status, output.ToArray(), error.ToString());
    }
}
