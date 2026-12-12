using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// Every expectation here was printed by jq 1.8.2 running summarise_session_denials_day's program (jq -R -s -c)
public sealed class SessionDenialsSummaryTests : TestBase
{
    private const string EMPTY_DAY =
        """{"sessions":0,"denials":0,"stalled":0,"quits":0,"repos":[],"top_commands":[]}""";

    [Fact]
    public static void AnEmptyDayHasNothingInIt()
    {
        Assert.Equal(expected: EMPTY_DAY, actual: SessionDenialsSummary.Summarise(string.Empty));
    }

    [Fact]
    public static void RepositoriesComeMostDeniedFirstThenByName()
    {
        string day =
            Line(repo: "o/b", denials: "1", stalled: "1", commands: "git")
            + Line(repo: "o/a", denials: "3", stalled: "0", commands: "cat,git")
            + Line(repo: "o/c", denials: "1", stalled: "0", commands: "-")
            + Line(repo: "o/B", denials: "1", stalled: "1", commands: "");

        Assert.Equal(
            expected: """{"sessions":4,"denials":6,"stalled":2,"quits":0,"repos":["""
                + """{"repo":"o/a","sessions":1,"denials":3,"stalled":0},"""
                + """{"repo":"o/B","sessions":1,"denials":1,"stalled":1},"""
                + """{"repo":"o/b","sessions":1,"denials":1,"stalled":1},"""
                + """{"repo":"o/c","sessions":1,"denials":1,"stalled":0}],"""
                + """ "top_commands":[{"name":"git","count":2},{"name":"cat","count":1}]}""".TrimStart(),
            actual: SessionDenialsSummary.Summarise(day)
        );
    }

    // sub("^ +"; "") then tonumber? // 0: a lone count keeps tonumber's literal, so it prints as decNumber does
    [Theory]
    [InlineData("5", "5")]
    [InlineData("+5", "5")]
    [InlineData("-5", "-5")]
    [InlineData(" 5", "5")]
    [InlineData("  +5", "5")]
    [InlineData("5 ", "0")]
    [InlineData("05", "5")]
    [InlineData("0x10", "0")]
    [InlineData("1_0", "0")]
    [InlineData("1e2", "1E+2")]
    [InlineData("1E+2", "1E+2")]
    [InlineData("1.50", "1.50")]
    [InlineData(".5", "0.5")]
    [InlineData("-.5", "-0.5")]
    [InlineData("5.", "5")]
    [InlineData("100e-2", "1.00")]
    [InlineData("0.1e1", "1")]
    [InlineData("0.000001", "0.000001")]
    [InlineData("0.0000001", "1E-7")]
    [InlineData("123456789e-15", "1.23456789E-7")]
    [InlineData("1234567890123456789012", "1234567890123456789012")]
    [InlineData("-0", "-0")]
    [InlineData("0e5", "0E+5")]
    [InlineData("0e-7", "0E-7")]
    [InlineData("", "0")]
    [InlineData(".", "0")]
    [InlineData("-", "0")]
    [InlineData("+", "0")]
    [InlineData("e", "0")]
    [InlineData("1e", "0")]
    [InlineData("1e+", "0")]
    [InlineData(".e1", "0")]
    [InlineData("--5", "0")]
    [InlineData("1.2.3", "0")]
    [InlineData("5\0", "0")]
    [InlineData("\u0663", "0")]
    [InlineData("\uff11", "0")]
    [InlineData("nan", "null")]
    [InlineData("NAN", "null")]
    [InlineData("-nan", "null")]
    [InlineData("nan00000", "null")]
    [InlineData("-sNaN0", "null")]
    [InlineData("nan1", "0")]
    [InlineData("nanx", "0")]
    [InlineData("\u017fnan", "0")]
    [InlineData("inf", "1.7976931348623157e+308")]
    [InlineData("-Infinity", "-1.7976931348623157e+308")]
    [InlineData("infinit", "0")]
    [InlineData("infinityy", "0")]
    [InlineData("\u0131nf", "0")]
    [InlineData("1e400", "1E+400")]
    [InlineData("1e-400", "1E-400")]
    [InlineData("1e999999999", "1E+999999999")]
    [InlineData("9.9e999999999", "9.9E+999999999")]
    [InlineData("1e1000000000", "1.7976931348623157e+308")]
    [InlineData("1e01999999999", "1.7976931348623157e+308")]
    [InlineData("0e1000000000", "0E+999999999")]
    [InlineData("-0e1000000000", "-0E+999999999")]
    [InlineData("1e-1147483647", "0E-1147483646")]
    [InlineData("5e-1147483647", "1E-1147483646")]
    [InlineData("15e-1147483647", "2E-1147483646")]
    [InlineData("995e-1147483648", "1.0E-1147483645")]
    [InlineData("0e-1999999999", "0E-1147483646")]
    public static void ALoneDenialCountIsWhatTonumberReads(string denials, string expected)
    {
        string day = Line(repo: "o/a", denials: denials, stalled: "0", commands: "-");

        Assert.Equal(
            expected: """{"sessions":1,"denials":"""
                + expected
                + ""","stalled":0,"quits":0,"repos":[{"repo":"o/a","sessions":1,"denials":"""
                + expected
                + ""","stalled":0}],"top_commands":[]}""",
            actual: SessionDenialsSummary.Summarise(day)
        );
    }

