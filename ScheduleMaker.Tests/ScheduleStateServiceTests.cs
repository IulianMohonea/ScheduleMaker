using ProiectOrarV2.Algorithm.Classrooms;
using ProiectOrarV2.Algorithm.Models;
using ScheduleMaker.Web.Services;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// <see cref="ScheduleMaker.Web.Services.ScheduleStateService"/> — what the manual editor lets you
/// place. Covers the classroom rule specifically: one room holds one class at a time, so a lesson is
/// refused when a room it needs is already holding another class, whichever board it is being placed
/// from — unless the lesson has a choice of rooms and one of them is still free. The solver enforces
/// the same rule through the same authority, and <see cref="ScheduleConflictTests"/> covers what the
/// validator makes of a finished timetable.
/// </summary>
public class ScheduleStateServiceTests : IDisposable
{
    private readonly SqliteTestHost _host = new();
    private readonly List<string> _workbooks = new();

    public void Dispose()
    {
        _host.Dispose();
        foreach (var path in _workbooks.Where(File.Exists))
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Two classes with a room of their own — 9A in 12, 9B in 13 — that both come to the lab L1 for
    /// biology. The lab is the clash: it is nobody's own room, so both classes are really in it.
    /// </summary>
    private Task ImportVisitedLabWorkbookAsync() => ImportAsync(
        new[] { ("9A", "MAT", "12"), ("9A", "BIO", "L1"), ("9B", "MAT", "13"), ("9B", "BIO", "L1") },
        new[]
        {
            ("POP ANA", "9A", "MAT", 4),
            ("ION DAN", "9B", "MAT", 4),
            ("MARIN EVA", "9A", "BIO", 2),
            ("TOMA ILIE", "9B", "BIO", 2),
        });

    /// <summary>Two classes whose own room is the same one — the case the data cannot enforce.</summary>
    private Task ImportSharedBaseRoomWorkbookAsync() => ImportAsync(
        new[] { ("9A", "MAT", "12"), ("9B", "MAT", "12") },
        new[] { ("POP ANA", "9A", "MAT", 4), ("ION DAN", "9B", "MAT", 4) });

    /// <summary>
    /// The multi-room case: 9A's chemistry is taught in the class's own room 12 <b>or</b> in labC —
    /// one of them per hour, never both — while 9B's biology is only ever in labC. So labC is the
    /// room the two can fight over, and room 12 is the way out of that fight.
    /// </summary>
    private Task ImportRoomChoiceWorkbookAsync() => ImportAsync(
        new[] { ("9A", "CHI", "12, labC"), ("9A", "MAT", "12"), ("9B", "BIO", "labC") },
        new[]
        {
            ("POP ANA", "9A", "CHI", 3),
            ("DUMA VLAD", "9A", "MAT", 4),
            ("ION DAN", "9B", "BIO", 2),
        });

    private async Task ImportAsync(
        (string Class, string Subject, string Rooms)[] classRows,
        (string Teacher, string Class, string Subject, int Hours)[] teacherRows)
    {
        string path = TempWorkbook.NewPath();
        TempWorkbook.WriteSummary(path, classRows, teacherRows);
        _workbooks.Add(path);

        await using var stream = File.OpenRead(path);
        await _host.Data.ImportFromExcelAsync(stream, Path.GetFileName(path));
    }

    private ClassSubject Assignment(string className, string subjectName) =>
        _host.Data.Data.ClassSubjects.Single(assignment =>
            assignment.Class.Name == className && assignment.Subject.Name == subjectName);

    private void PlaceFirstHour(string className, string subjectName, DayOfWeek day)
    {
        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "manual");
        var placed = _host.State.Place(Assignment(className, subjectName), day, settings.StartingHour, settings);
        Assert.True(placed.Ok, placed.Error);
    }

    [Fact]
    public async Task AClassroomHeldByAnotherClassRefusesThePlacement()
    {
        await ImportVisitedLabWorkbookAsync();
        PlaceFirstHour("9A", "BIO", DayOfWeek.Monday);

        var settings = _host.Data.Settings;
        var refused = _host.State.CanPlace(
            Assignment("9B", "BIO"), DayOfWeek.Monday, settings.StartingHour, settings);

        Assert.False(refused.Ok);
        Assert.Equal("place.err.classroomBusy", refused.Error);
        // The cell says which room and who is in it — neither is on the board being edited.
        Assert.Equal(new[] { "L1", "9A" }, refused.ErrorArgs);
    }

