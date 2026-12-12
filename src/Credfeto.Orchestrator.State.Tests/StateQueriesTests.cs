using System;
using System.Globalization;
using System.IO;
using System.Linq;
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

        StateResult result = this.RateLimit(GitTextLocale.UTF8_ENGLISH);

        Assert.Equal(expected: expected, actual: result.ExitCode);
        Assert.True(condition: result.Output.IsEmpty, userMessage: "rate-limit prints nothing");
    }

    [Theory]
    [InlineData("39323233333732303336383534373735383037", "C", StateQueries.Answered)]
    [InlineData("39323233333732303336383534373735383038", "C", StateQueries.Answered)]
    [InlineData("393939393939393939393939393939393939393939390A", "C", StateQueries.Answered)]
    [InlineData("3030303030303030303030303030303030303030303030310A", "C", StateQueries.Stale)]
    [InlineData("C2B20A", "en_US.UTF-8", StateQueries.Answered)]
    [InlineData("31D9A30A", "en_GB.UTF-8", StateQueries.Answered)]
    [InlineData("C2B20A", "C.UTF-8", StateQueries.Stale)]
    [InlineData("C2B20A", "C", StateQueries.Stale)]
    [InlineData("31FF0A", "en_US.UTF-8", StateQueries.Stale)]
    [InlineData("2031300A", "C", StateQueries.Stale)]
    [InlineData("2D350A", "C", StateQueries.Stale)]
    [InlineData("310D0A", "C", StateQueries.Stale)]
    [InlineData("", "C", StateQueries.Stale)]
    [InlineData("0A0A", "C", StateQueries.Stale)]
    [InlineData("31300A0A0A", "C", StateQueries.Stale)]
    [InlineData("39393939393939393939390A31", "C", StateQueries.Stale)]
    public async Task TheRateLimitFileIsReadAsBashReadsItAsync(string hex, string locale, int expected)
    {
        // A reset [[ =~ ^[0-9]+$ ]] takes but [ -ge ] cannot read (a non-ASCII digit, past 2^63-1) makes [ fail,
        // which is_owner_rate_limited takes as "still rate-limited"
        await this.WriteBytesAsync(path: "owner/rate-limit", hex: hex);

        StateResult result = this.RateLimit(StateTextLocales.From(ctype: locale, collate: locale));

        Assert.Equal(expected: expected, actual: result.ExitCode);
        Assert.Null(result.Warning);
    }

    [Theory]
    [InlineData("C2B2")]
    [InlineData("39FF")]
    public async Task ANonAsciiRateLimitInALocaleTheToolDoesNotKnowIsRefusedAsync(string hex)
    {
        await this.WriteBytesAsync(path: "owner/rate-limit", hex: hex);

        Assert.Throws<StateRefusedException>(() => this.RateLimit(null));
        Assert.Equal(expected: StateQueries.Stale, actual: this.RateLimit(GitTextLocale.UTF8).ExitCode);
    }

    [Theory]
    [InlineData("3939393939393939393939000A", StateQueries.Answered)]
    [InlineData("31000A", StateQueries.Stale)]
    [InlineData("000A", StateQueries.Stale)]
    public async Task ARateLimitNulByteIsDroppedWithAWarningAsync(string hex, int expected)
    {
        await this.WriteBytesAsync(path: "owner/rate-limit", hex: hex);

        StateResult result = this.RateLimit(GitTextLocale.UTF8);

        Assert.Equal(expected: expected, actual: result.ExitCode);
        Assert.StartsWith(
            expectedStartString: "warning: ignored a NUL byte in ",
            actualString: result.Warning,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ARateLimitThatIsNotAFileOrCannotBeReadIsNotRateLimitedAsync()
    {
        Directory.CreateDirectory(this.State + "/owner/rate-limit");
        Assert.Equal(expected: StateQueries.NotFound, actual: this.RateLimit(GitTextLocale.UTF8).ExitCode);
        Directory.Delete(this.State + "/owner/rate-limit");

        NativeMethods.Fifo(this.State + "/owner/rate-limit");
        Assert.Equal(expected: StateQueries.NotFound, actual: this.RateLimit(GitTextLocale.UTF8).ExitCode);
        File.Delete(this.State + "/owner/rate-limit");

        string path = await this.WriteAsync(path: "owner/rate-limit", content: "x\n");
        File.SetUnixFileMode(path: path, mode: UnixFileMode.None);

        if (await CanReadAsync(path))
        {
            // Running as root: every file can be read
            return;
        }

        // value=$(cat file 2>/dev/null) || return 1: cat failed, so the file stays and nothing is rate-limited
        Assert.Equal(expected: StateQueries.NotFound, actual: this.RateLimit(GitTextLocale.UTF8).ExitCode);
    }

    [Theory]
    [InlineData("5", true, 5L)]
    [InlineData(" 5", true, 5L)]
    [InlineData("+5", true, 5L)]
    [InlineData("-5", true, -5L)]
    [InlineData("5 ", true, 5L)]
    [InlineData("08", true, 8L)]
    [InlineData("\t\n\v\f\r 7\t\n\v\f\r ", true, 7L)]
    [InlineData(" +5", true, 5L)]
    [InlineData("-0", true, 0L)]
    [InlineData("000000000000000000000000000009", true, 9L)]
    [InlineData("9223372036854775807", true, long.MaxValue)]
    [InlineData("0009223372036854775807", true, long.MaxValue)]
    [InlineData("-9223372036854775808", true, long.MinValue)]
    [InlineData("9223372036854775808", false, 0L)]
    [InlineData("-9223372036854775809", false, 0L)]
    [InlineData("99999999999999999999", false, 0L)]
    [InlineData("", false, 0L)]
    [InlineData(" ", false, 0L)]
    [InlineData("+", false, 0L)]
    [InlineData("-", false, 0L)]
    [InlineData("--5", false, 0L)]
    [InlineData("+-5", false, 0L)]
    [InlineData("+ 5", false, 0L)]
    [InlineData("5 5", false, 0L)]
    [InlineData("0x5", false, 0L)]
    [InlineData("1e3", false, 0L)]
    [InlineData("\u00b2", false, 0L)]
    [InlineData("\u0663", false, 0L)]
    [InlineData("\uff15", false, 0L)]
    [InlineData("\u00a05", false, 0L)]
    [InlineData("5\u00a0", false, 0L)]
    [InlineData("\u30005", false, 0L)]
    [InlineData("\u001c5", false, 0L)]
    [InlineData("5\u0085", false, 0L)]
    public static void ANumberIsWhatTestReadsAsOne(string text, bool legal, long expected)
    {
        Assert.Equal(expected: legal, actual: StateText.TryLegalNumber(text: text, value: out long value));
        Assert.Equal(expected: expected, actual: value);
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
    [InlineData("", false)]
    [InlineData("C", false)]
    [InlineData("POSIX", false)]
    [InlineData("C.UTF-8", true)]
    [InlineData("C.utf8", true)]
    [InlineData("en_US.UTF-8", true)]
    [InlineData("en_GB.utf8", true)]
    [InlineData("de_DE.UTF-8", null)]
    [InlineData(null, null)]
    public static void TheCtypeSaysWhetherReadTakesCharacters(string? ctype, bool? expected)
    {
        Assert.Equal(expected: expected, actual: StateTextLocales.IsUtf8(ctype));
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
    [InlineData("5\n0005\n005\n0000005\n5\n", "1", "005\n", StateQueries.Answered)]
    [InlineData("10\n9\n0010\n010\n0009\n", "1", "0010\n", StateQueries.Answered)]
    [InlineData("0\n00\n000\n", "1", "00\n", StateQueries.Answered)]
    [InlineData("99999999999999999999999\n1\n2\n", "1", "2\n", StateQueries.Answered)]
    [InlineData(
        "123456789012345678901234567891\n123456789012345678901234567890\n",
        "2",
        "123456789012345678901234567890\n",
        StateQueries.Answered
    )]
    [InlineData("1\n2\n3\n4\n", "4", "2\n", StateQueries.Answered)]
    [InlineData("4\nx\n 5\n6 \n\n7\r\n+8\n-9\n10", "1", "4\n", StateQueries.Answered)]
    [InlineData("4\n\u00b2\n\u0663\n\uff15\n3", "3", "", StateQueries.NotFound)]
    [InlineData("4\n\u00b2\n\u0663\n\uff15\n3", "2", "3\n", StateQueries.Answered)]
    [InlineData("1\n2\n3\n", "abc", "", StateQueries.NotFound)]
    [InlineData("1\n2\n3\n", "", "", StateQueries.NotFound)]
    [InlineData("1\n2\n3\n", "0x1", "", StateQueries.NotFound)]
    [InlineData("1\n2\n3\n", "9223372036854775808", "", StateQueries.NotFound)]
    [InlineData("1\n2\n3\n", "\u00b2", "", StateQueries.NotFound)]
    [InlineData("1\n2\n3\n", " 3", "2\n", StateQueries.Answered)]
    [InlineData("1\n2\n3\n", "+3\n", "2\n", StateQueries.Answered)]
    [InlineData("1\n2\n3\n", "03", "2\n", StateQueries.Answered)]
    [InlineData("1\n2\n3\n", "-5", "2\n", StateQueries.Answered)]
    [InlineData("1\n2\n3\n", "-9223372036854775808", "2\n", StateQueries.Answered)]
    [InlineData("1\n2\n3\n", "4", "", StateQueries.NotFound)]
    [InlineData("x\n", "-5", "", StateQueries.NotFound)]
    [InlineData("", "0", "", StateQueries.NotFound)]
    public async Task TheBaselineIsTheMedianAsync(string content, string minSamples, string expected, int status)
    {
        await this.WriteAsync(path: "owner/pull-durations", content: content);

        StateResult result = this.Baseline(minSamples);

        Assert.Equal(expected: status, actual: result.ExitCode);
        Assert.Equal(expected: expected, actual: Encoding.ASCII.GetString(result.Output.Span));
        Assert.Null(result.Warning);
    }

    [Theory]
    [InlineData("310A32FF0A330A", "1\n")]
    [InlineData("310AC30A330A340A", "3\n")]
    [InlineData("31000A320A", "")]
    [InlineData("310A3200", "")]
    [InlineData("010A310A7F0A", "1\n")]
    public async Task BaselineLinesAreTheOnesGrepPrintsAsync(string hex, string expected)
    {
        await this.WriteBytesAsync(path: "owner/pull-durations", hex: hex);

        Assert.Equal(expected: expected, actual: Encoding.ASCII.GetString(this.Baseline("1").Output.Span));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(StateGrep.Chunk - 1, 0)]
    [InlineData(StateGrep.Chunk, StateGrep.Chunk / 2)]
    [InlineData(StateGrep.Chunk + 1, StateGrep.Chunk / 2)]
    [InlineData(2 * StateGrep.Chunk - 1, StateGrep.Chunk / 2)]
    [InlineData(2 * StateGrep.Chunk, StateGrep.Chunk)]
    [InlineData(5 * StateGrep.Chunk + 7, 5 * StateGrep.Chunk / 2)]
    public static void NoLineIsPrintedFromTheReadThatBringsTheFirstNulOn(int nul, int printed)
    {
        // "1\n" lines: a NUL in place of a 1 or a newline
        byte[] content = new byte[6 * StateGrep.Chunk];

        for (int index = 0; index < content.Length; index += 2)
        {
            content[index] = (byte)'1';
            content[index + 1] = (byte)'\n';
        }

        content[nul] = 0;

        Assert.Equal(
            expected: printed,
            actual: StateGrep.DigitLines(content: content, failed: false, hole: false).Count
        );
    }

    [Theory]
    [InlineData(StateGrep.Chunk - 1, 1)]
    [InlineData(StateGrep.Chunk, 0)]
    [InlineData(StateGrep.Chunk + 1, 0)]
    public static void ALineBelongsToTheReadThatBringsItsNewline(int newline, int printed)
    {
        // One long line of digits ending at newline, then a line of 2s with a NUL in the second read
        byte[] content = new byte[2 * StateGrep.Chunk + 10];
        content.AsSpan(start: 0, length: newline).Fill((byte)'7');
        content[newline] = (byte)'\n';
        content.AsSpan(newline + 1).Fill((byte)'2');
        content[^1] = (byte)'\n';
        content[StateGrep.Chunk + 5] = 0;

        Assert.Equal(
            expected: printed,
            actual: StateGrep.DigitLines(content: content, failed: false, hole: false).Count
        );
    }

    [Theory]
    [InlineData("310A320A33", false, false, 3)]
    [InlineData("310A320A33", true, false, 2)]
    [InlineData("310A320A", true, false, 2)]
    [InlineData("310A320A33", false, true, 0)]
    public static void AFailedReadOrAHoleEndsTheLines(string hex, bool failed, bool hole, int printed)
    {
        Assert.Equal(
            expected: printed,
            actual: StateGrep.DigitLines(content: Convert.FromHexString(hex), failed: failed, hole: hole).Count
        );
    }

    [Fact]
    public async Task AFileWithAHoleAfterTheFirstReadIsBinaryAsync()
    {
        // A first read of "1\n" lines, whose lines grep would print were the rest of the file NUL bytes it reads
        string path = await this.WriteAsync(
            path: "owner/pull-durations",
            content: string.Concat(Enumerable.Repeat(element: "1\n", count: StateGrep.Chunk / 2 + 1))
        );

        await using (FileStream stream = new(path: path, mode: FileMode.Open, access: FileAccess.Write))
        {
            // Extending a file leaves a hole on the file systems the state lives on (tmpfs, xfs, ext4, btrfs)
            stream.SetLength(4 * StateGrep.Chunk);
            stream.Seek(offset: 0, origin: SeekOrigin.End);
            await stream.WriteAsync("4\n"u8.ToArray(), this.CancellationToken());
        }

        Assert.Equal(expected: StateQueries.NotFound, actual: this.Baseline("1").ExitCode);

        // The same bytes written out: the first read's lines are printed
        byte[] dense = await File.ReadAllBytesAsync(path: path, cancellationToken: this.CancellationToken());
        File.Delete(path);
        await File.WriteAllBytesAsync(path: path, bytes: dense, cancellationToken: this.CancellationToken());
        Assert.Equal(expected: "1\n"u8.ToArray(), actual: this.Baseline("1").Output.ToArray());
    }

    [Fact]
    public async Task ABaselineFileThatIsNotAFileOrCannotBeReadIsNoBaselineAsync()
    {
        Directory.CreateDirectory(this.State + "/owner/pull-durations");
        Assert.Equal(expected: StateQueries.NotFound, actual: this.Baseline("0").ExitCode);
        Directory.Delete(this.State + "/owner/pull-durations");

        NativeMethods.Fifo(this.State + "/owner/pull-durations");
        Assert.Equal(expected: StateQueries.NotFound, actual: this.Baseline("0").ExitCode);
        File.Delete(this.State + "/owner/pull-durations");

        string path = await this.WriteAsync(path: "owner/pull-durations", content: "5\n");
        File.SetUnixFileMode(path: path, mode: UnixFileMode.None);

        if (await CanReadAsync(path))
        {
            // Running as root: every file can be read
            return;
        }

        Assert.Equal(expected: StateQueries.NotFound, actual: this.Baseline("0").ExitCode);
    }

    [Fact]
    public async Task ALastDiagnosticIsPrintedByteForByteAsync()
    {
        byte[] content = [0xff, 0x01, 0x7f, (byte)'\r', (byte)'\n', (byte)'\n'];
        await File.WriteAllBytesAsync(
            path: this.Session + "/PullRequest_7.last-diagnostic",
            bytes: content,
            cancellationToken: this.CancellationToken()
        );

        StateResult result = this.LastDiagnostic();

        Assert.Equal(expected: content, actual: result.Output.ToArray());
        Assert.Null(result.Warning);
    }

    [Fact]
    public async Task ALastDiagnosticLosesItsNulBytesWithAWarningAsync()
    {
        await this.WriteBytesAsync(path: "owner/repo/PullRequest_7.last-diagnostic", hex: "00610062000A00");

        StateResult result = this.LastDiagnostic();

        Assert.Equal(expected: "ab\n"u8.ToArray(), actual: result.Output.ToArray());
        Assert.StartsWith(
            expectedStartString: "warning: ignored a NUL byte in ",
            actualString: result.Warning,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ALastDiagnosticThatIsNotAFileOrCannotBeReadIsEmptyAsync()
    {
        string path = this.Session + "/PullRequest_7.last-diagnostic";
        Assert.True(condition: this.LastDiagnostic().Output.IsEmpty, userMessage: "missing");

        Directory.CreateDirectory(path);
        Assert.True(condition: this.LastDiagnostic().Output.IsEmpty, userMessage: "directory");
        Directory.Delete(path);

        // cat would wait for a writer; the tool never opens it
        NativeMethods.Fifo(path);
        Assert.True(condition: this.LastDiagnostic().Output.IsEmpty, userMessage: "FIFO");
        File.Delete(path);

        await this.WriteAsync(path: "owner/repo/PullRequest_7.last-diagnostic", content: "text\n");
        File.SetUnixFileMode(path: path, mode: UnixFileMode.None);

        if (await CanReadAsync(path))
        {
            // Running as root: every file can be read
            return;
        }

        StateResult result = this.LastDiagnostic();
        Assert.Equal(expected: StateQueries.Answered, actual: result.ExitCode);
        Assert.True(condition: result.Output.IsEmpty, userMessage: "unreadable");
    }

    [Theory]
    [InlineData("6162630A706173730A", "abc", "pass", StateQueries.Answered)]
    [InlineData("6162630A6661696C0A78", "abc", "fail", StateQueries.Answered)]
    [InlineData("6162630A74696D656F75740A", "abc", "timeout", StateQueries.Answered)]
    [InlineData("6162630A70617373", "abc", "", StateQueries.NotFound)]
    [InlineData("6162630A706173730D0A", "abc", "", StateQueries.NotFound)]
    [InlineData("6162630D0A706173730A", "abc", "", StateQueries.NotFound)]
    [InlineData("6162630A50617373 0A", "abc", "", StateQueries.NotFound)]
    [InlineData("6162630A706173730A", "", "", StateQueries.NotFound)]
    [InlineData("6162630A706173730A", "ab", "", StateQueries.NotFound)]
    [InlineData("0A706173730A", "", "", StateQueries.NotFound)]
    [InlineData("61006263000A70610073730A", "abc", "pass", StateQueries.Answered)]
    [InlineData("6162630A70610073000A", "abc", "", StateQueries.NotFound)]
    [InlineData("00000A706173730A", "", "", StateQueries.NotFound)]
    [InlineData("61016263 0A706173730A", "a\u0001bc", "pass", StateQueries.Answered)]
    [InlineData("617F62630A706173730A", "a\u007fbc", "pass", StateQueries.Answered)]
    [InlineData("617F62630A706173730A", "abc", "", StateQueries.NotFound)]
    [InlineData("6162630A7061737301 0A", "abc", "", StateQueries.NotFound)]
    [InlineData("C3A90A706173730A", "\u00e9", "pass", StateQueries.Answered)]
    [InlineData("FF0A706173730A", "\u00ff", "", StateQueries.NotFound)]
    public async Task APrecheckRecordIsReadAsReadReadsItAsync(string hex, string sha, string expected, int status)
    {
        string path = StatePaths.Precheck(sessionDirectory: this.Session, key: "main");
        await File.WriteAllBytesAsync(
            path: path,
            bytes: Convert.FromHexString(hex.Replace(" ", string.Empty, StringComparison.Ordinal)),
            cancellationToken: this.CancellationToken()
        );

        // Without a NUL or 0x01 byte after a lead byte, every locale reads the record alike
        StateResult result = StateQueries.PrecheckResult(
            sessionDirectory: this.Session,
            key: "main",
            sha: sha,
            utf8: null
        );

        Assert.Equal(expected: status, actual: result.ExitCode);
        Assert.Equal(expected: expected, actual: Encoding.UTF8.GetString(result.Output.Span));
        Assert.Null(result.Warning);
    }

    [Fact]
    public async Task APrecheckRecordThatIsNotAFileOrCannotBeReadIsNoAnswerAsync()
    {
        string path = StatePaths.Precheck(sessionDirectory: this.Session, key: "main");
        Assert.Equal(expected: StateQueries.NotFound, actual: this.Precheck());

        Directory.CreateDirectory(path);
        Assert.Equal(expected: StateQueries.NotFound, actual: this.Precheck());
        Directory.Delete(path);

        NativeMethods.Fifo(path);
        Assert.Equal(expected: StateQueries.NotFound, actual: this.Precheck());
        File.Delete(path);

        await File.WriteAllTextAsync(path: path, contents: "abc\npass\n", cancellationToken: this.CancellationToken());
        Assert.Equal(expected: StateQueries.Answered, actual: this.Precheck());
        File.SetUnixFileMode(path: path, mode: UnixFileMode.None);

        if (await CanReadAsync(path))
        {
            // Running as root: every file can be read
            return;
        }

        Assert.Equal(expected: StateQueries.NotFound, actual: this.Precheck());
    }

    [Theory]
    [InlineData("C3A9000A", "C3A9", "C3A9")]
    [InlineData("00C3A90A", "C3A9", "C3A9")]
    [InlineData("C300A90A", "C3A9", "C3")]
    [InlineData("C30000A90A", "C3A9", "C3")]
    [InlineData("E20082AC0A", "E282AC", "E2")]
    [InlineData("E28200AC0A", "E282AC", "E282")]
    [InlineData("F09F0098800A", "F09F9880", "F09F")]
    [InlineData("C30061620A", "C36162", "C3")]
    [InlineData("C3C300A90A", "C3C3A9", "C3C3A9")]
    [InlineData("C300C3A90A", "C3C3A9", "C3")]
    [InlineData("FF00A90A", "FFA9", "FFA9")]
    [InlineData("C000A90A", "C0A9", "C0A9")]
    [InlineData("A900C30A", "A9C3", "A9C3")]
    [InlineData("C30A0A", "C3", "C3")]
    [InlineData("E2820A0A", "E282", "E282")]
    [InlineData("010A0A", "01", "01")]
    [InlineData("7F0A0A", "7F", "7F")]
    [InlineData("0101017F7F0A0A", "0101017F7F", "0101017F7F")]
    [InlineData("C301610A0A", "C30161", "C30161")]
    [InlineData("C301617F0A0A", "C301617F", "C3617F")]
    [InlineData("617F62C3010A0A", "617F62C301", "617F62C301")]
    [InlineData("FC0101010A0A", "FC010101", "FC010101")]
    [InlineData("0D610D0A0A", "0D610D", "0D610D")]
    public static void AReadLineIsWhatBashBindsInEachLocale(string hex, string bytes, string utf8)
    {
        byte[] content = Convert.FromHexString(hex);
        int position = 0;

        bool ended = StateRead.TryReadLine(content: content, position: ref position, utf8: false, value: out byte[] c);
        Assert.True(condition: ended, userMessage: "C: the line ends");
        Assert.Equal(expected: bytes, actual: Convert.ToHexString(c));
        int afterLine = position;
        position = 0;
        ended = StateRead.TryReadLine(content: content, position: ref position, utf8: true, value: out byte[] u);
        Assert.True(condition: ended, userMessage: "UTF-8: the line ends");
        Assert.Equal(expected: utf8, actual: Convert.ToHexString(u));
        Assert.Equal(expected: afterLine, actual: position);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("61", false)]
    [InlineData("6100", false)]
    [InlineData("C3", false)]
    [InlineData("C30A", true)]
    public static void ALineEndsOnlyAtANewline(string hex, bool ended)
    {
        int position = 0;

        Assert.Equal(
            expected: ended,
            actual: StateRead.TryReadLine(
                content: Convert.FromHexString(hex),
                position: ref position,
                utf8: true,
                value: out _
            )
        );
    }

    [Theory]
    [InlineData("C300A90A706173730A", "\u00e9", false, StateQueries.Answered)]
    [InlineData("C300A90A706173730A", "\u00e9", true, StateQueries.NotFound)]
    public async Task APrecheckRecordIsReadInTheCallersLocaleAsync(string hex, string sha, bool utf8, int status)
    {
        await File.WriteAllBytesAsync(
            path: StatePaths.Precheck(sessionDirectory: this.Session, key: "main"),
            bytes: Convert.FromHexString(hex),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: status,
            actual: StateQueries
                .PrecheckResult(sessionDirectory: this.Session, key: "main", sha: sha, utf8: utf8)
                .ExitCode
        );
        Assert.Throws<StateRefusedException>(() =>
            StateQueries.PrecheckResult(sessionDirectory: this.Session, key: "main", sha: sha, utf8: null)
        );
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

    private StateResult RateLimit(GitTextLocale? locale)
    {
        return new StateQueries(this._timeProvider).RateLimit(
            stateDirectory: this.State,
            owner: "owner",
            locale: locale
        );
    }

    private StateResult Baseline(string minSamples)
    {
        return StateQueries.PullDurationBaseline(stateDirectory: this.State, owner: "owner", minSamples: minSamples);
    }

    private StateResult LastDiagnostic()
    {
        return StateQueries.LastDiagnostic(sessionDirectory: this.Session, itemType: "PullRequest", itemId: "7");
    }

    private int Precheck()
    {
        return StateQueries
            .PrecheckResult(sessionDirectory: this.Session, key: "main", sha: "abc", utf8: true)
            .ExitCode;
    }

    private Task WriteBytesAsync(string path, string hex)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this.State + "/" + path) ?? this.State);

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
