using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// date -d "<day> -<n> day" +%Y-%m-%d as GNU coreutils 9 prints it, and what the tool refuses because date would
// reject the day or land somewhere else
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
    [InlineData("1000-01-02", "1", "1000-01-01")]
    [InlineData("9999-12-31", "1", "9999-12-30")]
    public static void TheDayIsWholeCalendarDaysBefore(string day, string days, string expected)
    {
        string actual = StateCalendar.DaysBefore(day: day, days: days, zone: TimeZoneInfo.Utc);

        Assert.Equal(expected: expected, actual: actual);
    }

    [Theory]
    [InlineData("2026-02-30", "1")]
    [InlineData("2026-13-01", "1")]
    [InlineData("2026-11-00", "1")]
    [InlineData("2026-1-28", "1")]
    [InlineData("", "1")]
    [InlineData("0999-12-31", "0")]
    [InlineData("1000-01-01", "1")]
    [InlineData("2026-11-28", "")]
    [InlineData("2026-11-28", "007")]
    [InlineData("2026-11-28", "-1")]
    [InlineData("2026-11-28", "+1")]
    [InlineData("2026-11-28", " 1")]
    [InlineData("2026-11-28", "1 ")]
    [InlineData("2026-11-28", "1e3")]
    [InlineData("2026-11-28", "99999999")]
    [InlineData("2026-11-28", "999999")]
    public static void ADayOrCountDateWouldNotTakeAsIsIsRefused(string day, string days)
    {
        Assert.Throws<StateRefusedException>(() =>
            StateCalendar.DaysBefore(day: day, days: days, zone: TimeZoneInfo.Utc)
        );
    }

    [Theory]
    [InlineData("2026-03-08", "0")]
    [InlineData("2026-03-09", "1")]
    [InlineData("2026-03-08", "1")]
    public static void AMidnightTheZoneSkipsIsRefused(string day, string days)
    {
        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(SKIPS_MIDNIGHT);

        Assert.Throws<StateRefusedException>(() => StateCalendar.DaysBefore(day: day, days: days, zone: zone));
    }

    [Fact]
    public static void TheDaysAroundASkippedMidnightAreStillWorkedOut()
    {
        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(SKIPS_MIDNIGHT);

        string actual = StateCalendar.DaysBefore(day: "2026-03-10", days: "1", zone: zone);

        Assert.Equal(expected: "2026-03-09", actual: actual);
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

    [Fact]
    public static void NoTimeZoneIsTheHostsAndAnEmptyOneIsUtc()
    {
        Assert.Same(expected: TimeZoneInfo.Local, actual: StateCalendar.Zone(null));
        Assert.Same(expected: TimeZoneInfo.Utc, actual: StateCalendar.Zone(string.Empty));
    }

    [Theory]
    [InlineData("Europe/London", "Europe/London")]
    [InlineData(":Europe/London", "Europe/London")]
    [InlineData("America/Havana", "America/Havana")]
    public static void ATimeZoneNamesAZoneFile(string timeZone, string expected)
    {
        Assert.Equal(expected: expected, actual: StateCalendar.Zone(timeZone).Id);
    }

    [Theory]
    [InlineData("Nope/Zone")]
    [InlineData("GMT0BST,M3.5.0/1,M10.5.0")]
    [InlineData(":")]
    [InlineData("/etc/localtime")]
    [InlineData("../etc/localtime")]
    public static void ATimeZoneGlibcWouldReadAnotherWayIsRefused(string timeZone)
    {
        Assert.Throws<StateRefusedException>(() => StateCalendar.Zone(timeZone));
    }
}