    [Fact]
    public async Task TwoClassesWhoseOwnRoomIsTheSameOneCannotShareTheHour()
    {
        // Room 12 is where both are usually taught, and one room holds one class: refused.
        await ImportSharedBaseRoomWorkbookAsync();
        PlaceFirstHour("9A", "MAT", DayOfWeek.Monday);

        var settings = _host.Data.Settings;
        var refused = _host.State.CanPlace(
            Assignment("9B", "MAT"), DayOfWeek.Monday, settings.StartingHour, settings);

        Assert.False(refused.Ok);
        Assert.Equal("place.err.classroomBusy", refused.Error);
        Assert.Equal(new[] { "12", "9A" }, refused.ErrorArgs);
    }

    [Fact]
    public async Task TheSameClassroomAtAnotherHourIsFree()
    {
        await ImportVisitedLabWorkbookAsync();
        PlaceFirstHour("9A", "BIO", DayOfWeek.Monday);

        var settings = _host.Data.Settings;
        var check = _host.State.CanPlace(
            Assignment("9B", "BIO"), DayOfWeek.Monday, settings.StartingHour + 1, settings);

        Assert.True(check.Ok);
        Assert.Null(check.Error);
    }

    [Fact]
    public async Task PlaceIsRefusedByTheSameRuleTheShadingUses()
    {
        await ImportVisitedLabWorkbookAsync();
        PlaceFirstHour("9A", "BIO", DayOfWeek.Monday);

        var settings = _host.Data.Settings;
        var refused = _host.State.Place(
            Assignment("9B", "BIO"), DayOfWeek.Monday, settings.StartingHour, settings);

        Assert.False(refused.Ok);
        Assert.Equal("place.err.classroomBusy", refused.Error);
        Assert.Single(_host.State.Current!.TimeSlots);
    }

    [Fact]
    public async Task MovingALessonIntoAHeldClassroomLeavesItWhereItWas()
    {
        await ImportVisitedLabWorkbookAsync();
        PlaceFirstHour("9A", "BIO", DayOfWeek.Monday);
        PlaceFirstHour("9B", "BIO", DayOfWeek.Tuesday);

        var settings = _host.Data.Settings;
        var moved = _host.State.Current!.TimeSlots.Single(slot => slot.Day == DayOfWeek.Tuesday);
        var refused = _host.State.MoveSlot(moved.Id, DayOfWeek.Monday, settings.StartingHour, settings);

        Assert.False(refused.Ok);
        Assert.Equal("place.err.classroomBusy", refused.Error);
        Assert.Equal(DayOfWeek.Tuesday, moved.Day);
    }

    [Fact]
    public async Task MovingALessonWithinItsOwnClassroomIsAllowed()
    {
        // The lesson must not read as blocking itself out of its own room.
        await ImportVisitedLabWorkbookAsync();
        PlaceFirstHour("9A", "BIO", DayOfWeek.Monday);

        var settings = _host.Data.Settings;
        var slot = _host.State.Current!.TimeSlots.Single();
        var moved = _host.State.MoveSlot(slot.Id, DayOfWeek.Monday, settings.StartingHour + 2, settings);

        Assert.True(moved.Ok, moved.Error);
        Assert.Equal(2, slot.Hour);
    }

    // --- Hand-placed vs generated: the id is the line between them ---------------------------
    // ScheduleGenerationService pins hand-placed lessons only (a generated slot carries Id 0), so
    // that a regeneration is free to move what it produced — and cannot have a stale timetable
    // override the shifts. These two tests pin down the marker that distinguishes them.

    [Fact]
    public async Task AHandPlacedLessonGetsAnIdSoItCountsAsAPin()
    {
        await ImportVisitedLabWorkbookAsync();
        PlaceFirstHour("9A", "MAT", DayOfWeek.Monday);

        Assert.NotEqual(0, _host.State.Current!.TimeSlots.Single().Id);
    }

