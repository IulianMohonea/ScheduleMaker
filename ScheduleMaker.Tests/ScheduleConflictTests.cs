using ProiectOrarV2.Algorithm.Classrooms;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// <see cref="Schedule.GetConflicts()"/> — the single validation authority every engine, exporter
/// and editor defers to. These tests build timetables by hand and check what it does and does not
/// call a conflict; no engine produces them.
/// </summary>
public class ScheduleConflictTests : IDisposable
{
    private readonly SchoolSettings _previousSettings = RuntimeSchoolSettings.Current;

    public ScheduleConflictTests()
    {
        // GetConflicts reads the process-wide statics, so each test states the day it assumes.
        RuntimeSchoolSettings.Current = new SchoolSettings
        {
            StartingHour = 7,
            LastStartingHour = 18,
        };
    }

    public void Dispose() => RuntimeSchoolSettings.Current = _previousSettings;

    private static Schedule ScheduleOf(IEnumerable<ClassSubject> required, params TimeSlot[] slots) =>
        new() { TimeSlots = slots.ToList(), RequiredClassSubjects = required.ToList() };

    // --- Teacher conflicts are decided on the CLOCK timeline ---------------------------------
    // Which is now the same axis as the period index, offset by the day's first hour. The shift flag
    // buys a class nothing here: two classes at the same period are at the same time, whatever they
    // are flagged as, so a teacher owed to both is double-booked.

    [Fact]
    public void ATeacherBookedInTwoClassesAtTheSameHourIsAConflict()
    {
        var teacher = Domain.Teacher(1, "POP ANA");
        var subject = Domain.Subject(1, "MAT");
        var morning = Domain.Class(1, "5A");
        var afternoon = Domain.Class(2, "9A", morningShift: false);
        var morningAssignment = Domain.Assignment(1, morning, subject, teacher);
        var afternoonAssignment = Domain.Assignment(2, afternoon, subject, teacher);

        // Period 6 is 13:00 for both classes: the shift flag no longer offsets the afternoon one.
        var schedule = ScheduleOf(
            new[] { morningAssignment, afternoonAssignment },
            Domain.Slot(1, morningAssignment, DayOfWeek.Monday, 6),
            Domain.Slot(2, afternoonAssignment, DayOfWeek.Monday, 6));

        var conflict = Assert.Single(schedule.GetConflicts());
        Assert.Equal("Teacher POP ANA has multiple classes at Monday 13:00", conflict);
    }

    [Fact]
    public void ATeacherInTwoClassesAtDifferentPeriodsIsFine()
    {
        var teacher = Domain.Teacher(1, "POP ANA");
        var subject = Domain.Subject(1, "MAT");
        var morningAssignment = Domain.Assignment(1, Domain.Class(1, "5A"), subject, teacher);
        var afternoonAssignment = Domain.Assignment(2, Domain.Class(2, "9A", morningShift: false), subject, teacher);

        // 07:00 and 13:00 — and an "afternoon" class taught at 07:00 would be equally legal, which
        // is the whole point of dropping the fixed shift start.
        var schedule = ScheduleOf(
            new[] { morningAssignment, afternoonAssignment },
            Domain.Slot(1, morningAssignment, DayOfWeek.Monday, 0),
            Domain.Slot(2, afternoonAssignment, DayOfWeek.Monday, 6));

        Assert.Empty(schedule.GetConflicts());
    }

    [Fact]
    public void ASharedLessonGroupExemptsTheTeacherDoubleBooking()
    {
        var teacher = Domain.Teacher(1, "POP ANA");
        var subject = Domain.Subject(1, "FR");
        var first = Domain.Assignment(1, Domain.Class(1, "9A"), subject, teacher, sharedLessonGroupId: "LANG_SHARED_T1");
        var second = Domain.Assignment(2, Domain.Class(2, "9B"), subject, teacher, sharedLessonGroupId: "LANG_SHARED_T1");

        var schedule = ScheduleOf(
            new[] { first, second },
            Domain.Slot(1, first, DayOfWeek.Monday, 2),
            Domain.Slot(2, second, DayOfWeek.Monday, 2));

        Assert.Empty(schedule.GetConflicts());
    }

