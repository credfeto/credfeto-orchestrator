using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// What the parity fixture does not reach: arguments bash never gives (a clock or TTL that is not a plain number) and
// option lines on stdin that are not what _wf_assoc_to_lines prints, each refused, so bash answers or writes instead
public sealed class ProjectCacheTests : TestBase
{
    private const string FRESH =
        "{\"repo\":\"o/r\",\"project_id\":\"P\",\"status_field_id\":\"F\",\"option_ids\":{\"a\":\"1\"},"
        + "\"cache_version\":\"2\",\"cached_at\":1000}\n";

    [Theory]
    [InlineData("1100", "3600", StateQueries.Answered)]
    [InlineData("1100", "99", StateQueries.NotFound)]
    [InlineData("0", "0", StateQueries.Answered)]
    [InlineData("01100", "3600", StateCommandRunner.Refused)]
    [InlineData("1100", "0x10", StateCommandRunner.Refused)]
    [InlineData("-1", "3600", StateCommandRunner.Refused)]
    [InlineData("", "3600", StateCommandRunner.Refused)]
    [InlineData("1100", "1000000000000000", StateCommandRunner.Refused)]
    [InlineData("1100", " 3600", StateCommandRunner.Refused)]
    public async Task TheClockAndTtlArePlainNumbersAsync(string now, string ttl, int expected)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-");

        try
        {
            await File.WriteAllTextAsync(
                path: ProjectCache.FilePath(root.FullName),
                contents: FRESH,
                cancellationToken: this.CancellationToken()
            );

            (int status, byte[] printed, _) = await this.RunAsync(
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

            Assert.Equal(expected: expected, actual: status);

            if (status == StateQueries.Answered)
            {
                Assert.Equal(expected: "P\nF\na\t1\n", actual: Encoding.UTF8.GetString(printed));
            }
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
    public async Task OptionLinesThatAreNotUtf8AreRefusedAsync()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-");

        try
        {
            (int status, _, _) = await this.RunSaveAsync(
                root: root,
                input: [(byte)'a', (byte)'\t', 0xFF, (byte)'\n'],
                cachedAt: "1000"
            );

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