    // Two counts add as doubles (each literal's double is its decimal rounded half even to 17 digits, then read by
    // strtod), printed as jq's dtoa prints a double; an infinity prints as the largest double, nan as null
    [Theory]
    [InlineData("0.1", "0.2", "0.30000000000000004")]
    [InlineData("1.5", "1.25", "2.75")]
    [InlineData("1e16", "0", "1e+16")]
    [InlineData("5e15", "5e15", "1e+16")]
    [InlineData("999999999999999", "999999999999999", "1999999999999998")]
    [InlineData("123e15", "0", "123000000000000000")]
    [InlineData("1e21", "0", "1e+21")]
    [InlineData("1e-5", "0", "1e-05")]
    [InlineData("0.0001", "0", "0.0001")]
    [InlineData("-0", "-0", "-0")]
    [InlineData("-0", "0", "0")]
    [InlineData("9007199254740993", "0", "9007199254740992")]
    [InlineData("9007199254740993.4999", "0", "9007199254740994")]
    [InlineData("9007199254740994.99999", "0", "9007199254740996")]
    [InlineData("90071992547409934999999", "0", "90071992547409940000000")]
    [InlineData("12345678901234565", "0", "12345678901234564")]
    [InlineData("12345678901234575", "0", "12345678901234576")]
    [InlineData("123456789012345650001", "0", "123456789012345650000")]
    [InlineData("5e-324", "0", "5e-324")]
    [InlineData("2.4703282292062328e-324", "0", "5e-324")]
    [InlineData("1e-400", "1e-400", "0")]
    [InlineData("1E+384", "0", "1.7976931348623157e+308")]
    [InlineData("9.99999999999999999E+384", "0", "1.7976931348623157e+308")]
    [InlineData("inf", "1", "1.7976931348623157e+308")]
    [InlineData("inf", "-inf", "null")]
    [InlineData("1e400", "-1e400", "null")]
    [InlineData("nan", "1", "null")]
    public static void TwoDenialCountsAddAsDoubles(string first, string second, string expected)
    {
        string day =
            Line(repo: "o/a", denials: first, stalled: "0", commands: "-")
            + Line(repo: "o/a", denials: second, stalled: "0", commands: "-");

        Assert.Equal(
            expected: """{"sessions":2,"denials":"""
                + expected
                + ""","stalled":0,"quits":0,"repos":[{"repo":"o/a","sessions":2,"denials":"""
                + expected
                + ""","stalled":0}],"top_commands":[]}""",
            actual: SessionDenialsSummary.Summarise(day)
        );
    }

    // A literal compares exactly with a literal but as its double with a double, so 10000000000000000 (a) equals the
    // double 1e16 (b), which equals 10000000000000001 (c), which is more than a: only glibc's merge sort's comparisons
    // give jq's order
    [Fact]
    public static void RepositoriesWhoseCountsDoNotCompareConsistentlyComeInMergeSortOrder()
    {
        string day =
            Line(repo: "a", denials: "10000000000000000", stalled: "0", commands: "-")
            + Line(repo: "b", denials: "5000000000000000", stalled: "0", commands: "-")
            + Line(repo: "b", denials: "5000000000000000", stalled: "0", commands: "-")
            + Line(repo: "c", denials: "10000000000000001", stalled: "0", commands: "-");

        Assert.Equal(
            expected: """{"sessions":4,"denials":3e+16,"stalled":0,"quits":0,"repos":["""
                + """{"repo":"a","sessions":1,"denials":10000000000000000,"stalled":0},"""
                + """{"repo":"b","sessions":2,"denials":1e+16,"stalled":0},"""
                + """{"repo":"c","sessions":1,"denials":10000000000000001,"stalled":0}],"top_commands":[]}""",
            actual: SessionDenialsSummary.Summarise(day)
        );
    }

