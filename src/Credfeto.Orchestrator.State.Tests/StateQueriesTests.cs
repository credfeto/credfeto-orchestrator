using System;
using System.Globalization;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Git;
using FunFair.Test.Common;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

[SupportedOSPlatform("linux")]
public sealed class StateQueriesTests : TestBase, IDisposable
{
    private static readonly DateTimeOffset Now = new(
        year: 2026,
        month: 11,
        day: 25,
        hour: 12,
        minute: 0,
        second: 0,
        offset: TimeSpan.Zero
    );

    private readonly DirectoryInfo _root;
    private readonly FakeTimeProvider _timeProvider;

    public StateQueriesTests()
    {
        this._root = Directory.CreateTempSubdirectory("state-queries-");
        this._timeProvider = new(Now);
        Directory.CreateDirectory(this.Session);
    }

    private string State => this._root.FullName + "/state";

    private string Session => this.State + "/owner/repo";

    public void Dispose()
    {
        this._root.Delete(recursive: true);
    }

    [Theory]
    [InlineData(-1, StateQueries.Stale)]
    [InlineData(0, StateQueries.Stale)]
    [InlineData(1, StateQueries.Answered)]
    public async Task TheRateLimitHoldsUntilTheResetSecondAsync(int secondsAhead, int expected)
    {
        long reset = Now.ToUnixTimeSeconds() + secondsAhead;
        await this.WriteAsync(path: "owner/rate-limit", content: reset.ToString(CultureInfo.InvariantCulture) + "\n");

        StateResult result = await new StateQueries(this._timeProvider).RateLimitAsync(
            stateDirectory: this.State,
            owner: "owner",
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: expected, actual: result.ExitCode);
        Assert.True(condition: result.Output.IsEmpty, userMessage: "rate-limit prints nothing");
    }

    [Fact]
    public async Task AFileThatCannotBeReadIsWhatCatPrintsForItAsync()
    {
        string infra = await this.WriteAsync(path: "owner/repo/PullRequest_7.infra-failures", content: "3\n");
        string unblocks = await this.WriteAsync(path: "owner/repo/PullRequest_7.env-unblocks", content: "2\n");
        string invocations = await this.WriteAsync(path: "owner/repo/Issue_7.invocations", content: "4 1\n");
        File.SetUnixFileMode(path: infra, mode: UnixFileMode.None);
        File.SetUnixFileMode(path: unblocks, mode: UnixFileMode.None);
        File.SetUnixFileMode(path: invocations, mode: UnixFileMode.None);

        if (await CanReadAsync(infra))
        {
            // Running as root: every file can be read
            return;
        }

        // [ -f ] holds, cat fails and prints nothing, and nothing is not a number
        Assert.Equal(expected: "0", actual: this.Infra(locale: GitTextLocale.UTF8_ENGLISH));
        Assert.Equal(expected: "0", actual: this.Unblocks(GitTextLocale.UTF8_ENGLISH));
        Assert.Equal(expected: "0 0", actual: this.Counts(itemType: "Issue", locale: GitTextLocale.UTF8_ENGLISH));
    }

    [Fact]
    public async Task AFileInADirectoryThatCannotBeSearchedIsNotThereAsync()
    {
        await this.WriteAsync(path: "owner/repo/PullRequest_7.infra-failures", content: "3\n");
        File.SetUnixFileMode(path: this.Session, mode: UnixFileMode.UserRead | UnixFileMode.UserWrite);

        try
        {
            if (File.Exists(this.Session + "/PullRequest_7.infra-failures"))
            {
                // Running as root: every directory can be searched
                return;
            }

            Assert.Equal(expected: "0", actual: this.Infra(locale: GitTextLocale.UTF8));
        }
        finally
        {
            File.SetUnixFileMode(
                path: this.Session,
                mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            );
        }
    }

    [Fact]
    public void AFifoIsNotAFileAndIsNeverOpened()
    {
        NativeMethods.Fifo(this.Session + "/PullRequest_7.infra-failures");
        NativeMethods.Fifo(this.Session + "/fifo");
        File.CreateSymbolicLink(path: this.Session + "/Issue_7.invocations", pathToTarget: "fifo");

        Assert.Equal(expected: "0", actual: this.Infra(locale: GitTextLocale.UTF8));
        Assert.Equal(expected: "0 0", actual: this.Counts(itemType: "Issue", locale: GitTextLocale.UTF8));
    }

