using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.ScheduleGrading;
using ProiectOrarV2.Algorithm.Scheduling;
using ProiectOrarV2.Algorithm.Settings;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// <see cref="ScheduleFeasibilityChecker"/> — the counting arguments the engine runs before it
/// builds a model, so an over-subscribed teacher, class or room is named instead of coming back as
/// a bare <c>INFEASIBLE</c>. Pure arithmetic over a catalog: no timetable is solved here, in line
/// with the scope note in TestSetup.cs.
/// </summary>
public class ScheduleFeasibilityTests
{
    // 07:00 first hour, 18:00 last => 12 periods a day, 60 in a week.
    private static readonly SchoolSettings Settings = new() { StartingHour = 7, LastStartingHour = 18 };

    [Fact]
    public void AnOrdinaryCatalogHasNothingToReport()
    {
        var classEntity = Domain.Class(1, "9A");
        var teacher = Domain.Teacher(1, "POP ANA");
        Domain.Assignment(1, classEntity, Domain.Subject(1, "MAT"), teacher, hoursPerWeek: 4, preferredClassroom: "14");
        Domain.Assignment(2, classEntity, Domain.Subject(2, "ROM"), Domain.Teacher(2, "ION DAN"), hoursPerWeek: 4, preferredClassroom: "14");

        Assert.Empty(FindProblems(classEntity));
    }

    // --- Teachers ----------------------------------------------------------------------------

