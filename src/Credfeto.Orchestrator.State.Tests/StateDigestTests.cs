using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// The digest state the parity fixture cannot hold: a FIFO where [ -f ] says there is no file (opening it would
// block), and the time zone the tool takes from the environment
[SupportedOSPlatform("linux")]
public sealed class StateDigestTests : TestBase, IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("state-digest-");

    public void Dispose()
    {
        StateWritesTree.Remove(this._root);
    }

    [Fact]
    public async Task AFifoInTheMarkersPlaceIsNoMarkerAsync()
    {
        NativeMethods.Fifo(this.Owner("last-digest-sent"));

        (int status, string printed, string error) = await this.RunAsync(args: this.Due(), timeZone: null);

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "2026-11-27\n", actual: printed);
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Fact]
    public async Task ALinkToAFifoInTheMarkersPlaceIsNoMarkerAsync()
    {
        NativeMethods.Fifo(this.Owner("fifo"));
        File.CreateSymbolicLink(path: this.Owner("last-digest-sent"), pathToTarget: "fifo");

        (int status, string printed, _) = await this.RunAsync(args: this.Due(), timeZone: null);

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "2026-11-27\n", actual: printed);
    }

    [Fact]
    public async Task AFifoNamedAsAnOldSessionDenialsFileIsKeptAsync()
    {
        NativeMethods.Fifo(this.Owner("session-denials.2020-01-01"));
        await File.WriteAllTextAsync(
            path: this.Owner("session-denials.2020-01-02"),
            contents: string.Empty,
            cancellationToken: this.CancellationToken()
        );

        (int status, string printed, string error) = await this.RunAsync(
            args: this.Command(query: "prune-session-denials", "--today", "2026-11-28", "--retention-days", "30"),
            timeZone: null
        );

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed + error);
        Assert.Equal(expected: ["session-denials.2020-01-01"], actual: this.Names());
    }

    [Theory]
    [InlineData("")]
    [InlineData("UTC")]
    [InlineData(":Europe/London")]
    public async Task TheTimeZoneComesFromTheEnvironmentAsync(string timeZone)
    {
        (int status, string printed, _) = await this.RunAsync(args: this.Due(), timeZone: timeZone);

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "2026-11-27\n", actual: printed);
    }

    [Theory]
    [InlineData("Nope/Zone", "2026-11-28", 0, "2026-11-27\n")]
    [InlineData("GMT0BST,M3.5.0/1,M10.5.0", "2026-11-28", 0, "2026-11-27\n")]
    [InlineData("America/Havana", "2026-03-08", 1, "")]
    [InlineData("America/Havana", "2026-03-09", 0, "2026-03-08\n")]
    public async Task TheTimeZoneIsReadAsGlibcReadsItAsync(
        string timeZone,
        string today,
        int expectedStatus,
        string expected
    )
    {
        (int status, string printed, string error) = await this.RunAsync(
            args: this.Command(query: "digest-due", "--today", today, "--retention-days", "30"),
            timeZone: timeZone
        );

        Assert.Equal(expected: expectedStatus, actual: status);
        Assert.Equal(expected: expected, actual: printed);
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Fact]
    public async Task TheZoneDirectoryComesFromTheEnvironmentAsync()
    {
        File.Copy(sourceFileName: "/usr/share/zoneinfo/America/Havana", destFileName: this.Owner("Here"));

        (int status, string printed, _) = await this.RunAsync(
            args: this.Command(query: "digest-due", "--today", "2026-03-08", "--retention-days", "30"),
            timeZone: "Here",
            directory: this._root.FullName
        );

        Assert.Equal(expected: StateQueries.NotFound, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed);
    }

    [Theory]
    [InlineData("en_US.UTF-8", "en_US.UTF-8", "\u0662\u0660\u0662\u0666-\u0661\u0661-\u0662\u0665\n")]
    [InlineData("en_GB.UTF-8", "en_GB.UTF-8", "\u0662\u0660\u0662\u0666-\u0661\u0661-\u0662\u0665\n")]
    [InlineData("C.UTF-8", "C.UTF-8", "2026-11-27\n")]
    [InlineData("C", "en_US.UTF-8", "2026-11-27\n")]
    [InlineData("POSIX", "POSIX", "2026-11-27\n")]
    public async Task TheLocaleDecidesWhatADigitIsAsync(string ctype, string collate, string expected)
    {
        await this.MarkerAsync("\u0662\u0660\u0662\u0666-\u0661\u0661-\u0662\u0665\n");

        (int status, string printed, string error) = await this.RunAsync(
            args: [.. this.Due(), "--ctype", ctype, "--collate", collate],
            timeZone: null
        );

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: expected, actual: printed);
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("fr_FR.UTF-8", "fr_FR.UTF-8")]
    public async Task AMarkerReadDifferentlyByAnUnknownLocaleIsRefusedAsync(string? ctype, string? collate)
    {
        await this.MarkerAsync("\u0662\u0660\u0662\u0666-\u0661\u0661-\u0662\u0665\n");
        string[] locale = ctype is null || collate is null ? [] : ["--ctype", ctype, "--collate", collate];

        (int status, string printed, string error) = await this.RunAsync(
            args: [.. this.Due(), .. locale],
            timeZone: null
        );

        Assert.Equal(expected: StateCommandRunner.Refused, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed);
        Assert.StartsWith(
            expectedStartString: "credfeto-orchestrator: state: ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AMarkerEveryLocaleReadsAlikeNeedsNoLocaleAsync()
    {
        await this.MarkerAsync(" 2026-11-25 \u00e9\n");

        (int status, string printed, _) = await this.RunAsync(args: this.Due(), timeZone: null);

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "2026-11-27\n", actual: printed);
    }

    [Fact]
    public async Task AMarkerSentTodayNeedsNoDateArithmeticAsync()
    {
        await File.WriteAllTextAsync(
            path: this.Owner("last-digest-sent"),
            contents: "2026-11-28\n",
            cancellationToken: this.CancellationToken()
        );

        (int status, string printed, string error) = await this.RunAsync(
            args: this.Command(query: "digest-due", "--today", "2026-11-28", "--retention-days", "not a number"),
            timeZone: "Nope/Zone"
        );

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed + error);
    }

    private Task MarkerAsync(string content)
    {
        return File.WriteAllTextAsync(
            path: this.Owner("last-digest-sent"),
            contents: content,
            cancellationToken: this.CancellationToken()
        );
    }

    private string[] Due()
    {
        return this.Command(query: "digest-due", "--today", "2026-11-28", "--retention-days", "30");
    }

    private string[] Command(string query, params string[] options)
    {
        return ["state", query, "--state-dir", this._root.Parent!.FullName, "--owner", this._root.Name, .. options];
    }

    private string Owner(string name)
    {
        return this._root.FullName + "/" + name;
    }

    private string[] Names()
    {
        return [.. this._root.EnumerateFileSystemInfos().Select(entry => entry.Name).Order(StringComparer.Ordinal)];
    }

    private async Task<(int Status, string Printed, string Error)> RunAsync(
        string[] args,
        string? timeZone,
        string? directory = null
    )
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using MemoryStream output = new();
        StateCommandRunner runner = new(
            queries: new StateQueries(TimeProvider.System),
            input: () => Stream.Null,
            environment: name =>
                name switch
                {
                    "TZ" => timeZone,
                    "TZDIR" => directory,
                    _ => null,
                }
        );

        int status = await runner.RunAsync(
            args: args,
            output: output,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        return (status, Encoding.UTF8.GetString(output.ToArray()), error.ToString());
    }
}
