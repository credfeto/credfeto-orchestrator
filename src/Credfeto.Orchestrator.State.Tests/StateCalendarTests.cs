using System.IO;
using System.Runtime.Versioning;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// date -d "<day> -<n> day" +%Y-%m-%d as GNU coreutils 9.12 on glibc 2.44 prints it in the time zone TZ and TZDIR
// give (each expected answer is what date printed on the build host), and what the tool refuses because lib/state
// never passes it
[SupportedOSPlatform("linux")]
public sealed class StateCalendarTests : TestBase
{
    // A zone that skips midnight: on 2026-03-08 its clocks go from 00:00 to 01:00
    private const string SKIPS_MIDNIGHT = "America/Havana";

    [Theory]
    [InlineData("2026-11-28", "1", "2026-11-27")]
    [InlineData("2026-11-28", "0", "2026-11-28")]
    [InlineData("2026-11-28", "30", "2026-10-29")]
    [InlineData("2026-03-01", "1", "2026-02-28")]
    [InlineData("2024-03-01", "1", "2024-02-29")]
    [InlineData("2026-01-01", "1", "2025-12-31")]
    [InlineData("2026-11-28", "99999", "1753-02-13")]
    [InlineData("1000-01-01", "1", "0999-12-31")]
    [InlineData("0999-12-31", "0", "0999-12-31")]
    [InlineData("9999-12-31", "1", "9999-12-30")]
    [InlineData("2026-11-28", "999999", "-711-01-01")]
    public static void TheDayIsWholeCalendarDaysBefore(string day, string days, string expected)
    {
        Assert.Equal(expected: expected, actual: Before(day: day, days: days, timeZone: "UTC", directory: null));
    }

    [Theory]
    [InlineData("2026-02-30")]
    [InlineData("2026-13-01")]
    [InlineData("2026-11-00")]
    public static void ADayThatIsNotARealDateFails(string day)
    {
        Assert.Null(Before(day: day, days: "1", timeZone: "UTC", directory: null));
    }

    [Theory]
    [InlineData("America/Havana", "2026-03-08", "1", null)]
    [InlineData("America/Havana", "2026-03-09", "1", "2026-03-08")]
    [InlineData("America/Havana", "2026-04-07", "30", "2026-03-08")]
    [InlineData("America/Havana", "2026-03-10", "1", "2026-03-09")]
    [InlineData("Pacific/Apia", "2011-12-31", "1", "2011-12-29")]
    [InlineData("Pacific/Apia", "2011-12-30", "1", null)]
    [InlineData("Africa/Cairo", "2026-04-25", "1", "2026-04-24")]
    [InlineData("America/Asuncion", "2024-10-06", "1", null)]
    [InlineData("America/Santiago", "2026-09-06", "1", null)]
    [InlineData(":America/Havana", "2026-03-08", "0", null)]
    [InlineData("Nope/Zone", "2026-11-28", "1", "2026-11-27")]
    [InlineData("", "2026-11-28", "1", "2026-11-27")]
    [InlineData("CET-1CEST", "2040-07-01", "1", "2040-06-30")]
    [InlineData("GMT0BST,M3.5.0/1,M10.5.0", "2026-11-28", "1", "2026-11-27")]
    [InlineData("XXX3YYY,M3.2.0/0,M11.1.0/0", "2026-03-08", "1", null)]
    [InlineData("XXX3YYY,M3.2.0/0,M11.1.0/0", "2026-03-09", "1", "2026-03-08")]
    public static void TheTimeZoneDecidesWhichMidnightsThereAre(
        string timeZone,
        string day,
        string days,
        string? expected
    )
    {
        Assert.Equal(expected: expected, actual: Before(day: day, days: days, timeZone: timeZone, directory: null));
    }

    [Fact]
    public static void AnEmptyTimeZoneIsUtcWithoutAZoneDirectory()
    {
        string? actual = Before(day: "2026-11-28", days: "1", timeZone: string.Empty, directory: "/nonexistent");

        Assert.Equal(expected: "2026-11-27", actual: actual);
    }

