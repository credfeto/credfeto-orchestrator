using System.Text;
using Credfeto.Orchestrator.State;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class GnuMessagesTests : TestBase
{
    [Theory]
    [InlineData(false, "mkdir: cannot create directory '/a/b': No such file or directory\n")]
    [InlineData(true, "mkdir: cannot create directory ‘/a/b’: No such file or directory\n")]
    public static void MkdirsLineQuotesThePathAsItsLocaleDoes(bool utf8, string expected)
    {
        byte[] path = "/a/b"u8.ToArray();

        Assert.Equal(
            expected: expected,
            actual: Encoding.UTF8.GetString(
                GnuMessages.MakeDirectory(failure: new(Path: path, Shown: path, Error: 2, Stat: false), utf8: utf8)
            )
        );
    }

    [Fact]
    public static void MkdirsStatLineSaysCannotStat()
    {
        byte[] path = "/a"u8.ToArray();

        Assert.Equal(
            expected: "mkdir: cannot stat '/a': Permission denied\n",
            actual: Encoding.UTF8.GetString(
                GnuMessages.MakeDirectory(failure: new(Path: path, Shown: path, Error: 13, Stat: true), utf8: false)
            )
        );
    }

    [Fact]
    public static void FlocksLineNamesTheDescriptor()
    {
        Assert.Equal(
            expected: "flock: 10: Bad file descriptor\n",
            actual: Encoding.UTF8.GetString(GnuMessages.Lock(descriptor: 10, error: 9))
        );
    }

    [Theory]
    [InlineData(true, false, "date: invalid date '2026-13-45 -1 day'\n")]
    [InlineData(false, false, "date: invalid date '2026-13-45 +1 day'\n")]
    [InlineData(true, true, "date: invalid date ‘2026-13-45 -1 day’\n")]
    public static void DatesLineQuotesWhatItWasAsked(bool before, bool utf8, string expected)
    {
        Assert.Equal(
            expected: expected,
            actual: Encoding.UTF8.GetString(GnuMessages.InvalidDate(day: "2026-13-45"u8, before: before, utf8: utf8))
        );
    }
}
