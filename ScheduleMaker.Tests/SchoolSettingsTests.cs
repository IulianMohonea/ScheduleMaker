using ProiectOrarV2.Algorithm.Settings;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// The school day: one timeline for every class, with fixed ends, plus the label-only wall-clock
/// formatting that must never feed a constraint.
/// <para>
/// There used to be two shift start hours here, which is why a period index and a clock hour had to
/// be told apart everywhere. They now differ by a constant — <see cref="SchoolSettings.StartingHour"/>
/// — and <see cref="Class.IsMorningShift"/> no longer decides when a class starts, which is what lets
/// an afternoon class begin at 09:30 when the school needs it to.
/// </para>
/// </summary>
public class SchoolSettingsTests
{
    private static SchoolSettings Settings(int startingHour = 7, int lastStartingHour = 18) =>
        new() { StartingHour = startingHour, LastStartingHour = lastStartingHour };

    [Fact]
    public void DefaultsAreTheSchoolsDay()
    {
        var settings = new SchoolSettings();

        // 07:30 to 18:30 inclusive: what UnireaSettings.json states, and what the code falls back to.
        Assert.Equal(7, settings.StartingHour);
        Assert.Equal(30, settings.StartingMinute);
        Assert.Equal(18, settings.LastStartingHour);
        Assert.Equal(12, settings.PeriodsPerDay);
    }

    [Fact]
    public void GetClockHour_IsTheDayStartPlusThePeriodIndex_WhicheverShiftTheClassIsFlaggedAs()
    {
        var settings = Settings();
        var morning = Domain.Class(1, "5A");
        var afternoon = Domain.Class(2, "9A", morningShift: false);

        Assert.Equal(7, settings.GetClockHour(morning, 0));
        Assert.Equal(10, settings.GetClockHour(morning, 3));

        // The shift flag is a label: an afternoon class's period 0 is the same hour as a morning
        // class's, so it may be placed early when that is what the school needs.
        Assert.Equal(7, settings.GetClockHour(afternoon, 0));
        Assert.Equal(settings.GetClockHour(morning, 3), settings.GetClockHour(afternoon, 3));
    }

    [Fact]
    public void APeriodIndexAndAClockHourNowDifferOnlyByTheDayStart()
    {
        var settings = Settings(startingHour: 7);

        for (int period = 0; period < settings.PeriodsPerDay; period++)
        {
            Assert.Equal(7 + period, settings.GetClockHour(Domain.Class(1, "5A"), period));
        }
    }

    // --- The scheduling window ---------------------------------------------------------------

    [Fact]
    public void GetScheduleWindowPeriods_IsTheWholeDayWhenAClassSetsNoLimit()
    {
        var settings = Settings();

        // Domain.Class leaves MaxHoursPerDay null, which is the default for imported classes too.
        Assert.Equal(12, settings.GetScheduleWindowPeriods(Domain.Class(1, "5A")));
        Assert.Equal(12, settings.GetScheduleWindowPeriods(Domain.Class(2, "9A", morningShift: false)));
    }

    [Fact]
    public void GetScheduleWindowPeriods_HonoursAClassOwnLimitWhenItHasOne()
    {
        var settings = Settings();

        Assert.Equal(6, settings.GetScheduleWindowPeriods(Domain.Class(1, "5A", maxHoursPerDay: 6)));
    }

    [Fact]
    public void GetScheduleWindowPeriods_NeverReachesPastTheDaysLastHour()
    {
        var settings = Settings();

        // A limit longer than the day cannot push a lesson past LastStartingHour.
        Assert.Equal(12, settings.GetScheduleWindowPeriods(Domain.Class(1, "5A", maxHoursPerDay: 20)));
    }

    [Fact]
    public void AShorterDayShortensEveryWindow()
    {
        var settings = Settings(startingHour: 8, lastStartingHour: 13);

        Assert.Equal(6, settings.PeriodsPerDay);
        Assert.Equal(6, settings.GetScheduleWindowPeriods(Domain.Class(1, "5A")));
        Assert.Equal(4, settings.GetScheduleWindowPeriods(Domain.Class(1, "5A", maxHoursPerDay: 4)));
    }

    // --- Wall-clock labels (cosmetic only) ---------------------------------------------------

    [Fact]
    public void FormatPeriodRange_FollowsTheRingingMinute()
    {
        var settings = Settings();
        settings.StartingMinute = 30;

        Assert.Equal("07:30-08:30", settings.FormatPeriodRange(Domain.Class(1, "5A"), 0));
        Assert.Equal("08:30", settings.FormatPeriodStart(Domain.Class(1, "5A"), 1));
    }

    [Fact]
    public void FormatClockHour_IsARealTimeForEveryRowOfTheSharedAxis()
    {
        var settings = Settings();
        settings.StartingMinute = 30;

        // One first hour for everyone, so a row of the axis has one honest label — no bare-hour
        // fallback for rows two shifts used to disagree about.
        Assert.Equal("09:30", settings.FormatClockHour(9));
        Assert.Equal("18:30", settings.FormatClockHour(settings.LastStartingHour));
    }

    [Fact]
    public void TheRingingMinuteDoesNotMoveTheConstraintTimeline()
    {
        var early = Settings();
        var late = Settings();
        late.StartingMinute = 45;

        var morning = Domain.Class(1, "5A");
        var afternoon = Domain.Class(2, "9A", morningShift: false);

        Assert.Equal(early.GetClockHour(morning, 4), late.GetClockHour(morning, 4));
        Assert.Equal(early.GetClockHour(afternoon, 4), late.GetClockHour(afternoon, 4));
        Assert.Equal(
            early.GetScheduleWindowPeriods(afternoon),
            late.GetScheduleWindowPeriods(afternoon));
    }

    [Fact]
    public void FormatTime_PadsToTwoDigits()
    {
        Assert.Equal("07:05", SchoolSettings.FormatTime(7, 5));
        Assert.Equal("13:00", SchoolSettings.FormatTime(13, 0));
    }
}