    [Fact]
    public async Task MovingAGeneratedLessonMakesItHandPlaced()
    {
        await ImportVisitedLabWorkbookAsync();
        var settings = _host.Data.Settings;
        var schedule = _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "generated");

        // What the solution reader produces: a slot with no id of its own.
        var assignment = Assignment("9A", "MAT");
        schedule.TimeSlots.Add(new TimeSlot
        {
            Id = 0,
            ClassId = assignment.ClassId,
            Class = assignment.Class,
            ClassSubjectId = assignment.Id,
            ClassSubject = assignment,
            Day = DayOfWeek.Monday,
            Hour = 0,
            Classroom = "12",
        });

        var moved = _host.State.MoveSlot(0, DayOfWeek.Tuesday, settings.StartingHour, settings);

        Assert.True(moved.Ok, moved.Error);
        var slot = Assert.Single(_host.State.Current!.TimeSlots);
        Assert.Equal(DayOfWeek.Tuesday, slot.Day);
        Assert.NotEqual(0, slot.Id);
    }

    [Fact]
    public async Task AHandPlacedLessonIsStampedWithTheRoomTheSolverWouldGiveIt()
    {
        await ImportVisitedLabWorkbookAsync();
        PlaceFirstHour("9A", "MAT", DayOfWeek.Monday);

        Assert.Equal("12", _host.State.Current!.TimeSlots.Single().Classroom);
    }

    // --- Several rooms to choose from -------------------------------------------------------
    // An assignment whose Sali entry names several rooms ("12, labC") is taught in ONE of them per
    // hour. The solver picks for a lesson it generates and the slot carries that choice; these cover
    // the editor's half of it — the room a person picks, and the one picked for them when they don't.

    [Fact]
    public async Task AMultiRoomLessonIsStampedWithOneRoomAndOccupiesOnlyThatOne()
    {
        // labC is taken, room 12 is free: the hour goes in 12 — and is stamped "12", not the whole
        // "12, labC" list, which would have it occupying labC as well and clashing with 9B.
        await ImportRoomChoiceWorkbookAsync();
        PlaceFirstHour("9B", "BIO", DayOfWeek.Monday);
        PlaceFirstHour("9A", "CHI", DayOfWeek.Monday);

        var settings = _host.Data.Settings;
        var chemistry = _host.State.Current!.TimeSlots.Single(slot => slot.ClassId == Assignment("9A", "CHI").ClassId);

        Assert.Equal("12", chemistry.Classroom);
        Assert.Equal(new[] { "12" }, ClassroomHelper.GetOccupiedRooms(chemistry));
        // The drop the room rule allowed is a timetable the room rule accepts. It used to be both.
        Assert.Empty(ClassroomHelper.GetRoomClashes(_host.State.Current!.TimeSlots, settings));
    }

    [Fact]
    public async Task ARoomThatWasPickedIsTheRoomTheHourGoesIn()
    {
        await ImportRoomChoiceWorkbookAsync();

        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "manual");
        var placed = _host.State.Place(
            Assignment("9A", "CHI"), DayOfWeek.Monday, settings.StartingHour, settings, "labC");

        Assert.True(placed.Ok, placed.Error);
        Assert.Equal("labC", _host.State.Current!.TimeSlots.Single().Classroom);
    }

    [Fact]
    public async Task PickingARoomAnotherClassHoldsIsRefusedEvenThoughTheOtherRoomIsFree()
    {
        // Room 12 is free, so with no room picked this cell would take the lesson. Picking labC is
        // the whole point: it says which room, and that room is 9B's.
        await ImportRoomChoiceWorkbookAsync();
        PlaceFirstHour("9B", "BIO", DayOfWeek.Monday);

        var settings = _host.Data.Settings;
        var free = _host.State.CanPlace(
            Assignment("9A", "CHI"), DayOfWeek.Monday, settings.StartingHour, settings);
        var refused = _host.State.CanPlace(
            Assignment("9A", "CHI"), DayOfWeek.Monday, settings.StartingHour, settings, null, "labC");

        Assert.True(free.Ok, free.Error);
        Assert.False(refused.Ok);
        Assert.Equal("place.err.classroomBusy", refused.Error);
        Assert.Equal(new[] { "labC", "9B" }, refused.ErrorArgs);
    }

    [Fact]
    public async Task ARoomTheCatalogDoesNotNameForTheSubjectIsRefused()
    {
        await ImportRoomChoiceWorkbookAsync();

        var settings = _host.Data.Settings;
        var refused = _host.State.CanPlace(
            Assignment("9A", "CHI"), DayOfWeek.Monday, settings.StartingHour, settings, null, "labF");

        Assert.False(refused.Ok);
        Assert.Equal("place.err.roomUnknown", refused.Error);
        Assert.Equal(new[] { "labF" }, refused.ErrorArgs);
    }

    [Fact]
    public async Task MovingALessonKeepsItsRoomWhenThatRoomIsFree()
    {
        await ImportRoomChoiceWorkbookAsync();

        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "manual");
        _host.State.Place(Assignment("9A", "CHI"), DayOfWeek.Monday, settings.StartingHour, settings, "labC");

        var slot = _host.State.Current!.TimeSlots.Single();
        var moved = _host.State.MoveSlot(slot.Id, DayOfWeek.Tuesday, settings.StartingHour, settings);

        Assert.True(moved.Ok, moved.Error);
        Assert.Equal("labC", slot.Classroom);
    }

    [Fact]
    public async Task MovingALessonIntoAnHourWhereItsRoomIsTakenSwitchesItToTheFreeOne()
    {
        // The cell is shaded green (one of the lesson's rooms is free), so the move has to succeed —
        // and the lesson has to end up somewhere real: room 12, re-stamped, with labC left to 9B.
        await ImportRoomChoiceWorkbookAsync();

        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "manual");
        _host.State.Place(Assignment("9A", "CHI"), DayOfWeek.Tuesday, settings.StartingHour, settings, "labC");
        PlaceFirstHour("9B", "BIO", DayOfWeek.Monday);

        var slot = _host.State.Current!.TimeSlots.Single(timeSlot => timeSlot.Day == DayOfWeek.Tuesday);
        var moved = _host.State.MoveSlot(slot.Id, DayOfWeek.Monday, settings.StartingHour, settings);

        Assert.True(moved.Ok, moved.Error);
        Assert.Equal("12", slot.Classroom);
        Assert.Empty(ClassroomHelper.GetRoomClashes(_host.State.Current!.TimeSlots, settings));
    }

    [Fact]
    public async Task TheRoomOfAPlacedLessonCanBeChangedForAnotherFreeOne()
    {
        await ImportRoomChoiceWorkbookAsync();

        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "manual");
        _host.State.Place(Assignment("9A", "CHI"), DayOfWeek.Monday, settings.StartingHour, settings, "12");

        var slot = _host.State.Current!.TimeSlots.Single();
        var changed = _host.State.SetSlotRoom(slot.Id, "labC", settings);

        Assert.True(changed.Ok, changed.Error);
        Assert.Equal("labC", slot.Classroom);
        Assert.Equal("labC", ScheduleStateService.PlacedRoom(slot));
    }

    [Fact]
    public async Task TheRoomOfAPlacedLessonCannotBeChangedIntoAHeldOne()
    {
        await ImportRoomChoiceWorkbookAsync();
        PlaceFirstHour("9B", "BIO", DayOfWeek.Monday);

        var settings = _host.Data.Settings;
        _host.State.Place(Assignment("9A", "CHI"), DayOfWeek.Monday, settings.StartingHour, settings, "12");

        var slot = _host.State.Current!.TimeSlots.Single(timeSlot => timeSlot.ClassSubject.Subject.Name == "CHI");
        var refused = _host.State.SetSlotRoom(slot.Id, "labC", settings);

        Assert.False(refused.Ok);
        Assert.Equal("place.err.classroomBusy", refused.Error);
        Assert.Equal(new[] { "labC", "9B" }, refused.ErrorArgs);
        Assert.Equal("12", slot.Classroom);
    }
}