    [Fact]
    public async Task ALinkIsFollowedAndADanglingLinkOrDirectoryIsNotAFileAsync()
    {
        await this.WriteAsync(path: "owner/repo/target", content: "12\n");
        File.CreateSymbolicLink(path: this.Session + "/PullRequest_7.infra-failures", pathToTarget: "target");
        File.CreateSymbolicLink(path: this.Session + "/PullRequest_7.env-unblocks", pathToTarget: "nowhere");
        Directory.CreateDirectory(this.Session + "/PullRequest_7.invocations");

        Assert.Equal(expected: "12", actual: this.Infra(locale: GitTextLocale.UTF8));
        Assert.Equal(expected: "0", actual: this.Unblocks(GitTextLocale.UTF8));
        Assert.Equal(expected: "0 0", actual: this.Counts(itemType: "PullRequest", locale: GitTextLocale.UTF8));
    }

    [Theory]
    [InlineData("330A00", "3")]
    [InlineData("33000A", "3")]
    [InlineData("33000A0A00", "3")]
    [InlineData("330A000A", "3")]
    [InlineData("00", "0")]
    [InlineData("000A33", "0")]
    [InlineData("3300340A", "34")]
    public async Task NulBytesAreDroppedBeforeTheTrailingNewlinesWithAWarningAsync(string hex, string expected)
    {
        await this.WriteBytesAsync(path: "owner/repo/PullRequest_7.infra-failures", hex: hex);

        StateResult result = StateQueries.InfraFailures(
            sessionDirectory: this.Session,
            itemType: "PullRequest",
            itemId: "7",
            locale: GitTextLocale.UTF8
        );

        Assert.Equal(expected: expected, actual: Encoding.UTF8.GetString(result.Output.Span));
        Assert.StartsWith(
            expectedStartString: "warning: ignored a NUL byte in ",
            actualString: result.Warning,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AFileWithoutNulGivesNoWarningAsync()
    {
        await this.WriteAsync(path: "owner/repo/PullRequest_7.invocations", content: "3 1\n");

        StateResult result = StateQueries.Invocations(
            sessionDirectory: this.Session,
            itemType: "PullRequest",
            itemId: "7",
            locale: GitTextLocale.UTF8
        );

        Assert.Null(result.Warning);
    }

    [Theory]
    [InlineData("C2B20A", "C", "C", "30")]
    [InlineData("C2B20A", "C.UTF-8", "C.UTF-8", "30")]
    [InlineData("C2B20A", "en_US.UTF-8", "en_US.UTF-8", "C2B2")]
    [InlineData("C2B20A", "en_GB.utf8", "en_GB.UTF-8", "C2B2")]
    [InlineData("C2B20A", "C.UTF-8", "en_US.UTF-8", "C2B2")]
    [InlineData("C2B20A", "en_US.UTF-8", "C.UTF-8", "30")]
    [InlineData("C2B20A", "en_US.UTF-8", "POSIX", "30")]
    [InlineData("C2B20A", "C", "en_US.UTF-8", "30")]
    [InlineData("31D9A3", "en_US.UTF-8", "en_US.UTF-8", "31D9A3")]
    [InlineData("31D9A3", "C.UTF-8", "C.UTF-8", "30")]
    [InlineData("31F888808080", "en_US.UTF-8", "en_US.UTF-8", "30")]
    [InlineData("31C0B1", "en_US.UTF-8", "en_US.UTF-8", "30")]
    [InlineData("31B2", "en_US.UTF-8", "en_US.UTF-8", "30")]
    [InlineData("31C2", "en_US.UTF-8", "en_US.UTF-8", "30")]
    [InlineData("30303730", "de_DE.UTF-8", "de_DE.UTF-8", "30303730")]
    [InlineData("31320D", "en_US.UTF-8", "en_US.UTF-8", "30")]
    [InlineData("31200A", "en_US.UTF-8", "en_US.UTF-8", "30")]
    [InlineData("3132", "de_DE.UTF-8", "en_US.UTF-8", "3132")]
    public async Task ACounterIsADigitRunInTheCallersLocaleAsync(
        string hex,
        string ctype,
        string collate,
        string expected
    )
    {
        await this.WriteBytesAsync(path: "owner/repo/PullRequest_7.env-unblocks", hex: hex);
        GitTextLocale? locale = StateTextLocales.From(ctype: ctype, collate: collate);

        Assert.Equal(expected: expected, actual: Hex(this.Unblocks(locale)));
    }

    [Theory]
    [InlineData("C2B2")]
    [InlineData("31C2B2")]
    [InlineData("FF")]
    public async Task NonAsciiTextInALocaleTheToolDoesNotKnowIsRefusedAsync(string hex)
    {
        await this.WriteBytesAsync(path: "owner/repo/PullRequest_7.infra-failures", hex: hex);

        GitTextLocale? german = StateTextLocales.From(ctype: "de_DE.UTF-8", collate: "de_DE.UTF-8");

        Assert.Throws<StateRefusedException>(() => this.Infra(locale: german));
        Assert.Throws<StateRefusedException>(() => this.Infra(locale: null));
    }

    [Theory]
    [InlineData("33203120310A", "PullRequest", "302030")]
    [InlineData("33203120310A", "Issue", "332030")]
    [InlineData("D9A320C2B20A", "PullRequest", "D9A320C2B2")]
    [InlineData("D9A320780A", "Issue", "D9A32030")]
    [InlineData("35FF20370A", "Issue", "302030")]
    [InlineData("3520FF0A", "Issue", "352030")]
    [InlineData("3520FF0A", "PullRequest", "302030")]
    [InlineData("3009310A", "Issue", "302030")]
    [InlineData("20330A", "Issue", "302030")]
    [InlineData("3030373320303031", "PullRequest", "3030373320303031")]
    public async Task InvocationsReadNonAsciiDigitsInAnEnglishLocaleAsync(string hex, string itemType, string expected)
    {
        await this.WriteBytesAsync(path: "owner/repo/" + itemType + "_7.invocations", hex: hex);

        Assert.Equal(
            expected: expected,
            actual: Hex(this.Counts(itemType: itemType, locale: GitTextLocale.UTF8_ENGLISH))
        );
    }

    [Theory]
    [InlineData("", "", GitTextLocale.BYTES)]
    [InlineData("POSIX", "en_GB.utf8", GitTextLocale.BYTES)]
    [InlineData("C", "C.utf8", GitTextLocale.BYTES)]
    [InlineData("C.UTF-8", "C", GitTextLocale.UTF8)]
    [InlineData("en_US.UTF-8", "en_US.UTF-8", GitTextLocale.UTF8_ENGLISH)]
    [InlineData("C.utf8", "en_GB.UTF-8", GitTextLocale.UTF8_ENGLISH)]
    public static void TheLocaleNamesPickHowDigitsAreRead(string ctype, string collate, GitTextLocale expected)
    {
        Assert.Equal(expected: expected, actual: StateTextLocales.From(ctype: ctype, collate: collate));
    }

    [Theory]
    [InlineData("de_DE.UTF-8", "C")]
    [InlineData("C", "de_DE.UTF-8")]
    [InlineData("en_AU.UTF-8", "en_AU.UTF-8")]
    [InlineData("en_US", "en_US")]
    [InlineData("en_US.UTF-8", null)]
    [InlineData(null, "C")]
    public static void ALocaleTheToolDoesNotKnowIsNone(string? ctype, string? collate)
    {
        Assert.Null(StateTextLocales.From(ctype: ctype, collate: collate));
    }

    [Fact]
    public async Task AMarkerThatCannotBeReadIsStillThereAsync()
    {
        string path = await this.WriteAsync(path: "owner/repo/Issue_5.plan-block", content: string.Empty);
        File.SetUnixFileMode(path: path, mode: UnixFileMode.None);

        StateResult result = StateQueries.Marker(
            sessionDirectory: this.Session,
            itemType: "Issue",
            itemId: "5",
            kind: "plan-block"
        );

        Assert.Equal(expected: StateQueries.Answered, actual: result.ExitCode);
    }

    [Theory]
    [InlineData("3 1\n", "PullRequest", "3 1")]
    [InlineData("3\n", "PullRequest", "0 0")]
    [InlineData("3\n", "Issue", "3 0")]
    [InlineData("3 x\n", "Issue", "3 0")]
    [InlineData("4 2\n5\n", "Issue", "4 0")]
    [InlineData("4 2\n5\n", "PullRequest", "0 0")]
    public async Task InvocationsReadAsTheShellFunctionsDoAsync(string content, string itemType, string expected)
    {
        await this.WriteAsync(path: "owner/repo/" + itemType + "_7.invocations", content: content);

        Assert.Equal(expected: expected, actual: this.Counts(itemType: itemType, locale: null));
    }

    [Theory]
    [InlineData("10\n30\n20\n", "3", "20\n", StateQueries.Answered)]
    [InlineData("10\n30\n", "3", "", StateQueries.NotFound)]
    [InlineData("7\n07\n007\n", "3", "07\n", StateQueries.Answered)]
    [InlineData("99999999999999999999999\n1\n2\n", "1", "2\n", StateQueries.Answered)]
    public async Task TheBaselineIsTheMedianAsync(string content, string minSamples, string expected, int status)
    {
        await this.WriteAsync(path: "owner/pull-durations", content: content);

        StateResult result = await StateQueries.PullDurationBaselineAsync(
            stateDirectory: this.State,
            owner: "owner",
            minSamples: minSamples,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: status, actual: result.ExitCode);
        Assert.Equal(expected: expected, actual: Encoding.ASCII.GetString(result.Output.Span));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("1234567890123456789")]
    public async Task AMinimumBashMayReadDifferentlyIsRefusedAsync(string minSamples)
    {
        await this.WriteAsync(path: "owner/pull-durations", content: "1\n");

        await Assert.ThrowsAsync<StateRefusedException>(async () =>
            await StateQueries.PullDurationBaselineAsync(
                stateDirectory: this.State,
                owner: "owner",
                minSamples: minSamples,
                cancellationToken: this.CancellationToken()
            )
        );
    }

    [Fact]
    public async Task ALastDiagnosticIsPrintedByteForByteAsync()
    {
        byte[] content = [0xff, (byte)'\n', (byte)'\n'];
        await File.WriteAllBytesAsync(
            path: this.Session + "/PullRequest_7.last-diagnostic",
            bytes: content,
            cancellationToken: this.CancellationToken()
        );

        StateResult result = await StateQueries.LastDiagnosticAsync(
            sessionDirectory: this.Session,
            itemType: "PullRequest",
            itemId: "7",
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: content, actual: result.Output.ToArray());
    }

    private static async ValueTask<bool> CanReadAsync(string path)
    {
        try
        {
            await using FileStream stream = File.OpenRead(path);

            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string Hex(string text)
    {
        return Convert.ToHexString(Encoding.Latin1.GetBytes(text));
    }

    // The answers as Latin-1 text, one char per byte, so Hex gives back the bytes
    private string Infra(GitTextLocale? locale)
    {
        StateResult result = StateQueries.InfraFailures(
            sessionDirectory: this.Session,
            itemType: "PullRequest",
            itemId: "7",
            locale: locale
        );

        return Encoding.Latin1.GetString(result.Output.Span);
    }

    private string Unblocks(GitTextLocale? locale)
    {
        StateResult result = StateQueries.EnvUnblockAttempts(
            sessionDirectory: this.Session,
            itemId: "7",
            locale: locale
        );

        return Encoding.Latin1.GetString(result.Output.Span);
    }

    private string Counts(string itemType, GitTextLocale? locale)
    {
        StateResult result = StateQueries.Invocations(
            sessionDirectory: this.Session,
            itemType: itemType,
            itemId: "7",
            locale: locale
        );

        return Encoding.Latin1.GetString(result.Output.Span);
    }

    private Task WriteBytesAsync(string path, string hex)
    {
        return File.WriteAllBytesAsync(
            path: this.State + "/" + path,
            bytes: Convert.FromHexString(hex),
            cancellationToken: this.CancellationToken()
        );
    }

    private async Task<string> WriteAsync(string path, string content)
    {
        string full = this.State + "/" + path;
        Directory.CreateDirectory(Path.GetDirectoryName(full) ?? this.State);
        await File.WriteAllTextAsync(path: full, contents: content, cancellationToken: this.CancellationToken());

        return full;
    }
}