    [Fact]
    public void ATeacherOwedMoreHoursThanTheirRestrictionsLeaveIsReported()
    {
        var teacher = Domain.Teacher(1, "POP ANA");
        // Free on Friday only: 12 clock slots for 16 hours of teaching.
        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday })
        {
            teacher.Restrictions.Add(new TeacherRestriction { Day = day });
        }

        var first = Domain.Class(1, "9A");
        var second = Domain.Class(2, "9B");
        var subject = Domain.Subject(1, "MAT");
        Domain.Assignment(1, first, subject, teacher, hoursPerWeek: 8);
        Domain.Assignment(2, second, subject, teacher, hoursPerWeek: 8);

        string problem = Assert.Single(FindProblems(first, second));
        Assert.Contains("Teacher POP ANA does not have enough available hours after restrictions", problem);
        Assert.Contains("Available: 12 clock slot(s). Required: 16 hour(s)", problem);
    }

    [Fact]
    public void ACombinedLessonLabelNoLongerLetsATeacherCountTwoClassesAsOneHour()
    {
        // The combined-lesson exemption is retired: eight hours to each of two classes are sixteen
        // hours of this teacher's week, whatever label the rows carry — and Friday has twelve.
        var teacher = Domain.Teacher(1, "POP ANA");
        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday })
        {
            teacher.Restrictions.Add(new TeacherRestriction { Day = day });
        }

        var first = Domain.Class(1, "9A");
        var second = Domain.Class(2, "9B");
        var subject = Domain.Subject(1, "GER");

        Domain.Assignment(1, first, subject, teacher, hoursPerWeek: 8, sharedLessonGroupId: "GER_9");
        Domain.Assignment(2, second, subject, teacher, hoursPerWeek: 8, sharedLessonGroupId: "GER_9");

        string problem = Assert.Single(FindProblems(first, second));
        Assert.Contains("Teacher POP ANA does not have enough available hours after restrictions", problem);
        Assert.Contains("Required: 16 hour(s)", problem);
    }

    [Fact]
    public void AnAssignmentWithMoreHoursThanItsSubjectMayTakeInAWeekIsReported()
    {
        var classEntity = Domain.Class(1, "9A");
        var teacher = Domain.Teacher(1, "POP ANA");
        // One hour a day, five days: 5 hours a week is all this subject can hold.
        Domain.Assignment(1, classEntity, Domain.Subject(1, "MAT", maxHoursPerDay: 1), teacher, hoursPerWeek: 6);

        string problem = Assert.Single(FindProblems(classEntity));
        Assert.Contains("does not have enough available hours for MAT in class 9A", problem);
        Assert.Contains("Maximum after subject daily limit: 5", problem);
    }

    // --- Classes -----------------------------------------------------------------------------

    [Fact]
    public void AClassWhoseDailyLimitCannotHoldItsWeekIsReported()
    {
        // Four periods a day => 20 hours a week, against 25 required.
        var classEntity = Domain.Class(1, "9A", maxHoursPerDay: 4);
        for (int index = 1; index <= 5; index++)
        {
            Domain.Assignment(
                index, classEntity, Domain.Subject(index, $"S{index}"), Domain.Teacher(index, $"T{index}"),
                hoursPerWeek: 5);
        }

        string problem = Assert.Single(FindProblems(classEntity));
        Assert.Contains("Class 9A needs 25 hour(s) a week but its day allows only 4 period(s)", problem);
        Assert.Contains("at most 20 hour(s) fit", problem);
    }

    [Fact]
    public void ADayWhoseBlockedHoursLeaveNoRoomForItsShareIsReported()
    {
        // 10 hours a week => two a day. Monday has one period left after the blocks.
        var classEntity = Domain.Class(1, "9A");
        for (int period = 0; period < 11; period++)
        {
            classEntity.BlockedSlots.Add(new ClassBlockedSlot { Day = DayOfWeek.Monday, Period = period });
        }

        Domain.Assignment(
            1, classEntity, Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"), hoursPerWeek: 10);

        string problem = Assert.Single(FindProblems(classEntity));
        Assert.Contains("Class 9A has 2 hour(s) to place on Monday but only 1 of its 12 period(s) are free", problem);
        Assert.Contains("11 are blocked", problem);
    }

    // --- Classrooms --------------------------------------------------------------------------

    [Fact]
    public void ARoomNeededForMoreHoursThanTheWeekHasIsReported()
    {
        // Six classes, each with a room of its own, each coming to 41 for eleven hours of German:
        // 66 hours of demand for 60 slots.
        var classes = new List<Class>();
        int assignmentId = 1;

        for (int index = 1; index <= 6; index++)
        {
            var classEntity = Domain.Class(index, $"9{(char)('A' + index - 1)}");

            Domain.Assignment(
                assignmentId++, classEntity, Domain.Subject(1, "MAT"), Domain.Teacher(assignmentId, $"T{index}M"),
                hoursPerWeek: 20, preferredClassroom: $"R{index}");

            Domain.Assignment(
                assignmentId++, classEntity, Domain.Subject(2, "GER"), Domain.Teacher(assignmentId, $"T{index}G"),
                hoursPerWeek: 11, preferredClassroom: "41");

            classes.Add(classEntity);
        }

        string problem = Assert.Single(FindProblems(classes.ToArray()));
        Assert.Contains("Classroom 41 is needed for 66 hour(s) a week but the school week only has 60", problem);
    }

    [Fact]
    public void TwoClassesWhoseOwnRoomIsTheSameOneAreReportedWithTheNumbers()
    {
        // The real-data case: the workbook records every hour of both classes in room 12, which is
        // 66 hours of a 60-hour week. One room holds one class, so this has no timetable at all —
        // and the message has to say which room and by how much, because the fix is in the workbook.
        var classes = new List<Class>();
        int assignmentId = 1;

        foreach (string name in new[] { "11B", "9D" })
        {
            var classEntity = Domain.Class(assignmentId, name);
            Domain.Assignment(
                assignmentId, classEntity, Domain.Subject(1, "MAT"), Domain.Teacher(assignmentId, $"T{name}"),
                hoursPerWeek: 33, preferredClassroom: "12");

            assignmentId++;
            classes.Add(classEntity);
        }

        string problem = Assert.Single(FindProblems(classes.ToArray()));
        Assert.Contains("Classroom 12 is needed for 66 hour(s) a week but the school week only has 60", problem);
        Assert.Contains("11B 33h, 9D 33h", problem);
    }

    [Fact]
    public void ARoomNeededForMoreHoursThanADayHasIsReported()
    {
        // 31 + 29 = 60 hours, exactly the week, so the weekly count proves nothing — but the days
        // do not divide evenly, and on Monday the two need 7 + 6 hours of a 12-period day.
        var classes = new List<Class>();
        int assignmentId = 1;

        foreach ((string name, int hours) in new[] { ("11B", 31), ("9D", 29) })
        {
            var classEntity = Domain.Class(assignmentId, name);
            Domain.Assignment(
                assignmentId, classEntity, Domain.Subject(1, "MAT"), Domain.Teacher(assignmentId, $"T{name}"),
                hoursPerWeek: hours, preferredClassroom: "12");

            assignmentId++;
            classes.Add(classEntity);
        }

        var problems = FindProblems(classes.ToArray());
        Assert.Contains(problems, problem =>
            problem.Contains("Classroom 12 must hold 13 hour(s) on Monday but the day has only 12 periods"));
    }

    [Fact]
    public void APoolOfAlternativeRoomsIsCountedAgainstTheWholePool()
    {
        // Informatics for every class, offered a choice of two labs. No single room is over its
        // week — each lesson could go to either — but the two together must hold every hour, and
        // that is the count no per-room check can see. 13 classes x 10 h = 130 of the 120 two labs
        // hold.
        var classes = new List<Class>();
        for (int index = 1; index <= 13; index++)
        {
            var classEntity = Domain.Class(index, $"C{index}");
            Domain.Assignment(
                index, classEntity, Domain.Subject(1, "INF"), Domain.Teacher(index, $"T{index}"),
                hoursPerWeek: 10, preferredClassroom: "labI1, labI2");

            classes.Add(classEntity);
        }

        string problem = Assert.Single(FindProblems(classes.ToArray()));
        Assert.Contains(
            "Classrooms labI1, labI2 are needed for 130 hour(s) a week between them, but 2 rooms only hold 120",
            problem);
    }

    [Fact]
    public void APoolBigEnoughForItsHoursIsNotReported()
    {
        // The same hours over two labs that can hold them: 11 x 10 = 110 of 120.
        var classes = new List<Class>();
        for (int index = 1; index <= 11; index++)
        {
            var classEntity = Domain.Class(index, $"C{index}");
            Domain.Assignment(
                index, classEntity, Domain.Subject(1, "INF"), Domain.Teacher(index, $"T{index}"),
                hoursPerWeek: 10, preferredClassroom: "labI1, labI2");

            classes.Add(classEntity);
        }

        Assert.Empty(FindProblems(classes.ToArray()));
    }

    [Fact]
    public void EveryHourOfEveryLessonIsAnHourOfItsRoom()
    {
        var classes = new List<Class>();
        int assignmentId = 1;

        // Five classes, each based in its own room, each sending two language lessons of twelve
        // hours to room 41. With the split-group exemption retired those are 120 hours of one room's
        // 60-hour week — a proof, not a squeeze.
        for (int index = 1; index <= 5; index++)
        {
            var classEntity = Domain.Class(index, $"9{(char)('A' + index - 1)}");

            Domain.Assignment(
                assignmentId++, classEntity, Domain.Subject(1, "MAT"), Domain.Teacher(assignmentId, $"T{index}M"),
                hoursPerWeek: 20, preferredClassroom: $"R{index}");

            Domain.Assignment(
                assignmentId++, classEntity, Domain.Subject(2, "FRA"), Domain.Teacher(assignmentId, $"T{index}F"),
                hoursPerWeek: 12, parallelGroupId: $"LANG_{index}", preferredClassroom: "41");

            Domain.Assignment(
                assignmentId++, classEntity, Domain.Subject(3, "GER"), Domain.Teacher(assignmentId, $"T{index}G"),
                hoursPerWeek: 12, parallelGroupId: $"LANG_{index}", preferredClassroom: "41");

            classes.Add(classEntity);
        }

        Assert.Contains(
            FindProblems(classes.ToArray()),
            problem => problem.Contains("Classroom 41 is needed for 120 hour(s) a week"));
    }

    [Fact]
    public void ALessonTheCatalogGivesNoRoomClaimsNothing()
    {
        // Ten classes with a full week of hours and no room named: nothing is over-subscribed,
        // because a lesson with no room in the catalog occupies no room at all.
        var classes = new List<Class>();
        for (int index = 1; index <= 10; index++)
        {
            var classEntity = Domain.Class(index, $"9{(char)('A' + index - 1)}");
            Domain.Assignment(
                index, classEntity, Domain.Subject(index, "MAT"), Domain.Teacher(index, $"T{index}"),
                hoursPerWeek: 12);

            classes.Add(classEntity);
        }

        Assert.Empty(FindProblems(classes.ToArray()));
    }

    // --- Day windows: the shift, and the pin that outranks it ---------------------------------

    [Fact]
    public void AnAfternoonClassWindowStartsAtItsShiftsHour()
    {
        var morning = Domain.Class(1, "11A");
        var afternoon = Domain.Class(2, "9A", morningShift: false);

        var windows = ClassDayWindows.Build(
            new[] { morning, afternoon }, Settings, Array.Empty<FixedAssignment>());

        Assert.Equal(new ClassDayWindow(0, 12), windows.For(morning));
        Assert.Equal(new ClassDayWindow(4, 12), windows.For(afternoon));
    }

    [Fact]
    public void APinBeforeTheShiftLetsThatClassStartThere()
    {
        // "Afternoon classes start at 11:30 unless something is already there earlier for that
        // class" — a pin is that something, and it is read before anything is solved.
        var afternoon = Domain.Class(1, "9A", morningShift: false);
        var untouched = Domain.Class(2, "10A", morningShift: false);
        var assignment = Domain.Assignment(
            1, afternoon, Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"));

        var pin = new FixedAssignment(assignment, DayOfWeek.Monday, 1, Settings.StartingHour + 1);
        var windows = ClassDayWindows.Build(new[] { afternoon, untouched }, Settings, new[] { pin });

        Assert.Equal(new ClassDayWindow(1, 12), windows.For(afternoon));
        Assert.Equal(new ClassDayWindow(4, 12), windows.For(untouched));
    }

    // --- The grader's "hard subject" test, which the solver's objective shares -----------------

    [Fact]
    public void HardSubjectsAreMatchedByNameSoImportedCodesDoNotCount()
    {
        Assert.True(ScheduleGradingSettings.IsHardSubject("Matematica"));
        Assert.True(ScheduleGradingSettings.IsHardSubject("LIMBA ROMANA"));

        // The workbook names subjects by code, which is why the penalty is dead for imported data.
        Assert.False(ScheduleGradingSettings.IsHardSubject("MAT"));
        Assert.False(ScheduleGradingSettings.IsHardSubject(null));
    }

    private static List<string> FindProblems(params Class[] classes)
    {
        return ScheduleFeasibilityChecker.FindBlockingProblems(
            classes,
            classes.SelectMany(classEntity => classEntity.ClassSubjects),
            Settings);
    }

    // --- Pins ---------------------------------------------------------------------------------
    // The web editor keeps a whole timetable by pinning it, so the pins can outnumber what the
    // catalog still asks for the moment anything is edited under them. A pin cannot be dropped to
    // make room, so that is a proof of impossibility like any other here — and much more useful
    // said in words than left to come back as INFEASIBLE.

    private static List<string> FindProblems(IEnumerable<FixedAssignment> pins, params Class[] classes)
    {
        return ScheduleFeasibilityChecker.FindBlockingProblems(
            classes,
            classes.SelectMany(classEntity => classEntity.ClassSubjects),
            Settings,
            windows: null,
            pins: pins);
    }

    private static FixedAssignment Pin(ClassSubject assignment, DayOfWeek day, int period) =>
        new(assignment, day, period, Settings.GetClockHour(assignment.Class, period));

    [Fact]
    public void PinsThatFitTheDayAreNotReported()
    {
        var classEntity = Domain.Class(1, "9A");
        var mathematics = Domain.Assignment(
            1, classEntity, Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"), hoursPerWeek: 5);

        // 5 hours a week => one an day: Monday plans one, and one is pinned.
        Assert.Empty(FindProblems(new[] { Pin(mathematics, DayOfWeek.Monday, 0) }, classEntity));
    }

    [Fact]
    public void MorePinnedHoursThanAClassesDayHoldsIsReported()
    {
        var classEntity = Domain.Class(1, "9A");
        var mathematics = Domain.Assignment(
            1, classEntity, Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"), hoursPerWeek: 5);

        // The board still has three of Monday's hours, but the catalog has since been cut to one a
        // day. Nothing can give: the pins are HARD and the day's load is exact.
        var problems = FindProblems(
            new[]
            {
                Pin(mathematics, DayOfWeek.Monday, 0),
                Pin(mathematics, DayOfWeek.Monday, 1),
                Pin(mathematics, DayOfWeek.Monday, 2),
            },
            classEntity);

        string problem = Assert.Single(problems);
        Assert.Contains("Class 9A has 3 hour(s) pinned on Monday but its day holds 1", problem);
        Assert.Contains("without keeping the current timetable", problem);
    }

    [Fact]
    public void MorePinnedHoursThanAnAssignmentHasIsReported()
    {
        var classEntity = Domain.Class(1, "9A");
        var mathematics = Domain.Assignment(
            1, classEntity, Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"), hoursPerWeek: 5);
        var romanian = Domain.Assignment(
            2, classEntity, Domain.Subject(2, "ROM"), Domain.Teacher(2, "ION DAN"), hoursPerWeek: 1);

        // Romanian was cut to one hour a week after the timetable that pinned two was made. The day
        // counts are fine — one hour on each of two days — so only the weekly total gives it away.
        var problems = FindProblems(
            new[] { Pin(romanian, DayOfWeek.Monday, 0), Pin(romanian, DayOfWeek.Tuesday, 0) },
            classEntity);

        string problem = Assert.Single(problems);
        Assert.Contains("9A/ROM (ION DAN) has 2 hour(s) pinned but the catalog gives it 1 a week", problem);
        Assert.NotNull(mathematics);
    }
}
