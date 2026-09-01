using ProiectOrarV2.Algorithm.Settings;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// The period-index / clock-hour split — the one convention the whole codebase rests on — plus the
/// third, label-only wall-clock timeline that must never feed a constraint.
/// </summary>
public class SchoolSettingsTests
{
    private static SchoolSettings Settings(int morningHour = 7, int afternoonHour = 13) =>
        new() { StartingHourMorning = morningHour, StartingHourAfternoon = afternoonHour };

    [Fact]
    public void GetClockHour_IsTheShiftStartPlusThePeriodIndex()
    {
        var settings = Settings();

        Assert.Equal(7, settings.GetClockHour(Domain.Class(1, "5A"), 0));
        Assert.Equal(10, settings.GetClockHour(Domain.Class(1, "5A"), 3));
        Assert.Equal(13, settings.GetClockHour(Domain.Class(2, "9A", morningShift: false), 0));
        Assert.Equal(16, settings.GetClockHour(Domain.Class(2, "9A", morningShift: false), 3));
    }

    [Fact]
    public void TheSamePeriodIsADifferentClockHourInEachShift()
    {
        var settings = Settings();
        var morning = Domain.Class(1, "5A");
        var afternoon = Domain.Class(2, "9A", morningShift: false);

        Assert.NotEqual(settings.GetClockHour(morning, 0), settings.GetClockHour(afternoon, 0));

        // ...and different periods can land on the same clock hour, which is exactly why every
        // teacher-level check compares clock hours rather than period indices.
        Assert.Equal(settings.GetClockHour(morning, 6), settings.GetClockHour(afternoon, 0));
    }

    [Fact]
    public void GetScheduleWindowPeriods_GivesAMorningClassItsOwnDailyLimit()
    {
        var settings = Settings();

        Assert.Equal(6, settings.GetScheduleWindowPeriods(Domain.Class(1, "5A", maxHoursPerDay: 6)));
    }

    [Fact]
    public void GetScheduleWindowPeriods_LetsAnAfternoonClassReachTheEndOfTheSharedRoomTimeline()
    {
        // 16 periods of shared room timeline, afternoon starting 6 hours in, so an afternoon class
        // may be placed across 10 periods even though it only ever teaches MaxHoursPerDay of them.
        var settings = Settings();
        settings.RoomDayLengthPeriods = 16;

        Assert.Equal(10, settings.GetScheduleWindowPeriods(Domain.Class(2, "9A", morningShift: false, maxHoursPerDay: 6)));
    }

    [Fact]
    public void GetScheduleWindowPeriods_NeverShrinksBelowTheClassDailyLimit()
    {
        var settings = Settings();
        settings.RoomDayLengthPeriods = 8;

        Assert.Equal(9, settings.GetScheduleWindowPeriods(Domain.Class(2, "9A", morningShift: false, maxHoursPerDay: 9)));
    }

    // --- Wall-clock labels (cosmetic only) ---------------------------------------------------

    [Fact]
    public void FormatPeriodRange_FollowsTheShiftsRingingMinute()
    {
        var settings = Settings();
        settings.StartingMinuteMorning = 30;

        Assert.Equal("07:30-08:30", settings.FormatPeriodRange(Domain.Class(1, "5A"), 0));
        Assert.Equal("08:30", settings.FormatPeriodStart(Domain.Class(1, "5A"), 1));
    }

    [Fact]
    public void FormatAxisHour_UsesARealTimeOnlyWhenBothShiftsRingOnTheSameMinute()
    {
        var aligned = Settings();
        aligned.StartingMinuteMorning = 30;
        aligned.StartingMinuteAfternoon = 30;

        Assert.True(aligned.ShiftMinutesAligned);
        Assert.Equal("09:30", aligned.FormatAxisHour(9));

        var unaligned = Settings();
        unaligned.StartingMinuteMorning = 30;
        unaligned.StartingMinuteAfternoon = 0;

        // One row of the shared axis serves both shifts, so stamping either shift's minutes on it
        // would be wrong for the other: it drops to the bare hour instead.
        Assert.False(unaligned.ShiftMinutesAligned);
        Assert.Equal("9", unaligned.FormatAxisHour(9));
    }

    [Fact]
    public void RingingMinutesDoNotMoveTheConstraintTimeline()
    {
        var early = Settings();
        var late = Settings();
        late.StartingMinuteMorning = 30;
        late.StartingMinuteAfternoon = 45;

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
