using ProiectOrarV2.Algorithm.Models;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// <see cref="ScheduleMaker.Web.Services.ScheduleStateService"/> — what the manual editor lets you
/// place. Covers the classroom rule specifically: a lesson is refused when the room it is taught in
/// is already holding another class, whichever board it is being placed from. The engines enforce
/// the same rule through <c>ClassroomHelper</c>, and <see cref="ScheduleConflictTests"/> covers what
/// the validator makes of a timetable that breaks it.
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

    /// <summary>Two classes taught by two teachers in the one room 12 — the room is the only clash.</summary>
    private async Task ImportSharedRoomWorkbookAsync()
    {
        string path = TempWorkbook.NewPath();
        TempWorkbook.WriteSummary(
            path,
            new[] { ("9A", "MAT", "12"), ("9B", "MAT", "12") },
            new[] { ("POP ANA", "9A", "MAT", 4), ("ION DAN", "9B", "MAT", 4) });
        _workbooks.Add(path);

        await using var stream = File.OpenRead(path);
        await _host.Data.ImportFromExcelAsync(stream, Path.GetFileName(path));
    }

    private ClassSubject Assignment(string className) =>
        _host.Data.Data.ClassSubjects.Single(assignment => assignment.Class.Name == className);

    private void PlaceFirstHour(string className, DayOfWeek day)
    {
        var settings = _host.Data.Settings;
        _host.State.EnsureEditable(settings, _host.Data.Data.ClassSubjects, "manual");
        var placed = _host.State.Place(Assignment(className), day, settings.StartingHour, settings);
        Assert.True(placed.Ok, placed.Error);
    }

    [Fact]
    public async Task AClassroomHeldByAnotherClassRefusesThePlacement()
    {
        await ImportSharedRoomWorkbookAsync();
        PlaceFirstHour("9A", DayOfWeek.Monday);

        var settings = _host.Data.Settings;
        var refused = _host.State.CanPlace(
            Assignment("9B"), DayOfWeek.Monday, settings.StartingHour, settings);

        Assert.False(refused.Ok);
        Assert.Equal("place.err.classroomBusy", refused.Error);
        // The cell says which room and who is in it — neither is on the board being edited.
        Assert.Equal(new[] { "12", "9A" }, refused.ErrorArgs);
    }

    [Fact]
    public async Task TheSameClassroomAtAnotherHourIsFree()
    {
        await ImportSharedRoomWorkbookAsync();
        PlaceFirstHour("9A", DayOfWeek.Monday);

        var settings = _host.Data.Settings;
        var check = _host.State.CanPlace(
            Assignment("9B"), DayOfWeek.Monday, settings.StartingHour + 1, settings);

        Assert.True(check.Ok);
        Assert.Null(check.Error);
    }

    [Fact]
    public async Task PlaceIsRefusedByTheSameRuleTheShadingUses()
    {
        await ImportSharedRoomWorkbookAsync();
        PlaceFirstHour("9A", DayOfWeek.Monday);

        var settings = _host.Data.Settings;
        var refused = _host.State.Place(
            Assignment("9B"), DayOfWeek.Monday, settings.StartingHour, settings);

        Assert.False(refused.Ok);
        Assert.Equal("place.err.classroomBusy", refused.Error);
        Assert.Single(_host.State.Current!.TimeSlots);
    }

    [Fact]
    public async Task MovingALessonIntoAHeldClassroomLeavesItWhereItWas()
    {
        await ImportSharedRoomWorkbookAsync();
        PlaceFirstHour("9A", DayOfWeek.Monday);
        PlaceFirstHour("9B", DayOfWeek.Tuesday);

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
        await ImportSharedRoomWorkbookAsync();
        PlaceFirstHour("9A", DayOfWeek.Monday);

        var settings = _host.Data.Settings;
        var slot = _host.State.Current!.TimeSlots.Single();
        var moved = _host.State.MoveSlot(slot.Id, DayOfWeek.Monday, settings.StartingHour + 2, settings);

        Assert.True(moved.Ok, moved.Error);
        Assert.Equal(2, slot.Hour);
    }

    [Fact]
    public async Task AHandPlacedLessonIsStampedWithTheRoomTheEnginesWouldGiveIt()
    {
        await ImportSharedRoomWorkbookAsync();
        PlaceFirstHour("9A", DayOfWeek.Monday);

        Assert.Equal("12", _host.State.Current!.TimeSlots.Single().Classroom);
    }
}