    [Fact]
    public static void FiveRepositoriesWhoseCountsDoNotCompareConsistentlyComeInMergeSortOrder()
    {
        string day =
            Line(repo: "a", denials: "10000000000000001", stalled: "0", commands: "-")
            + Line(repo: "b", denials: "5000000000000000", stalled: "0", commands: "-")
            + Line(repo: "b", denials: "5000000000000000", stalled: "0", commands: "-")
            + Line(repo: "c", denials: "10000000000000000", stalled: "0", commands: "-")
            + Line(repo: "d", denials: "10000000000000002", stalled: "0", commands: "-")
            + Line(repo: "e", denials: "5000000000000001", stalled: "0", commands: "-")
            + Line(repo: "e", denials: "5000000000000001", stalled: "0", commands: "-");

        Assert.Equal(
            expected: """{"sessions":7,"denials":5e+16,"stalled":0,"quits":0,"repos":["""
                + """{"repo":"d","sessions":1,"denials":10000000000000002,"stalled":0},"""
                + """{"repo":"e","sessions":2,"denials":10000000000000002,"stalled":0},"""
                + """{"repo":"a","sessions":1,"denials":10000000000000001,"stalled":0},"""
                + """{"repo":"b","sessions":2,"denials":1e+16,"stalled":0},"""
                + """{"repo":"c","sessions":1,"denials":10000000000000000,"stalled":0}],"top_commands":[]}""",
            actual: SessionDenialsSummary.Summarise(day)
        );
    }

    // jv_cmp takes nan as null, below every number (another nan included), so -nan keys come first in input order
    [Fact]
    public static void NanCountsComeFirst()
    {
        string day =
            Line(repo: "a", denials: "5", stalled: "0", commands: "-")
            + Line(repo: "b", denials: "nan", stalled: "0", commands: "-")
            + Line(repo: "c", denials: "7", stalled: "0", commands: "-")
            + Line(repo: "d", denials: "-nan", stalled: "0", commands: "-")
            + Line(repo: "e", denials: "1", stalled: "0", commands: "-")
            + Line(repo: "f", denials: "nan", stalled: "1", commands: "-");

        Assert.Equal(
            expected: """{"sessions":6,"denials":null,"stalled":1,"quits":0,"repos":["""
                + """{"repo":"b","sessions":1,"denials":null,"stalled":0},"""
                + """{"repo":"d","sessions":1,"denials":null,"stalled":0},"""
                + """{"repo":"f","sessions":1,"denials":null,"stalled":1},"""
                + """{"repo":"c","sessions":1,"denials":7,"stalled":0},"""
                + """{"repo":"a","sessions":1,"denials":5,"stalled":0},"""
                + """{"repo":"e","sessions":1,"denials":1,"stalled":0}],"top_commands":[]}""",
            actual: SessionDenialsSummary.Summarise(day)
        );
    }

    // An infinite literal, a finite literal whose double is infinite and an infinite double all tie on their doubles
    [Fact]
    public static void InfiniteCountsTieWithOtherHugeCounts()
    {
        string day =
            Line(repo: "a", denials: "inf", stalled: "0", commands: "-")
            + Line(repo: "b", denials: "1e400", stalled: "0", commands: "-")
            + Line(repo: "c", denials: "1e308", stalled: "0", commands: "-")
            + Line(repo: "c", denials: "1e308", stalled: "0", commands: "-")
            + Line(repo: "d", denials: "-inf", stalled: "0", commands: "-")
            + Line(repo: "e", denials: "1E+384", stalled: "0", commands: "-");

        Assert.Equal(
            expected: """{"sessions":6,"denials":null,"stalled":0,"quits":0,"repos":["""
                + """{"repo":"a","sessions":1,"denials":1.7976931348623157e+308,"stalled":0},"""
                + """{"repo":"b","sessions":1,"denials":1E+400,"stalled":0},"""
                + """{"repo":"c","sessions":2,"denials":1.7976931348623157e+308,"stalled":0},"""
                + """{"repo":"e","sessions":1,"denials":1E+384,"stalled":0},"""
                + """{"repo":"d","sessions":1,"denials":-1.7976931348623157e+308,"stalled":0}],"top_commands":[]}""",
            actual: SessionDenialsSummary.Summarise(day)
        );
    }

