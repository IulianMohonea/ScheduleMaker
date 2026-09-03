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

    /// <summary>
    /// A lesson the way <c>OrToolsSolutionReader</c> makes one: no id of its own, and no pin. Every
    /// generated slot on a board therefore carries the same <c>Id</c> 0, which is why nothing in the
    /// editor may address one by id.
    /// </summary>
    private TimeSlot AddGeneratedSlot(
        string className, string subjectName, DayOfWeek day, int period, string classroom)
    {
        var assignment = Assignment(className, subjectName);
        var slot = new TimeSlot
        {
            Id = 0,
            ClassId = assignment.ClassId,
            Class = assignment.Class,
            ClassSubjectId = assignment.Id,
            ClassSubject = assignment,
            Day = day,
            Hour = period,
            Classroom = classroom,
        };

        _host.State.Current!.TimeSlots.Add(slot);
        return slot;
    }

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
        var refused = _host.State.MoveSlot(moved, DayOfWeek.Monday, settings.StartingHour, settings);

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
        var moved = _host.State.MoveSlot(slot, DayOfWeek.Monday, settings.StartingHour + 2, settings);

        Assert.True(moved.Ok, moved.Error);
        Assert.Equal(2, slot.Hour);
    }

    // --- Hard pins: which hours the next run must leave alone --------------------------------
    // ScheduleGenerationService reads TimeSlot.HardPinned to tell a promise about a cell from an
    // hour that merely happens to sit there: an unpinned hour a regeneration is free to move (and to
    // release once a later rule has made it illegal), a pinned one it must keep.
    //
    // NOTHING PINS BY ITSELF. The flag is only ever set by SetHardPinned, behind the pushpin on the
    // tile, because a hard pin is a promise and most hand-placed hours are a first draft. Both the
    // original `Id != 0` marker and the first cut of this flag pinned on placement, which made every
    // hour anybody dropped a cell the next run could not move.

    [Fact]
    public async Task PlacingAnHourByHandDoesNotPinIt()
    {
        await ImportVisitedLabWorkbookAsync();
        PlaceFirstHour("9A", "MAT", DayOfWeek.Monday);

        Assert.False(_host.State.Current!.TimeSlots.Single().HardPinned);
    }

    [Fact]
    public async Task MovingALessonNeitherPinsNorReleasesIt()
    {
        await ImportVisitedLabWorkbookAsync();
        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "generated");
        var generated = AddGeneratedSlot("9A", "MAT", DayOfWeek.Monday, 0, "12");

        var moved = _host.State.MoveSlot(generated, DayOfWeek.Tuesday, settings.StartingHour, settings);

        Assert.True(moved.Ok, moved.Error);
        var slot = Assert.Single(_host.State.Current!.TimeSlots);
        Assert.Equal(DayOfWeek.Tuesday, slot.Day);
        Assert.False(slot.HardPinned);
    }

    [Fact]
    public async Task APinTravelsWithTheHourItIsOn()
    {
        // You moved the promise, you did not withdraw it: dragging a pinned hour to another cell
        // pins the cell it lands in.
        await ImportVisitedLabWorkbookAsync();
        var settings = _host.Data.Settings;
        PlaceFirstHour("9A", "MAT", DayOfWeek.Monday);
        var slot = _host.State.Current!.TimeSlots.Single();
        _host.State.SetHardPinned(slot, true);

        var moved = _host.State.MoveSlot(slot, DayOfWeek.Tuesday, settings.StartingHour + 2, settings);

        Assert.True(moved.Ok, moved.Error);
        Assert.Equal(DayOfWeek.Tuesday, slot.Day);
        Assert.True(slot.HardPinned);
    }

    [Fact]
    public async Task APinCanBeSetAndLiftedWithoutMovingTheHour()
    {
        // The whole reason for a flag rather than an id: any hour on the board can be promised or
        // released, whoever put it there, without it leaving the cell it is in.
        await ImportVisitedLabWorkbookAsync();
        PlaceFirstHour("9A", "MAT", DayOfWeek.Monday);
        var placed = _host.State.Current!.TimeSlots.Single();

        _host.State.SetHardPinned(placed, true);
        Assert.True(placed.HardPinned);

        _host.State.SetHardPinned(placed, false);
        Assert.False(placed.HardPinned);

        Assert.Equal(DayOfWeek.Monday, placed.Day);
        Assert.Equal(0, placed.Hour);
    }

    [Fact]
    public async Task APinSurvivesBeingReloadedFromTheProfile()
    {
        // The flag rides in the run state's JSON blob, so it needs no schema change - but it does
        // need to be in the two mappers, or it would live only as long as the page.
        await ImportVisitedLabWorkbookAsync();
        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "generated");
        var pinned = AddGeneratedSlot("9A", "MAT", DayOfWeek.Monday, 0, "12");
        AddGeneratedSlot("9A", "MAT", DayOfWeek.Tuesday, 0, "12");
        _host.State.SetHardPinned(pinned, true);

        _host.State.ReloadFromActiveProfile();

        Assert.Equal(
            new[] { true, false },
            _host.State.Current!.TimeSlots.Select(slot => slot.HardPinned));
    }

    [Fact]
    public async Task AnHourThatIsNotOnTheBoardCannotBePinned()
    {
        await ImportVisitedLabWorkbookAsync();
        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "generated");
        var assignment = Assignment("9A", "MAT");
        var strayer = new TimeSlot
        {
            ClassId = assignment.ClassId,
            Class = assignment.Class,
            ClassSubjectId = assignment.Id,
            ClassSubject = assignment,
            Day = DayOfWeek.Monday,
            Hour = 0,
        };

        _host.State.SetHardPinned(strayer, true);

        Assert.False(strayer.HardPinned);
        Assert.Empty(_host.State.Current!.TimeSlots);
    }

    [Fact]
    public void ThePinTileHasBothLanguages()
    {
        // The page renders these; a typo would surface to the user as the raw key.
        foreach (string key in new[]
        {
            "pin.pinSlot", "pin.unpinSlot", "pin.pinBlock", "pin.unpinBlock",
            "pin.confirmSlot", "pin.confirmBlock", "pin.deleteAnyway", "pin.unblockAnyway",
        })
        {
            Assert.True(UiStrings.Has(key), key);
            Assert.NotEqual(
                UiStrings.Get(key, UiLanguage.Romanian),
                UiStrings.Get(key, UiLanguage.English));
        }
    }

    // --- ...which is why the editor may not address a lesson by its id -------------------------
    // Every generated lesson carries Id 0, so an id is not an address on a generated timetable: it
    // names all of them at once. Removing by id emptied the board, moving by id moved whichever one
    // came first, and excusing "the slot being moved" from the busy checks by id excused the lot.

    [Fact]
    public async Task RemovingOneGeneratedLessonLeavesTheOthersOnTheBoard()
    {
        await ImportVisitedLabWorkbookAsync();
        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "generated");

        var monday = AddGeneratedSlot("9A", "MAT", DayOfWeek.Monday, 0, "12");
        var tuesday = AddGeneratedSlot("9A", "MAT", DayOfWeek.Tuesday, 0, "12");
        var wednesday = AddGeneratedSlot("9B", "MAT", DayOfWeek.Wednesday, 0, "13");

        _host.State.RemoveSlot(tuesday);

        Assert.Equal(new[] { monday, wednesday }, _host.State.Current!.TimeSlots);
    }

    [Fact]
    public async Task MovingOneGeneratedLessonLeavesTheOthersWhereTheyAre()
    {
        await ImportVisitedLabWorkbookAsync();
        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "generated");

        var monday = AddGeneratedSlot("9A", "MAT", DayOfWeek.Monday, 0, "12");
        var tuesday = AddGeneratedSlot("9A", "MAT", DayOfWeek.Tuesday, 0, "12");

        var moved = _host.State.MoveSlot(tuesday, DayOfWeek.Friday, settings.StartingHour, settings);

        Assert.True(moved.Ok, moved.Error);
        Assert.Equal(DayOfWeek.Friday, tuesday.Day);
        Assert.Equal(DayOfWeek.Monday, monday.Day);
        Assert.Equal(0, monday.Id);
    }

    [Fact]
    public async Task MovingAGeneratedLessonIsStillCheckedAgainstTheOtherGeneratedOnes()
    {
        // Only the lesson being moved is excused from the busy checks. By id, every generated lesson
        // was — so this move landed 9B in a lab 9A was already holding.
        await ImportVisitedLabWorkbookAsync();
        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "generated");

        AddGeneratedSlot("9A", "BIO", DayOfWeek.Monday, 0, "L1");
        var visiting = AddGeneratedSlot("9B", "BIO", DayOfWeek.Tuesday, 0, "L1");

        var refused = _host.State.MoveSlot(visiting, DayOfWeek.Monday, settings.StartingHour, settings);

        Assert.False(refused.Ok);
        Assert.Equal("place.err.classroomBusy", refused.Error);
        Assert.Equal(new[] { "L1", "9A" }, refused.ErrorArgs);
        Assert.Equal(DayOfWeek.Tuesday, visiting.Day);
    }

    [Fact]
    public async Task ALessonThatIsNotOnTheBoardCannotBeMoved()
    {
        await ImportVisitedLabWorkbookAsync();
        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "generated");

        var onTheBoard = AddGeneratedSlot("9A", "MAT", DayOfWeek.Monday, 0, "12");
        _host.State.RemoveSlot(onTheBoard);

        var refused = _host.State.MoveSlot(onTheBoard, DayOfWeek.Tuesday, settings.StartingHour, settings);

        Assert.False(refused.Ok);
        Assert.Equal("place.err.noSchedule", refused.Error);
        Assert.Empty(_host.State.Current!.TimeSlots);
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
        var moved = _host.State.MoveSlot(slot, DayOfWeek.Tuesday, settings.StartingHour, settings);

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
        var moved = _host.State.MoveSlot(slot, DayOfWeek.Monday, settings.StartingHour, settings);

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
        var changed = _host.State.SetSlotRoom(slot, "labC", settings);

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
        var refused = _host.State.SetSlotRoom(slot, "labC", settings);

        Assert.False(refused.Ok);
        Assert.Equal("place.err.classroomBusy", refused.Error);
        Assert.Equal(new[] { "labC", "9B" }, refused.ErrorArgs);
        Assert.Equal("12", slot.Classroom);
    }
}
