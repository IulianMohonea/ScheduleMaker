using ProiectOrarV2.Algorithm.Models;
using ScheduleMaker.Web.Data;
using ScheduleMaker.Web.Services;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// The Teachers page's Edit action on <see cref="SchoolDataService"/>: renaming a teacher and
/// changing an assignment's weekly hours and room in place — above all what a cut in hours does to
/// the hours already on the timetable. The board is seeded by hand; nothing here solves anything.
/// </summary>
public class TeacherEditTests : IDisposable
{
    private readonly SqliteTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private ClassSubject AddAssignment(
        string teacherName, string className, string subjectName, int hoursPerWeek, string? room = "12")
    {
        var teacher = _host.Data.Data.Teachers.FirstOrDefault(item => item.Name == teacherName)
            ?? _host.Data.AddTeacher(teacherName);
        var subject = _host.Data.Data.Subjects.FirstOrDefault(item => item.Name == subjectName)
            ?? _host.Data.AddSubject(subjectName, null, 1, false);
        var classEntity = _host.Data.Data.Classes.FirstOrDefault(item => item.Name == className)
            ?? _host.Data.AddClass(className, "Test", true, null);

        return _host.Data.AddAssignment(teacher.Id, classEntity.Id, subject.Id, hoursPerWeek, room)!;
    }

    /// <summary>A lesson the way the solution reader makes one (Id 0), pinned or not.</summary>
    private static TimeSlot Lesson(ClassSubject assignment, DayOfWeek day, int period, bool hardPinned = false) =>
        new()
        {
            ClassId = assignment.ClassId,
            Class = assignment.Class,
            ClassSubjectId = assignment.Id,
            ClassSubject = assignment,
            Day = day,
            Hour = period,
            Classroom = assignment.PreferredClassroom ?? string.Empty,
            HardPinned = hardPinned,
        };

    /// <summary>Put these lessons on the board and persist them as the profile's schedule.</summary>
    private void Board(params TimeSlot[] lessons) =>
        _host.State.Set(
            new Schedule
            {
                TimeSlots = lessons.ToList(),
                RequiredClassSubjects = _host.Data.Data.ClassSubjects.ToList(),
            },
            _host.Data.Settings,
            "generated");

    /// <summary>What the database holds for this assignment, in board order.</summary>
    private List<SlotState> StoredSlots(int assignmentId) =>
        _host.Repository.LoadRunState(_host.Data.ActiveProfileId).Slots
            .Where(slot => slot.ClassSubjectId == assignmentId)
            .ToList();

    private static (DayOfWeek Day, int Hour, bool Pinned) Cell(SlotState slot) =>
        ((DayOfWeek)slot.Day, slot.Hour, slot.HardPinned);

    // --- Renaming -------------------------------------------------------------------------------