    // Zeros of every form tie, keeping repository order
    [Fact]
    public static void ZeroCountsKeepTheirForm()
    {
        string day =
            Line(repo: "a", denials: "-0", stalled: "0", commands: "-")
            + Line(repo: "b", denials: "0e5", stalled: "0", commands: "-")
            + Line(repo: "c", denials: "0.000", stalled: "0", commands: "-")
            + Line(repo: "d", denials: "0", stalled: "1", commands: "-")
            + Line(repo: "e", denials: "-0e-7", stalled: "0", commands: "-");

        Assert.Equal(
            expected: """{"sessions":5,"denials":0,"stalled":1,"quits":0,"repos":["""
                + """{"repo":"d","sessions":1,"denials":0,"stalled":1},"""
                + """{"repo":"a","sessions":1,"denials":-0,"stalled":0},"""
                + """{"repo":"b","sessions":1,"denials":0E+5,"stalled":0},"""
                + """{"repo":"c","sessions":1,"denials":0.000,"stalled":0},"""
                + """{"repo":"e","sessions":1,"denials":-0E-7,"stalled":0}],"top_commands":[]}""",
            actual: SessionDenialsSummary.Summarise(day)
        );
    }

    // The bytes as jq -R -s reads them: NUL kept, CR kept, no BOM removed, a last line without its newline, and bytes
    // that are not UTF-8 replaced, where a sequence cut short by a newline takes the newline into its U+FFFD
    [Theory]
    [InlineData(
        "t\to/a\0\tIssue\t1\t1\t0\t0\tx\0y,\0\n",
        """{"sessions":1,"denials":1,"stalled":0,"quits":0,"repos":[{"repo":"o/a\u0000","sessions":1,"denials":1,"""
            + "\""
            + """stalled":0}],"top_commands":[{"name":"\u0000","count":1},{"name":"x\u0000y","count":1}]}"""
    )]
    [InlineData(
        "t\to/a\tIssue\t1\t1\t0\t0\t-\r\nt\to/b\tIssue\t1\t2\t0\t0\ta,b\r\n",
        """{"sessions":2,"denials":3,"stalled":0,"quits":0,"repos":[{"repo":"o/b","sessions":1,"denials":2,"""
            + "\""
            + """stalled":0},{"repo":"o/a","sessions":1,"denials":1,"stalled":0}],"top_commands":[{"""
            + "\""
            + """name":"-\r","""
            + "\""
            + """count":1},{"name":"a","count":1},{"name":"b\r","count":1}]}"""
    )]
    [InlineData(
        "t\to/a\tIssue\t1\t1\t0\t0\t-\nt\to/b\tIssue\t1\t2\t0\t0\t-",
        """{"sessions":2,"denials":3,"stalled":0,"quits":0,"repos":[{"repo":"o/b","sessions":1,"denials":2,"""
            + "\""
            + """stalled":0},{"repo":"o/a","sessions":1,"denials":1,"stalled":0}],"top_commands":[]}"""
    )]
    [InlineData(
        "\ufefft\to/a\tIssue\t1\t1\t0\t0\t-\n",
        """{"sessions":1,"denials":1,"stalled":0,"quits":0,"repos":[{"repo":"o/a","sessions":1,"denials":1,"""
            + "\""
            + """stalled":0}],"top_commands":[]}"""
    )]
    [InlineData(
        "t\to/\u0001\u001f\u007f\"\\\b\f\r\tIssue\t1\t1\t0\t0\t\u2028,\U0001F600,\uFFFD,\u0085\n",
        """{"sessions":1,"denials":1,"stalled":0,"quits":0,"repos":[{"repo":"o/\u0001\u001f\u007f\"\\\b\f\r","""
            + "\""
            + """sessions":1,"denials":1,"stalled":0}],"top_commands":[{"name":"""
            + "\"\u0085\",\"count\":1},"
            + "{\"name\":\"\u2028\",\"count\":1},{\"name\":\"\uFFFD\",\"count\":1},"
            + "{\"name\":\"\U0001F600\",\"count\":1}]}"
    )]
    public static void TheFileIsReadAsJqReadsRawInput(string content, string expected)
    {
        Assert.Equal(
            expected: expected + "\n",
            actual: Encoding.UTF8.GetString(SessionDenialsSummary.SummariseRawInput(Encoding.UTF8.GetBytes(content)))
        );
    }

    [Theory]
    [InlineData(
        "74096f2fe20a" + "74096f2f62094973737565093109320930093009 2d0a",
        """{"sessions":1,"denials":1,"stalled":0,"quits":0,"repos":[{"repo":"o/"""
            + "\uFFFD"
            + """t","sessions":1,"denials":1,"""
            + "\""
            + """stalled":0}],"top_commands":[{"name":"0","count":1}]}"""
    )]
    [InlineData(
        "74096f2fffc0afeda080f4908080094973737565093109310930093009e282 2c800a",
        """{"sessions":1,"denials":1,"stalled":0,"quits":0,"repos":[{"repo":"o/"""
            + "\uFFFD\uFFFD\uFFFD\uFFFD\uFFFD\","
            + "\""
            + """sessions":1,"denials":1,"stalled":0}],"top_commands":[{"name":"""
            + "\"\uFFFD\",\"count\":2}]}"
    )]
    public static void BytesThatAreNotUtf8AreReplacedAsJqReplacesThem(string hex, string expected)
    {
        byte[] content = Convert.FromHexString(hex.Replace(oldValue: " ", newValue: "", StringComparison.Ordinal));

        Assert.Equal(
            expected: expected + "\n",
            actual: Encoding.UTF8.GetString(SessionDenialsSummary.SummariseRawInput(content))
        );
    }