    [Fact]
    public static void TheZoneDirectoryAndAnAbsolutePathFindTheZoneFile()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("state-calendar-");

        try
        {
            string here = directory.FullName + "/Here";
            File.Copy(sourceFileName: "/usr/share/zoneinfo/" + SKIPS_MIDNIGHT, destFileName: here);

            Assert.Null(Before(day: "2026-03-08", days: "1", timeZone: "Here", directory: directory.FullName));
            Assert.Null(Before(day: "2026-03-08", days: "1", timeZone: here, directory: null));
            Assert.Equal(
                expected: "2026-03-07",
                actual: Before(day: "2026-03-08", days: "1", timeZone: SKIPS_MIDNIGHT, directory: directory.FullName)
            );
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("2026-1-28", "1")]
    [InlineData("", "1")]
    [InlineData("2026-11-28x", "1")]
    [InlineData("2026-11-28", "")]
    [InlineData("2026-11-28", "007")]
    [InlineData("2026-11-28", "-1")]
    [InlineData("2026-11-28", "+1")]
    [InlineData("2026-11-28", " 1")]
    [InlineData("2026-11-28", "1 ")]
    [InlineData("2026-11-28", "1e3")]
    [InlineData("2026-11-28", "99999999")]
    public static void ADayOrCountLibStateNeverPassesIsRefused(string day, string days)
    {
        Assert.Throws<StateRefusedException>(() => Before(day: day, days: days, timeZone: "UTC", directory: null));
    }

    [Theory]
    [InlineData("UTC", "2026-11-28", "30", "2026-10-29")]
    [InlineData(null, "2026-11-28", "30", "2026-10-29")]
    [InlineData("", "2026-11-28", "30", "2026-10-29")]
    [InlineData(":Europe/London", "2026-11-28", "1", "2026-11-27")]
    [InlineData(SKIPS_MIDNIGHT, "2026-03-10", "1", "2026-03-09")]
    public static void ThePruneTakesZoneFilesAndPlainMidnights(
        string? timeZone,
        string day,
        string days,
        string expected
    )
    {
        Assert.Equal(
            expected: expected,
            actual: StateCalendar.DaysBeforeStrictly(day: day, days: days, timeZone: timeZone, directory: null)
        );
    }

    [Theory]
    [InlineData("Nope/Zone", "2026-11-28", "1")]
    [InlineData("GMT0BST,M3.5.0/1,M10.5.0", "2026-11-28", "1")]
    [InlineData(":", "2026-11-28", "1")]
    [InlineData("/etc/localtime", "2026-11-28", "1")]
    [InlineData("../etc/localtime", "2026-11-28", "1")]
    [InlineData(SKIPS_MIDNIGHT, "2026-03-08", "0")]
    [InlineData(SKIPS_MIDNIGHT, "2026-03-09", "1")]
    [InlineData("UTC", "2026-02-30", "1")]
    [InlineData("UTC", "1000-01-01", "1")]
    [InlineData("UTC", "0999-12-31", "0")]
    public static void ThePruneRefusesWhatItDidBefore(string timeZone, string day, string days)
    {
        Assert.Throws<StateRefusedException>(() =>
            StateCalendar.DaysBeforeStrictly(day: day, days: days, timeZone: timeZone, directory: null)
        );
    }

    private static string? Before(string day, string days, string? timeZone, string? directory)
    {
        return StateCalendar.DaysBefore(day: day, days: days, timeZone: timeZone, directory: directory);
    }

    [Theory]
    [InlineData("2026-11-28", true)]
    [InlineData("0000-00-00", true)]
    [InlineData("9999-99-99", true)]
    [InlineData("2026-11-2", false)]
    [InlineData("2026-11-288", false)]
    [InlineData("2026/11/28", false)]
    [InlineData("2026-11-2x", false)]
    [InlineData(" 2026-11-2", false)]
    [InlineData("", false)]
    public static void TheDateShapeIsFourTwoAndTwoAsciiDigits(string text, bool expected)
    {
        Assert.Equal(expected: expected, actual: StateCalendar.IsDateShape(text));
    }
}
