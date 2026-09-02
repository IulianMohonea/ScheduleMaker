using ProiectOrarV2.Algorithm.Settings;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// The school day: one period axis for every class, with fixed ends, the two shift windows on it,
/// and the label-only wall-clock formatting that must never feed a constraint.
/// <para>
/// A shift is a <b>window</b>, not a second origin: period 4 is 11:30 for everyone, and an afternoon
/// class's day simply may not begin before it. There were two origins once — an afternoon class's
/// period 0 meant 11:00 while a morning class's meant 07:00 — which is why a period index and a clock
/// hour had to be told apart everywhere. They differ by a constant now
/// (<see cref="SchoolSettings.StartingHour"/>), whichever shift a class is on.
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
    public void AMorningClassGetsTheWholeDay()
    {
        var settings = Settings();

        // Domain.Class leaves MaxHoursPerDay null, which is the default for imported classes too.
        var window = settings.GetDayWindow(Domain.Class(1, "5A"));

        Assert.Equal(0, window.FirstPeriod);
        Assert.Equal(12, window.EndPeriodExclusive);
        Assert.Equal(12, settings.GetScheduleWindowPeriods(Domain.Class(1, "5A")));
    }

    [Fact]
    public void AnAfternoonClassStartsAtItsShiftsHour()
    {
        var settings = Settings();

        // 11:30 with the Unirea numbers: period 4 of the shared axis, same axis as everyone else.
        var window = settings.GetDayWindow(Domain.Class(2, "9A", morningShift: false));

        Assert.Equal(4, window.FirstPeriod);
        Assert.Equal(12, window.EndPeriodExclusive);
        Assert.Equal(8, window.PeriodCount);
        Assert.Equal("11:30", settings.FormatPeriodStart(Domain.Class(2, "9A", morningShift: false), window.FirstPeriod));
    }

    [Fact]
    public void AClassOwnLimitShortensItsWindowFromItsShiftsHour()
    {
        var settings = Settings();

        Assert.Equal(new ClassDayWindow(0, 6), settings.GetDayWindow(Domain.Class(1, "5A", maxHoursPerDay: 6)));
        Assert.Equal(
            new ClassDayWindow(4, 10),
            settings.GetDayWindow(Domain.Class(2, "9A", morningShift: false, maxHoursPerDay: 6)));
    }

    [Fact]
    public void NoWindowReachesPastTheDaysLastHour()
    {
        var settings = Settings();

        // Neither a limit longer than the day nor a shift can push a lesson past LastStartingHour.
        Assert.Equal(new ClassDayWindow(0, 12), settings.GetDayWindow(Domain.Class(1, "5A", maxHoursPerDay: 20)));
        Assert.Equal(
            new ClassDayWindow(4, 12),
            settings.GetDayWindow(Domain.Class(2, "9A", morningShift: false, maxHoursPerDay: 20)));
    }

    [Fact]
    public void AnAfternoonShiftLaterThanTheDayIsClampedIntoIt()
    {
        var settings = Settings(startingHour: 8, lastStartingHour: 13);
        settings.AfternoonStartingHour = 20;

        // Absurd input, but it must still leave the class an hour to be taught in.
        var window = settings.GetDayWindow(Domain.Class(1, "9A", morningShift: false));

        Assert.Equal(5, window.FirstPeriod);
        Assert.Equal(1, window.PeriodCount);
    }

    [Fact]
    public void AShorterDayShortensEveryWindow()
    {
        var settings = Settings(startingHour: 8, lastStartingHour: 13);

        Assert.Equal(6, settings.PeriodsPerDay);
        Assert.Equal(6, settings.GetScheduleWindowPeriods(Domain.Class(1, "5A")));
        Assert.Equal(4, settings.GetScheduleWindowPeriods(Domain.Class(1, "5A", maxHoursPerDay: 4)));
    }

    // --- Which shift a class is on -----------------------------------------------------------

    [Fact]
    public void TheAfternoonGradesRuleIsTheSchoolsOwn()
    {
        var settings = new SchoolSettings();

        // Unirea: grades 5–8 and 11–12 in the morning, 9–10 in the afternoon, every section alike.
        foreach (string morning in new[] { "5A", "6B", "7A", "8B", "11A", "11F", "12A", "12F" })
        {
            Assert.True(settings.IsMorningShiftClass(morning), morning);
        }

        foreach (string afternoon in new[] { "9A", "9G", "10A", "10D" })
        {
            Assert.False(settings.IsMorningShiftClass(afternoon), afternoon);
        }
    }

    [Fact]
    public void AClassWhoseNameHasNoGradeIsATreatedAsMorning()
    {
        var settings = new SchoolSettings();

        Assert.True(settings.IsMorningShiftClass("Pregatitoare"));
        Assert.True(settings.IsMorningShiftClass(null));
    }

    [Fact]
    public void EmptyAfternoonGradesMeanOneMorningShift()
    {
        var settings = Settings();
        settings.AfternoonGrades = Array.Empty<int>();

        Assert.True(settings.IsMorningShiftClass("9A"));
        Assert.True(settings.IsMorningShiftClass("10A"));
    }

    // --- A pin outranks the shift ------------------------------------------------------------

    [Fact]
    public void APinEarlierThanTheShiftWidensTheWindowToReachIt()
    {
        var window = new ClassDayWindow(4, 12);

        Assert.Equal(new ClassDayWindow(1, 12), window.Widened(1));
        // A pin inside the window changes nothing, and one past its end extends it.
        Assert.Equal(new ClassDayWindow(4, 12), window.Widened(6));
        Assert.Equal(new ClassDayWindow(4, 12), window.Widened(11));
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