    // jq reads 4091 bytes of a line at a time, and reads on to finish a character the read cut: a whole character
    // across the edge is kept, but a sequence cut short there by a newline swallows the newline, joining two lines
    [Fact]
    public static void ACharacterAcrossJqsReadEdgeIsKept()
    {
        byte[] content = [.. "t\t"u8, .. Enumerable.Repeat((byte)'x', 4087), .. "\U0001F600\tIssue\t1\t3\t0\t0\t-\n"u8];
        string repository = new string(c: 'x', count: 4087) + "\U0001F600";

        Assert.Equal(
            expected: """{"sessions":1,"denials":3,"stalled":0,"quits":0,"repos":[{"repo":"""
                + "\""
                + repository
                + "\""
                + ""","sessions":1,"denials":3,"stalled":0}],"top_commands":[]}"""
                + "\n",
            actual: Encoding.UTF8.GetString(SessionDenialsSummary.SummariseRawInput(content))
        );
    }

    [Fact]
    public static void ASequenceCutShortAtJqsReadEdgeTakesTheNewline()
    {
        byte[] content =
        [
            .. "t\t"u8,
            .. Enumerable.Repeat((byte)'x', 4089),
            0xE2,
            0x82,
            .. "\nt\to/b\tIssue\t1\t2\t0\t0\t-\n"u8,
        ];

        Assert.Equal(
            expected: """{"sessions":1,"denials":2,"stalled":0,"quits":0,"repos":[{"repo":"o/b","sessions":1,"""
                + "\""
                + """denials":2,"stalled":0}],"top_commands":[]}"""
                + "\n",
            actual: Encoding.UTF8.GetString(SessionDenialsSummary.SummariseRawInput(content))
        );
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("x y")]
    public static void ADenialCountJqCannotReadIsZero(string denials)
    {
        string day = Line(repo: "o/a", denials: denials, stalled: "0", commands: "-");

        Assert.StartsWith(
            expectedStartString: """{"sessions":1,"denials":0,""",
            actualString: SessionDenialsSummary.Summarise(day),
            comparisonType: StringComparison.Ordinal
        );
    }

    // jq prints the summary of the empty input it slurped, says it could not open the file and exits 2
    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task AFileThatCannotBeOpenedIsJqsFailureAsync()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("session-denials-");

        try
        {
            string file = root.FullName + "/session-denials.2026-11-24";
            await File.WriteAllTextAsync(
                path: file,
                contents: Line(repo: "o/a", denials: "1", stalled: "0", commands: "-"),
                cancellationToken: this.CancellationToken()
            );
            File.SetUnixFileMode(path: file, mode: UnixFileMode.None);

            if (UnixFiles.EffectiveUser() == 0)
            {
                // root opens it anyway
                return;
            }

            StateResult result = await StateQueries.SessionDenialsSummaryAsync(
                file: file,
                cancellationToken: this.CancellationToken()
            );

            Assert.Equal(expected: StateQueries.JqFailed, actual: result.ExitCode);
            Assert.Equal(expected: EMPTY_DAY + "\n", actual: Encoding.UTF8.GetString(result.Output.Span));
            Assert.Equal(
                expected: "jq: error: Could not open file " + file + ": Permission denied",
                actual: result.Warning
            );
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    // [ ! -f ] prints null: nothing there, or a directory
    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task NoFileIsNullAsync()
    {
        StateResult result = await StateQueries.SessionDenialsSummaryAsync(
            file: "/nowhere/session-denials.2026-11-24",
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: StateQueries.Answered, actual: result.ExitCode);
        Assert.Equal(expected: "null", actual: Encoding.UTF8.GetString(result.Output.Span));
    }

    private static string Line(string repo, string denials, string stalled, string commands)
    {
        return string.Join(
                separator: '\t',
                "2026-11-24T10:00:00+00:00",
                repo,
                "Issue",
                "1",
                denials,
                stalled,
                "0",
                commands
            ) + "\n";
    }
}