    [Fact]
    public void RenameTeacher_PersistsAndSurvivesAReload()
    {
        var teacher = _host.Data.AddTeacher("POP ANA");

        Assert.True(_host.Data.RenameTeacher(teacher.Id, "  POPESCU ANA "));

        Assert.Equal("POPESCU ANA", Assert.Single(_host.Data.Data.Teachers).Name);
        Assert.Equal(
            "POPESCU ANA",
            Assert.Single(_host.Repository.LoadProfile(_host.Data.ActiveProfileId).Teachers).Name);

        _host.Data.SwitchProfile(_host.Data.ActiveProfileId);
        Assert.Equal("POPESCU ANA", Assert.Single(_host.Data.Data.Teachers).Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void RenameTeacher_RefusesABlankName(string blank)
    {
        var teacher = _host.Data.AddTeacher("POP ANA");

        Assert.False(_host.Data.RenameTeacher(teacher.Id, blank));

        Assert.Equal("POP ANA", Assert.Single(_host.Data.Data.Teachers).Name);
    }

    [Fact]
    public void RenameTeacher_KeepsTheAssignmentsAndTheBoard()
    {
        var mathematics = AddAssignment("POP ANA", "9A", "MAT", 3);
        Board(Lesson(mathematics, DayOfWeek.Monday, 0), Lesson(mathematics, DayOfWeek.Tuesday, 0));

        _host.Data.RenameTeacher(mathematics.TeacherId, "POPESCU ANA");

        // SaveProfileData reinserts the rows with their domain ids, so the slots still resolve.
        Assert.Equal(2, StoredSlots(mathematics.Id).Count);
        Assert.Equal(2, _host.Data.ActiveSchedule!.TimeSlots.Count);
        Assert.Equal("POPESCU ANA", Assert.Single(_host.Data.Data.ClassSubjects).Teacher.Name);
    }

    // --- The external id ------------------------------------------------------------------------

    [Fact]
    public void UpdateTeacher_SetsTheExternalIdAndPersistsIt()
    {
        var teacher = _host.Data.AddTeacher("POP ANA");

        // Free text, kept verbatim: a leading zero and a letter both survive, which is the whole
        // reason this is not an int.
        Assert.True(_host.Data.UpdateTeacher(teacher.Id, "POP ANA", " 0A12 "));

        Assert.Equal("0A12", Assert.Single(_host.Data.Data.Teachers).ExternalId);
        Assert.Equal(
            "0A12",
            Assert.Single(_host.Repository.LoadProfile(_host.Data.ActiveProfileId).Teachers).ExternalId);

        _host.Data.SwitchProfile(_host.Data.ActiveProfileId);
        Assert.Equal("0A12", Assert.Single(_host.Data.Data.Teachers).ExternalId);
    }

    [Fact]
    public void UpdateTeacher_ClearsTheExternalIdWithBlankButLeavesItAloneWithNull()
    {
        var teacher = _host.Data.AddTeacher("POP ANA", "12");

        // null means "not part of this edit" — which is all RenameTeacher ever asks for.
        Assert.True(_host.Data.UpdateTeacher(teacher.Id, "POP ANA", null));
        Assert.Equal("12", Assert.Single(_host.Data.Data.Teachers).ExternalId);

        // Blank is a value, not an omission: it is how an id is taken away again.
        Assert.True(_host.Data.UpdateTeacher(teacher.Id, "POP ANA", "   "));
        Assert.Equal(string.Empty, Assert.Single(_host.Data.Data.Teachers).ExternalId);
        Assert.Equal(
            string.Empty,
            Assert.Single(_host.Repository.LoadProfile(_host.Data.ActiveProfileId).Teachers).ExternalId);
    }

    [Fact]
    public void AddTeacher_TakesAnOptionalExternalIdAndDefaultsItToBlank()
    {
        var identified = _host.Data.AddTeacher("POP ANA", "12");
        var unidentified = _host.Data.AddTeacher("IONESCU DAN");

        Assert.Equal("12", identified.ExternalId);
        Assert.Equal(string.Empty, unidentified.ExternalId);

        // Persisted, not just set on the in-memory catalog.
        var stored = _host.Repository.LoadProfile(_host.Data.ActiveProfileId).Teachers;
        Assert.Equal("12", stored.Single(t => t.Name == "POP ANA").ExternalId);
        Assert.Equal(string.Empty, stored.Single(t => t.Name == "IONESCU DAN").ExternalId);

        // And the new teacher lands where the number puts them, not at the end of the list.
        Assert.Equal(new[] { "IONESCU DAN", "POP ANA" }, _host.Data.Data.Teachers.Select(t => t.Name));
    }

    [Fact]
    public void ANewTeacherHasNoExternalIdAndARenameLeavesItAlone()
    {
        var teacher = _host.Data.AddTeacher("POP ANA");
        Assert.Equal(string.Empty, teacher.ExternalId);

        _host.Data.UpdateTeacher(teacher.Id, "POP ANA", "12");
        Assert.True(_host.Data.RenameTeacher(teacher.Id, "POPESCU ANA"));

        var reloaded = Assert.Single(_host.Repository.LoadProfile(_host.Data.ActiveProfileId).Teachers);
        Assert.Equal("POPESCU ANA", reloaded.Name);
        Assert.Equal("12", reloaded.ExternalId);
    }

    [Fact]
    public void UpdateTeacher_RefusesABlankNameWithoutTouchingTheExternalId()
    {
        var teacher = _host.Data.AddTeacher("POP ANA");

        Assert.False(_host.Data.UpdateTeacher(teacher.Id, "  ", "12"));

        Assert.Equal("POP ANA", teacher.Name);
        Assert.Equal(string.Empty, teacher.ExternalId);
    }

    [Fact]
    public void TeachersAreOrderedByExternalIdThenByName()
    {
        var ionescu = _host.Data.AddTeacher("IONESCU DAN");
        var pop = _host.Data.AddTeacher("POP ANA");
        var avram = _host.Data.AddTeacher("AVRAM ION");
        var barbu = _host.Data.AddTeacher("BARBU ELENA");

        // Those with no id come first, then by id; a shared id falls back to the name. "10" after
        // "2" is the point: as plain text it would sort before it.
        _host.Data.UpdateTeacher(pop.Id, pop.Name, "2");
        _host.Data.UpdateTeacher(avram.Id, avram.Name, "10");
        _host.Data.UpdateTeacher(barbu.Id, barbu.Name, "02");

        var expected = new[] { "IONESCU DAN", "BARBU ELENA", "POP ANA", "AVRAM ION" };
        Assert.Equal(expected, _host.Data.Data.Teachers.Select(t => t.Name));

        // The same order after a reload, and from the comparer the pages sort their own lists with.
        _host.Data.SwitchProfile(_host.Data.ActiveProfileId);
        Assert.Equal(expected, _host.Data.Data.Teachers.Select(t => t.Name));
        Assert.Equal(
            expected,
            new[] { avram, pop, ionescu, barbu }.OrderBy(t => t, SchoolDataService.TeacherComparer).Select(t => t.Name));
    }

    [Fact]
    public void AnExternalIdWithLettersSortsAfterEveryPlainNumber()
    {
        var plain = _host.Data.AddTeacher("POP ANA", "100");
        var lettered = _host.Data.AddTeacher("IONESCU DAN", "A1");
        var none = _host.Data.AddTeacher("AVRAM ION");

        // No id, then the numbers by value, then codes that are not numbers — so a school that
        // mixes "12" with "A1" still gets a list it can read.
        Assert.Equal(
            new[] { "AVRAM ION", "POP ANA", "IONESCU DAN" },
            _host.Data.Data.Teachers.Select(t => t.Name));
        Assert.Equal(new[] { string.Empty, "100", "A1" }, _host.Data.Data.Teachers.Select(t => t.ExternalId));
        Assert.Equal(3, new[] { plain, lettered, none }.Length);
    }

    // --- Hours and room ---------------------------------------------------------------------------

    [Fact]
    public void RaisingTheHours_LeavesTheBoardAloneAndPreviewsNothing()
    {
        var mathematics = AddAssignment("POP ANA", "9A", "MAT", 3);
        Board(
            Lesson(mathematics, DayOfWeek.Monday, 0, hardPinned: true),
            Lesson(mathematics, DayOfWeek.Tuesday, 1),
            Lesson(mathematics, DayOfWeek.Friday, 2));

        var preview = _host.Data.DescribeAssignmentHourCut(mathematics.Id, 5);
        Assert.Equal(new SchoolDataService.AssignmentHourCut(3, 0, 0), preview);

        Assert.True(_host.Data.UpdateAssignment(mathematics.Id, 5, "12"));

        Assert.Equal(5, Assert.Single(_host.Data.Data.ClassSubjects).NumberOfHoursPerWeek);
        Assert.Equal(
            5,
            Assert.Single(_host.Repository.LoadProfile(_host.Data.ActiveProfileId).ClassSubjects).NumberOfHoursPerWeek);
        Assert.Equal(
            new[] { (DayOfWeek.Monday, 0, true), (DayOfWeek.Tuesday, 1, false), (DayOfWeek.Friday, 2, false) },
            StoredSlots(mathematics.Id).Select(Cell));
    }

    [Fact]
    public void ACutTheUnplacedHoursAbsorb_RemovesNothing()
    {
        // 5 hours a week, 3 of them on the board: the two unplaced hours cost nothing to give up.
        var mathematics = AddAssignment("POP ANA", "9A", "MAT", 5);
        Board(
            Lesson(mathematics, DayOfWeek.Monday, 0),
            Lesson(mathematics, DayOfWeek.Wednesday, 0),
            Lesson(mathematics, DayOfWeek.Friday, 0));

        Assert.Equal(new SchoolDataService.AssignmentHourCut(3, 0, 0), _host.Data.DescribeAssignmentHourCut(mathematics.Id, 3));

        _host.Data.UpdateAssignment(mathematics.Id, 3, "12");

        Assert.Equal(3, Assert.Single(_host.Data.Data.ClassSubjects).NumberOfHoursPerWeek);
        Assert.Equal(3, StoredSlots(mathematics.Id).Count);
    }

    [Fact]
    public void ThePreviewIsReadOnly()
    {
        var mathematics = AddAssignment("POP ANA", "9A", "MAT", 5);
        Board(
            Lesson(mathematics, DayOfWeek.Monday, 0),
            Lesson(mathematics, DayOfWeek.Wednesday, 0, hardPinned: true),
            Lesson(mathematics, DayOfWeek.Friday, 0));

        // 5 → 2 with 3 on the board: the two unplaced hours absorb two, one placed hour has to go —
        // the unpinned Friday one, so no pin is among the doomed.
        Assert.Equal(new SchoolDataService.AssignmentHourCut(3, 1, 0), _host.Data.DescribeAssignmentHourCut(mathematics.Id, 2));

        Assert.Equal(3, StoredSlots(mathematics.Id).Count);
        Assert.Equal(5, Assert.Single(_host.Data.Data.ClassSubjects).NumberOfHoursPerWeek);
    }

    [Fact]
    public void ACutBelowThePlacedHours_RemovesTheUnpinnedOnesFirst_LatestInTheWeekFirst()
    {
        var mathematics = AddAssignment("POP ANA", "9A", "MAT", 5);
        var romanian = AddAssignment("ION DAN", "9A", "ROM", 2);
        Board(
            Lesson(mathematics, DayOfWeek.Monday, 0, hardPinned: true),
            Lesson(mathematics, DayOfWeek.Tuesday, 2),
            Lesson(mathematics, DayOfWeek.Wednesday, 3, hardPinned: true),
            Lesson(mathematics, DayOfWeek.Thursday, 1),
            Lesson(mathematics, DayOfWeek.Friday, 0),
            Lesson(romanian, DayOfWeek.Friday, 4),
            Lesson(romanian, DayOfWeek.Thursday, 4, hardPinned: true));

        // 5 → 2 with all 5 on the board: three have to go, and three unpinned hours exist — so no
        // pin is touched, and the preview says so.
        Assert.Equal(new SchoolDataService.AssignmentHourCut(5, 3, 0), _host.Data.DescribeAssignmentHourCut(mathematics.Id, 2));

        Assert.True(_host.Data.UpdateAssignment(mathematics.Id, 2, "12"));

        // Friday, Thursday and Tuesday went, in that order of preference; both pins survive as pins.
        Assert.Equal(
            new[] { (DayOfWeek.Monday, 0, true), (DayOfWeek.Wednesday, 3, true) },
            StoredSlots(mathematics.Id).Select(Cell));

        // The other teacher's lessons are not the cut's business.
        Assert.Equal(
            new[] { (DayOfWeek.Friday, 4, false), (DayOfWeek.Thursday, 4, true) },
            StoredSlots(romanian.Id).Select(Cell));
        Assert.Equal(2, Assert.Single(_host.Data.Data.ClassSubjects, cs => cs.Id == romanian.Id).NumberOfHoursPerWeek);
    }

    [Fact]
    public void WhenTheUnpinnedHoursRunOut_PinnedHoursGoLast_LatestInTheWeekFirst()
    {
        var mathematics = AddAssignment("POP ANA", "9A", "MAT", 4);
        Board(
            Lesson(mathematics, DayOfWeek.Monday, 0, hardPinned: true),
            Lesson(mathematics, DayOfWeek.Tuesday, 0),
            Lesson(mathematics, DayOfWeek.Wednesday, 0, hardPinned: true),
            Lesson(mathematics, DayOfWeek.Friday, 0, hardPinned: true));

        // 4 → 1: three go. The one unpinned hour first, then the pins from the end of the week — so
        // the warning has two pins to count.
        Assert.Equal(new SchoolDataService.AssignmentHourCut(4, 3, 2), _host.Data.DescribeAssignmentHourCut(mathematics.Id, 1));

        _host.Data.UpdateAssignment(mathematics.Id, 1, "12");

        Assert.Equal(new[] { (DayOfWeek.Monday, 0, true) }, StoredSlots(mathematics.Id).Select(Cell));
    }

    [Fact]
    public void WithinADay_TheLastPeriodGoesFirst()
    {
        var mathematics = AddAssignment("POP ANA", "9A", "MAT", 3);
        Board(
            Lesson(mathematics, DayOfWeek.Monday, 5),
            Lesson(mathematics, DayOfWeek.Monday, 0),
            Lesson(mathematics, DayOfWeek.Monday, 3));

        _host.Data.UpdateAssignment(mathematics.Id, 1, "12");

        Assert.Equal(new[] { (DayOfWeek.Monday, 0, false) }, StoredSlots(mathematics.Id).Select(Cell));
    }

    [Fact]
    public void TheRebuiltScheduleAndTheEditorSeeTheCut()
    {
        var mathematics = AddAssignment("POP ANA", "9A", "MAT", 4);
        var romanian = AddAssignment("ION DAN", "9A", "ROM", 1);
        Board(
            Lesson(mathematics, DayOfWeek.Monday, 0),
            Lesson(mathematics, DayOfWeek.Tuesday, 0),
            Lesson(mathematics, DayOfWeek.Wednesday, 0),
            Lesson(mathematics, DayOfWeek.Thursday, 0),
            Lesson(romanian, DayOfWeek.Friday, 0));

        _host.Data.UpdateAssignment(mathematics.Id, 2, "12");

        // The live schedule holds no more of the assignment than the catalog now grants …
        var live = _host.Data.ActiveSchedule!;
        Assert.Equal(2, live.TimeSlots.Count(slot => slot.ClassSubjectId == mathematics.Id));
        Assert.Equal(1, live.TimeSlots.Count(slot => slot.ClassSubjectId == romanian.Id));
        Assert.All(
            live.TimeSlots.Where(slot => slot.ClassSubjectId == mathematics.Id),
            slot => Assert.Equal(2, slot.ClassSubject.NumberOfHoursPerWeek));

        // … and the editor, which mirrors it on ActiveProfileChanged, shows the same board.
        Assert.Same(live, _host.State.Current);
        Assert.Equal(
            new[] { DayOfWeek.Monday, DayOfWeek.Tuesday },
            _host.State.Current!.TimeSlots.Where(slot => slot.ClassSubjectId == mathematics.Id).Select(slot => slot.Day));
    }

    [Fact]
    public void ARoomChangePersists_AndBlankMeansNoRoom()
    {
        var mathematics = AddAssignment("POP ANA", "9A", "MAT", 3);
        Board(Lesson(mathematics, DayOfWeek.Monday, 0));

        Assert.True(_host.Data.UpdateAssignment(mathematics.Id, 3, "  14, 16 "));

        Assert.Equal("14, 16", Assert.Single(_host.Data.Data.ClassSubjects).PreferredClassroom);
        Assert.Equal(
            "14, 16",
            Assert.Single(_host.Repository.LoadProfile(_host.Data.ActiveProfileId).ClassSubjects).PreferredClassroom);
        Assert.Single(StoredSlots(mathematics.Id));

        Assert.True(_host.Data.UpdateAssignment(mathematics.Id, 3, "   "));

        Assert.Null(Assert.Single(_host.Data.Data.ClassSubjects).PreferredClassroom);
        Assert.Null(Assert.Single(_host.Repository.LoadProfile(_host.Data.ActiveProfileId).ClassSubjects).PreferredClassroom);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void HoursBelowOneAreRefused(int hours)
    {
        // Zero would mean "remove the assignment", and RemoveAssignment already is that.
        var mathematics = AddAssignment("POP ANA", "9A", "MAT", 3);
        Board(Lesson(mathematics, DayOfWeek.Monday, 0));

        Assert.False(_host.Data.UpdateAssignment(mathematics.Id, hours, "12"));
        Assert.Equal(new SchoolDataService.AssignmentHourCut(1, 0, 0), _host.Data.DescribeAssignmentHourCut(mathematics.Id, hours));

        Assert.Equal(3, Assert.Single(_host.Data.Data.ClassSubjects).NumberOfHoursPerWeek);
        Assert.Single(StoredSlots(mathematics.Id));
    }

    [Fact]
    public void AnUnknownAssignmentIsIgnored()
    {
        Assert.False(_host.Data.UpdateAssignment(42, 3, "12"));
        Assert.Equal(new SchoolDataService.AssignmentHourCut(0, 0, 0), _host.Data.DescribeAssignmentHourCut(42, 3));
    }

    [Theory]
    [InlineData("teachers.edit")]
    [InlineData("teachers.edit.err.name")]
    [InlineData("teachers.edit.err.hours")]
    [InlineData("teachers.edit.cutIntro")]
    [InlineData("teachers.edit.cutRow")]
    [InlineData("teachers.edit.cutPolicy")]
    [InlineData("teachers.edit.cutConfirm")]
    [InlineData("teachers.externalId")]
    [InlineData("teachers.externalId.label")]
    [InlineData("label.externalIdOptional")]
    public void TheEditStringsExistInBothLanguages(string key)
    {
        // The page renders these through Prefs.T; a missing key would surface as the raw key.
        Assert.True(UiStrings.Has(key));
        Assert.NotEqual(UiStrings.Get(key, UiLanguage.Romanian), UiStrings.Get(key, UiLanguage.English));
    }
}