    [Fact]
    public void OnlyAMatchingSharedLessonGroupExemptsIt()
    {
        var teacher = Domain.Teacher(1, "POP ANA");
        var subject = Domain.Subject(1, "FR");
        var first = Domain.Assignment(1, Domain.Class(1, "9A"), subject, teacher, sharedLessonGroupId: "GROUP_A");
        var second = Domain.Assignment(2, Domain.Class(2, "9B"), subject, teacher, sharedLessonGroupId: "GROUP_B");

        var schedule = ScheduleOf(
            new[] { first, second },
            Domain.Slot(1, first, DayOfWeek.Monday, 2),
            Domain.Slot(2, second, DayOfWeek.Monday, 2));

        Assert.Contains(schedule.GetConflicts(), text => text.StartsWith("Teacher POP ANA has multiple classes"));
    }

    // --- Class conflicts are decided on the PERIOD timeline ------------------------------------

    [Fact]
    public void AClassBookedTwiceInOnePeriodIsAConflict()
    {
        var classEntity = Domain.Class(1, "5A");
        var mathematics = Domain.Assignment(1, classEntity, Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"));
        var romanian = Domain.Assignment(2, classEntity, Domain.Subject(2, "ROM"), Domain.Teacher(2, "ION DAN"));

        var schedule = ScheduleOf(
            new[] { mathematics, romanian },
            Domain.Slot(1, mathematics, DayOfWeek.Tuesday, 3),
            Domain.Slot(2, romanian, DayOfWeek.Tuesday, 3));

        var conflict = Assert.Single(schedule.GetConflicts());
        Assert.Equal("Class 5A has multiple subjects at Tuesday Hour 3", conflict);
    }

    [Fact]
    public void AParallelGroupLetsTwoLessonsShareOneClassCell()
    {
        var classEntity = Domain.Class(1, "9A");
        var french = Domain.Assignment(1, classEntity, Domain.Subject(1, "FR"), Domain.Teacher(1, "POP ANA"),
            parallelGroupId: "LANG_CLASS_9A");
        var german = Domain.Assignment(2, classEntity, Domain.Subject(2, "GER"), Domain.Teacher(2, "ION DAN"),
            parallelGroupId: "LANG_CLASS_9A");

        var schedule = ScheduleOf(
            new[] { french, german },
            Domain.Slot(1, french, DayOfWeek.Tuesday, 3),
            Domain.Slot(2, german, DayOfWeek.Tuesday, 3));

        Assert.Empty(schedule.GetConflicts());
    }

    [Fact]
    public void ParallelLessonsCountOnceTowardsTheClassDailyLimit()
    {
        var classEntity = Domain.Class(1, "9A", maxHoursPerDay: 1);
        var french = Domain.Assignment(1, classEntity, Domain.Subject(1, "FR"), Domain.Teacher(1, "POP ANA"),
            parallelGroupId: "LANG_CLASS_9A");
        var german = Domain.Assignment(2, classEntity, Domain.Subject(2, "GER"), Domain.Teacher(2, "ION DAN"),
            parallelGroupId: "LANG_CLASS_9A");

        var schedule = ScheduleOf(
            new[] { french, german },
            Domain.Slot(1, french, DayOfWeek.Tuesday, 0),
            Domain.Slot(2, german, DayOfWeek.Tuesday, 0));

        Assert.Empty(schedule.GetConflicts());
    }

    [Fact]
    public void AClassOverItsDailyLimitIsAConflict()
    {
        var classEntity = Domain.Class(1, "5A", maxHoursPerDay: 1);
        var mathematics = Domain.Assignment(1, classEntity, Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"));
        var romanian = Domain.Assignment(2, classEntity, Domain.Subject(2, "ROM"), Domain.Teacher(2, "ION DAN"));

        var schedule = ScheduleOf(
            new[] { mathematics, romanian },
            Domain.Slot(1, mathematics, DayOfWeek.Monday, 0),
            Domain.Slot(2, romanian, DayOfWeek.Monday, 1));

        var conflict = Assert.Single(schedule.GetConflicts());
        Assert.Equal("Class 5A has 2 hours on Monday but allows 1", conflict);
    }

    // --- Required hours and daily subject limits ------------------------------------------------

    [Fact]
    public void AnAssignmentShortOfItsWeeklyHoursIsAConflict()
    {
        var assignment = Domain.Assignment(
            1, Domain.Class(1, "5A"), Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"), hoursPerWeek: 2);

        var schedule = ScheduleOf(new[] { assignment }, Domain.Slot(1, assignment, DayOfWeek.Monday, 0));

        var conflict = Assert.Single(schedule.GetConflicts());
        Assert.Equal("5A - MAT has 1 hours scheduled but requires 2", conflict);
    }

    [Fact]
    public void AnAssignmentThatIsNeverScheduledIsStillReported()
    {
        // The point of RequiredClassSubjects: a subject with no slots at all cannot be found by
        // looking at the slots.
        var scheduled = Domain.Assignment(1, Domain.Class(1, "5A"), Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"));
        var forgotten = Domain.Assignment(2, Domain.Class(1, "5A"), Domain.Subject(2, "BIO"), Domain.Teacher(2, "ION DAN"), hoursPerWeek: 2);

        var schedule = ScheduleOf(new[] { scheduled, forgotten }, Domain.Slot(1, scheduled, DayOfWeek.Monday, 0));

        var conflict = Assert.Single(schedule.GetConflicts());
        Assert.Equal("5A - BIO has 0 hours scheduled but requires 2", conflict);
    }

    [Fact]
    public void ASubjectOverItsDailyLimitIsAConflict()
    {
        var assignment = Domain.Assignment(
            1, Domain.Class(1, "5A"), Domain.Subject(1, "MAT", maxHoursPerDay: 1), Domain.Teacher(1, "POP ANA"),
            hoursPerWeek: 2);

        var schedule = ScheduleOf(
            new[] { assignment },
            Domain.Slot(1, assignment, DayOfWeek.Monday, 0),
            Domain.Slot(2, assignment, DayOfWeek.Monday, 1));

        var conflict = Assert.Single(schedule.GetConflicts());
        Assert.Equal("5A - MAT has 2 hours on Monday but allows 1", conflict);
    }

    // --- Teacher availability ---------------------------------------------------------------------

    [Fact]
    public void ARestrictionIsAppliedOnClockHours()
    {
        var teacher = Domain.Teacher(1, "POP ANA");
        // Blocked 13:00-15:00 on the clock, which on a 07:00 day is periods 6 and 7. A restriction
        // is still stated in clock hours — that is what makes it a fact about the teacher rather
        // than about one class's timetable.
        teacher.Restrictions.Add(TeacherRestrictionHelper.NoTeachingIn(DayOfWeek.Monday, 13, 15));
        var afternoon = Domain.Class(1, "9A", morningShift: false);
        var assignment = Domain.Assignment(1, afternoon, Domain.Subject(1, "MAT"), teacher);

        var blocked = ScheduleOf(new[] { assignment }, Domain.Slot(1, assignment, DayOfWeek.Monday, 7));
        Assert.Contains(blocked.GetConflicts(), text => text.StartsWith("Teacher POP ANA is unavailable"));

        // Period 8 is 15:00, past the end of the blocked window.
        var allowed = ScheduleOf(new[] { assignment }, Domain.Slot(1, assignment, DayOfWeek.Monday, 8));
        Assert.Empty(allowed.GetConflicts());
    }

    [Fact]
    public void UnavailableHoursArePeriodsNotClockHours()
    {
        var teacher = Domain.Teacher(1, "POP ANA");
        teacher.UnavailableHours.Add(0);
        var afternoon = Domain.Class(1, "9A", morningShift: false);
        var assignment = Domain.Assignment(1, afternoon, Domain.Subject(1, "MAT"), teacher);

        // Period 0 of the afternoon shift is 13:00 on the clock, and it is period 0 that is blocked.
        var schedule = ScheduleOf(new[] { assignment }, Domain.Slot(1, assignment, DayOfWeek.Monday, 0));

        Assert.Contains(schedule.GetConflicts(), text => text.Contains("unavailable during period 0"));
    }

    [Fact]
    public void AnUnavailableDayBlocksTheWholeDay()
    {
        var teacher = Domain.Teacher(1, "POP ANA");
        teacher.UnavailableDays.Add(DayOfWeek.Friday);
        var assignment = Domain.Assignment(1, Domain.Class(1, "5A"), Domain.Subject(1, "MAT"), teacher);

        var schedule = ScheduleOf(new[] { assignment }, Domain.Slot(1, assignment, DayOfWeek.Friday, 3));

        Assert.Contains(schedule.GetConflicts(), text => text.Contains("unavailable on Friday"));
    }

    // --- Classroom conflicts are decided on the CLOCK timeline ---------------------------------
    // A room belongs to no class, so — exactly like a teacher — two classes in it at the same time
    // collide. Which rooms a lesson takes up is a catalog fact (the workbook's `Sali` column lands
    // on the assignment as PreferredClassroom), never the display stamp on the TimeSlot.
    //
    // One room, one class — whether it is either class's usual room or one they have both come to.
    // The only exceptions are the two MayShareRoom states: lessons of the same class, and the classes
    // of one combined lesson. The way out of a collision is a different room: an assignment naming
    // several rooms is taught in one of them, and the room it was placed in is what it occupies.
    // See ClassroomHelper.

    [Fact]
    public void TwoClassesVisitingOneRoomAtTheSameHourIsAConflict()
    {
        // Each class has a room of its own (12 and 13, two hours each) and comes to 41 for German.
        var mathematics = Domain.Subject(1, "MAT");
        var german = Domain.Subject(2, "GER");
        var fifthA = Domain.Class(1, "5A");
        var sixthA = Domain.Class(2, "6A");

        var fifthOwn = Domain.Assignment(
            1, fifthA, mathematics, Domain.Teacher(1, "POP ANA"), hoursPerWeek: 2, preferredClassroom: "12");
        var sixthOwn = Domain.Assignment(
            2, sixthA, mathematics, Domain.Teacher(2, "ION DAN"), hoursPerWeek: 2, preferredClassroom: "13");
        var fifthGerman = Domain.Assignment(
            3, fifthA, german, Domain.Teacher(3, "MARIN EVA"), preferredClassroom: "41");
        var sixthGerman = Domain.Assignment(
            4, sixthA, german, Domain.Teacher(4, "TOMA ILIE"), preferredClassroom: "41");

        var schedule = ScheduleOf(
            new[] { fifthOwn, sixthOwn, fifthGerman, sixthGerman },
            Domain.Slot(1, fifthOwn, DayOfWeek.Monday, 0),
            Domain.Slot(2, fifthOwn, DayOfWeek.Monday, 1),
            Domain.Slot(3, sixthOwn, DayOfWeek.Monday, 0),
            Domain.Slot(4, sixthOwn, DayOfWeek.Monday, 1),
            Domain.Slot(5, fifthGerman, DayOfWeek.Monday, 3),
            Domain.Slot(6, sixthGerman, DayOfWeek.Monday, 3));

        var conflict = Assert.Single(schedule.GetConflicts());
        Assert.Equal("Classroom 41 has multiple classes at Monday 10:00: 5A, 6A", conflict);
    }

    [Fact]
    public void TwoClassesWhoseOwnRoomIsTheSameOneStillCollide()
    {
        // Room 12 is where both are usually taught. Two classes cannot be in it at once, so this is
        // a conflict — and the reason a workbook that records every hour of both classes in room 12
        // has no timetable at all until some of those hours name where they are really held.
        var mathematics = Domain.Subject(1, "MAT");
        var first = Domain.Assignment(
            1, Domain.Class(1, "5A"), mathematics, Domain.Teacher(1, "POP ANA"), preferredClassroom: "12");
        var second = Domain.Assignment(
            2, Domain.Class(2, "6A"), mathematics, Domain.Teacher(2, "ION DAN"), preferredClassroom: "12");

        var schedule = ScheduleOf(
            new[] { first, second },
            Domain.Slot(1, first, DayOfWeek.Monday, 3, classroom: "12"),
            Domain.Slot(2, second, DayOfWeek.Monday, 3, classroom: "12"));

        var conflict = Assert.Single(schedule.GetConflicts());
        Assert.Equal("Classroom 12 has multiple classes at Monday 10:00: 5A, 6A", conflict);
    }

    [Fact]
    public void AClassComingIntoTheRoomAnotherClassIsInIsAConflict()
    {
        // 6A's own room is 13; it comes to 12 for German while 5A, whose room that is, is in it.
        var mathematics = Domain.Subject(1, "MAT");
        var german = Domain.Subject(2, "GER");
        var sixthA = Domain.Class(2, "6A");

        var fifthOwn = Domain.Assignment(
            1, Domain.Class(1, "5A"), mathematics, Domain.Teacher(1, "POP ANA"), preferredClassroom: "12");
        var sixthOwn = Domain.Assignment(
            2, sixthA, mathematics, Domain.Teacher(2, "ION DAN"), hoursPerWeek: 2, preferredClassroom: "13");
        var sixthGerman = Domain.Assignment(
            3, sixthA, german, Domain.Teacher(3, "MARIN EVA"), preferredClassroom: "12");

        var schedule = ScheduleOf(
            new[] { fifthOwn, sixthOwn, sixthGerman },
            Domain.Slot(1, fifthOwn, DayOfWeek.Monday, 3, classroom: "12"),
            Domain.Slot(2, sixthOwn, DayOfWeek.Monday, 0, classroom: "13"),
            Domain.Slot(3, sixthOwn, DayOfWeek.Monday, 1, classroom: "13"),
            Domain.Slot(4, sixthGerman, DayOfWeek.Monday, 3, classroom: "12"));

        var conflict = Assert.Single(schedule.GetConflicts());
        Assert.Equal("Classroom 12 has multiple classes at Monday 10:00: 5A, 6A", conflict);
    }

    [Fact]
    public void TheSameRoomAtDifferentHoursIsFine()
    {
        var german = Domain.Subject(1, "GER");
        var first = Domain.Assignment(
            1, Domain.Class(1, "5A"), german, Domain.Teacher(1, "POP ANA"), preferredClassroom: "41");
        var second = Domain.Assignment(
            2, Domain.Class(2, "6A"), german, Domain.Teacher(2, "ION DAN"), preferredClassroom: "41");

        var schedule = ScheduleOf(
            new[] { first, second },
            Domain.Slot(1, first, DayOfWeek.Monday, 3),
            Domain.Slot(2, second, DayOfWeek.Monday, 4));

        Assert.Empty(schedule.GetConflicts());
    }

    [Fact]
    public void ACombinedLessonMayHoldOneRoomForSeveralClasses()
    {
        // The whole point of a shared lesson group: one teacher, one room, several classes at once.
        var teacher = Domain.Teacher(1, "POP ANA");
        var german = Domain.Subject(1, "GER");
        var first = Domain.Assignment(
            1, Domain.Class(1, "9A"), german, teacher,
            sharedLessonGroupId: "LANG_SHARED_T1", preferredClassroom: "41");
        var second = Domain.Assignment(
            2, Domain.Class(2, "9B"), german, teacher,
            sharedLessonGroupId: "LANG_SHARED_T1", preferredClassroom: "41");

        var schedule = ScheduleOf(
            new[] { first, second },
            Domain.Slot(1, first, DayOfWeek.Monday, 3),
            Domain.Slot(2, second, DayOfWeek.Monday, 3));

        Assert.Empty(schedule.GetConflicts());
    }

    [Fact]
    public void OneClassSplitGroupsMayHoldTheirOwnRooms()
    {
        // Two lessons of the same class in one cell are one timetable hour (ParallelGroupId), and
        // whatever rooms they name are that class's own — never a double booking.
        var classEntity = Domain.Class(1, "9A");
        var french = Domain.Assignment(
            1, classEntity, Domain.Subject(1, "FR"), Domain.Teacher(1, "POP ANA"),
            parallelGroupId: "LANG_CLASS_9A", preferredClassroom: "14, 16");
        var german = Domain.Assignment(
            2, classEntity, Domain.Subject(2, "GER"), Domain.Teacher(2, "ION DAN"),
            parallelGroupId: "LANG_CLASS_9A", preferredClassroom: "14, 16");

        var schedule = ScheduleOf(
            new[] { french, german },
            Domain.Slot(1, french, DayOfWeek.Monday, 3),
            Domain.Slot(2, german, DayOfWeek.Monday, 3));

        Assert.Empty(schedule.GetConflicts());
    }

    [Fact]
    public void ALessonWithAChoiceOfRoomsOccupiesTheOneItWasPlacedIn()
    {
        // "14, 16" is a choice, not a conjunction: the lesson is taught in one of them, and the room
        // it was placed in is stamped on the slot. Placed in 16 it collides with 9B, which is in 16;
        // placed in 14 it does not — that choice is how a class whose usual room is taken still gets
        // its hour, and the only give in the one-room-one-class rule.
        var french = Domain.Assignment(
            1, Domain.Class(1, "9A"), Domain.Subject(1, "FR"), Domain.Teacher(1, "MARIN EVA"),
            preferredClassroom: "14, 16");
        var latin = Domain.Assignment(
            2, Domain.Class(2, "9B"), Domain.Subject(2, "LAT"), Domain.Teacher(2, "ION DAN"),
            preferredClassroom: "16");

        var collides = ScheduleOf(
            new[] { french, latin },
            Domain.Slot(1, french, DayOfWeek.Monday, 3, classroom: "16"),
            Domain.Slot(2, latin, DayOfWeek.Monday, 3, classroom: "16"));

        Assert.Equal(
            "Classroom 16 has multiple classes at Monday 10:00: 9A, 9B",
            Assert.Single(collides.GetConflicts()));

        var dodges = ScheduleOf(
            new[] { french, latin },
            Domain.Slot(1, french, DayOfWeek.Monday, 3, classroom: "14"),
            Domain.Slot(2, latin, DayOfWeek.Monday, 3, classroom: "16"));

        Assert.Empty(dodges.GetConflicts());
    }

    [Fact]
    public void ALessonTheCatalogGivesNoRoomOccupiesNothing()
    {
        // The synthetic "Room …" label an export prints for it is a display fallback, not a claim on
        // a room — inventing one would refuse placements over a room nobody said anything about.
        var mathematics = Domain.Subject(1, "MAT");
        var first = Domain.Assignment(1, Domain.Class(1, "9A"), mathematics, Domain.Teacher(1, "POP ANA"));
        var second = Domain.Assignment(2, Domain.Class(2, "9B"), mathematics, Domain.Teacher(2, "ION DAN"));

        var schedule = ScheduleOf(
            new[] { first, second },
            Domain.Slot(1, first, DayOfWeek.Monday, 3),
            Domain.Slot(2, second, DayOfWeek.Monday, 3));

        Assert.Empty(schedule.GetConflicts());
    }

    // --- Bookkeeping --------------------------------------------------------------------------------

    [Fact]
    public void GetConflictsSetsIsValid()
    {
        var assignment = Domain.Assignment(1, Domain.Class(1, "5A"), Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"));
        var valid = ScheduleOf(new[] { assignment }, Domain.Slot(1, assignment, DayOfWeek.Monday, 0));

        Assert.False(valid.IsValid);
        valid.GetConflicts();
        Assert.True(valid.IsValid);

        var invalid = ScheduleOf(new[] { assignment });
        invalid.GetConflicts();
        Assert.False(invalid.IsValid);
    }

    [Fact]
    public void GenerationErrorsAreReportedAlongsideConflicts()
    {
        var assignment = Domain.Assignment(1, Domain.Class(1, "5A"), Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"));
        var schedule = ScheduleOf(new[] { assignment }, Domain.Slot(1, assignment, DayOfWeek.Monday, 0));
        schedule.GenerationErrors.Add("search gave up");

        Assert.Equal(new[] { "search gave up" }, schedule.GetConflicts());
        Assert.False(schedule.IsValid);
    }

    [Fact]
    public void WithNoRequiredListTheScheduledAssignmentsAreCheckedInstead()
    {
        var assignment = Domain.Assignment(
            1, Domain.Class(1, "5A"), Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"), hoursPerWeek: 3);
        var schedule = new Schedule { TimeSlots = { Domain.Slot(1, assignment, DayOfWeek.Monday, 0) } };

        var conflict = Assert.Single(schedule.GetConflicts());
        Assert.Equal("5A - MAT has 1 hours scheduled but requires 3", conflict);
    }
}
