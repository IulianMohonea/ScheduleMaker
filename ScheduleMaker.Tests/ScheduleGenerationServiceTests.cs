using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using ScheduleMaker.Web.Services;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// The parts of <see cref="ScheduleGenerationService"/> that can be tested without solving
/// anything: the guard that stops a run before it reaches an engine, and
/// <see cref="ScheduleGenerationService.BuildBoardPins"/> — which lessons of the board the next run
/// is made to keep. The success path is deliberately not exercised — see the scope note in
/// TestSetup.cs.
/// </summary>
public class ScheduleGenerationServiceTests
{
    [Fact]
    public void AnEmptyProfileIsRefusedInsteadOfFallingBackToOtherData()
    {
        using var host = new SqliteTestHost();

        var result = host.Generation.Generate(
            host.Data.CloneDataForGeneration(),
            host.Data.CloneSettings(),
            SettingsProfile.DefaultSettings,
            ExcelFormat.Legacy,
            exportToExcel: false);

        Assert.False(result.Succeeded);
        Assert.Equal("gen.error.noData", Assert.Single(result.Conflicts));

        // Nothing ran: no schedule, no candidates, no rows.
        Assert.Null(result.Schedule);
        Assert.Equal(0, result.GeneratedCount);
        Assert.Empty(result.Slots);
        Assert.Equal(0, result.SourceClassCount);
    }

    [Fact]
    public void AProfileWithClassesButNoAssignmentsIsAlsoRefused()
    {
        using var host = new SqliteTestHost();
        host.Data.AddClass("9A", "Test", true, 6);

        var result = host.Generation.Generate(
            host.Data.CloneDataForGeneration(),
            host.Data.CloneSettings(),
            SettingsProfile.DefaultSettings,
            ExcelFormat.Legacy,
            exportToExcel: false);

        Assert.False(result.Succeeded);
        Assert.Equal("gen.error.noData", Assert.Single(result.Conflicts));
    }

    [Fact]
    public void TheRefusalCarriesAKeyTheUiCanTranslate()
    {
        // Services are singletons shared by every tab, so they hand the page a key rather than a
        // sentence. A typo here would surface to the user as the raw key.
        Assert.True(UiStrings.Has("gen.error.noData"));
        Assert.NotEqual(
            UiStrings.Get("gen.error.noData", UiLanguage.Romanian),
            UiStrings.Get("gen.error.noData", UiLanguage.English));
    }

    // --- What the board keeps -----------------------------------------------------------------
    // Generate, throw away the day you did not like, generate again: everything still on the board
    // is a HARD pin, so only the deleted hours are placed afresh. TimeSlot.HardPinned says which of
    // those hours somebody promised, and that decides two things: whether the pin survives a run
    // asked for a fresh timetable, and what happens to one the catalog has outgrown.

    private static ClassSubject AddAssignment(
        SqliteTestHost host, string className, string subjectName, int hoursPerWeek)
    {
        var teacher = host.Data.AddTeacher($"PROF {subjectName}");
        var subject = host.Data.AddSubject(subjectName, null, 1, false);
        var classEntity = host.Data.Data.Classes.FirstOrDefault(item => item.Name == className)
            ?? host.Data.AddClass(className, "Test", true, null);

        return host.Data.AddAssignment(teacher.Id, classEntity.Id, subject.Id, hoursPerWeek, "12")!;
    }

    /// <param name="hardPinned">
    /// True is an hour somebody pinned - placed by hand, or pinned on the board afterwards. False is
    /// an hour the last run chose and nobody has promised anything about.
    /// </param>
    private static TimeSlot Lesson(
        ClassSubject assignment, DayOfWeek day, int period, bool hardPinned) =>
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

    private static Schedule Board(params TimeSlot[] lessons) => new() { TimeSlots = lessons.ToList() };

    private static ScheduleGenerationService.BoardPins Pin(
        SqliteTestHost host, Schedule board, bool keepGeneratedLessons = true) =>
        ScheduleGenerationService.BuildBoardPins(
            board, host.Data.CloneDataForGeneration(), host.Data.CloneSettings(), keepGeneratedLessons);

    [Fact]
    public void EveryHourLeftOnTheBoardIsKept()
    {
        using var host = new SqliteTestHost();
        var mathematics = AddAssignment(host, "9A", "MAT", 3);

        var pinned = Pin(host, Board(
            Lesson(mathematics, DayOfWeek.Monday, 0, hardPinned: false),   // the last run chose this
            Lesson(mathematics, DayOfWeek.Tuesday, 0, hardPinned: true))); // somebody pinned this

        Assert.Equal(2, pinned.Pins.Count);
        Assert.Equal(1, pinned.HardPinnedCount);
        Assert.Equal(1, pinned.KeptCount);
        Assert.Empty(pinned.Warnings);

        // The third weekly hour is the only one left free — the run places that, and nothing else.
        Assert.Equal(
            new[] { DayOfWeek.Tuesday, DayOfWeek.Monday },
            pinned.Pins.Select(pin => pin.Day));
    }

    [Fact]
    public void AFreshRunKeepsOnlyWhatSomebodyPinned()
    {
        using var host = new SqliteTestHost();
        var mathematics = AddAssignment(host, "9A", "MAT", 3);

        var pinned = Pin(host, Board(
            Lesson(mathematics, DayOfWeek.Monday, 0, hardPinned: false),
            Lesson(mathematics, DayOfWeek.Tuesday, 0, hardPinned: true)),
            keepGeneratedLessons: false);

        var pin = Assert.Single(pinned.Pins);
        Assert.Equal(DayOfWeek.Tuesday, pin.Day);
        Assert.Equal(1, pinned.HardPinnedCount);
        Assert.Equal(0, pinned.KeptCount);
    }

    [Fact]
    public void AnUnpinnedHourIsReleasedOnceItIsBlocked()
    {
        // Nobody promised this cell, so a rule made after it was placed simply frees it: the run
        // places that hour somewhere legal instead of refusing to run at all.
        using var host = new SqliteTestHost();
        var mathematics = AddAssignment(host, "9A", "MAT", 3);
        host.Data.BlockClassPeriod(
            mathematics.ClassId, DayOfWeek.Monday, 0, "consiliu", BlockedHourDisplay.NoShow);

        var pinned = Pin(host, Board(Lesson(mathematics, DayOfWeek.Monday, 0, hardPinned: false)));

        Assert.Empty(pinned.Pins);
        Assert.Equal(0, pinned.KeptCount);
        Assert.Contains("blocked hour", Assert.Single(pinned.Warnings));
    }

    [Fact]
    public void AHardPinnedHourStaysPinnedEvenOnceItIsBlocked()
    {
        // The other half of the same rule: a hard pin is HARD, and the model is where that collision
        // is reported - naming the lesson - rather than quietly moved here.
        using var host = new SqliteTestHost();
        var mathematics = AddAssignment(host, "9A", "MAT", 3);
        host.Data.BlockClassPeriod(
            mathematics.ClassId, DayOfWeek.Monday, 0, "consiliu", BlockedHourDisplay.NoShow);

        var pinned = Pin(host, Board(Lesson(mathematics, DayOfWeek.Monday, 0, hardPinned: true)));

        Assert.Single(pinned.Pins);
        Assert.Equal(1, pinned.HardPinnedCount);
        Assert.Empty(pinned.Warnings);
    }

    [Fact]
    public void TheBoardCannotKeepMoreHoursThanTheCatalogStillGives()
    {
        // Cut to one hour a week since the timetable was made: pinning both is an INFEASIBLE with
        // nothing to read, so the extra is dropped - and it is the pinned hour that survives.
        using var host = new SqliteTestHost();
        var mathematics = AddAssignment(host, "9A", "MAT", 1);

        var pinned = Pin(host, Board(
            Lesson(mathematics, DayOfWeek.Monday, 0, hardPinned: false),
            Lesson(mathematics, DayOfWeek.Tuesday, 0, hardPinned: true)));

        var pin = Assert.Single(pinned.Pins);
        Assert.Equal(DayOfWeek.Tuesday, pin.Day);
        Assert.Equal(1, pinned.HardPinnedCount);
        Assert.Equal(0, pinned.KeptCount);
        Assert.Contains("more hours than the catalog gives it", Assert.Single(pinned.Warnings));
    }

    [Fact]
    public void AnEmptyBoardPinsNothing()
    {
        using var host = new SqliteTestHost();
        AddAssignment(host, "9A", "MAT", 3);

        var pinned = Pin(host, Board());

        Assert.Empty(pinned.Pins);
        Assert.Empty(pinned.Warnings);
    }

    // --- A pin outlives the run that honours it -----------------------------------------------
    // OrToolsSolutionReader builds every lesson of its answer from scratch, so the flags the board
    // carried are not on it. Without RestoreHardPins a hard pin would be honoured exactly once and
    // the next run would be free to move that hour - which is the opposite of what pinning means.

    [Fact]
    public void TheHoursThatWerePinnedIntoARunComeBackPinned()
    {
        using var host = new SqliteTestHost();
        var mathematics = AddAssignment(host, "9A", "MAT", 3);
        var data = host.Data.CloneDataForGeneration();
        var settings = host.Data.CloneSettings();

        var board = ScheduleGenerationService.BuildBoardPins(
            Board(
                Lesson(mathematics, DayOfWeek.Monday, 0, hardPinned: true),
                Lesson(mathematics, DayOfWeek.Tuesday, 0, hardPinned: false)),
            data,
            settings,
            keepGeneratedLessons: true);

        // The answer as the solution reader would hand it over: the same cells, no flags at all.
        var assignment = data.ClassSubjects.Single();
        var solved = Board(
            Lesson(assignment, DayOfWeek.Monday, 0, hardPinned: false),
            Lesson(assignment, DayOfWeek.Tuesday, 0, hardPinned: false),
            Lesson(assignment, DayOfWeek.Friday, 0, hardPinned: false));

        ScheduleGenerationService.RestoreHardPins(solved, board.HardPins);

        Assert.Equal(
            new[] { true, false, false },
            solved.TimeSlots.Select(slot => slot.HardPinned));
    }

    [Fact]
    public void ARunWithNothingPinnedLeavesEveryHourFree()
    {
        using var host = new SqliteTestHost();
        var mathematics = AddAssignment(host, "9A", "MAT", 3);
        var solved = Board(Lesson(mathematics, DayOfWeek.Monday, 0, hardPinned: false));

        ScheduleGenerationService.RestoreHardPins(solved, Array.Empty<FixedAssignment>());

        Assert.All(solved.TimeSlots, slot => Assert.False(slot.HardPinned));
    }

    [Fact]
    public void TheKeepTheBoardCheckboxHasBothLanguages()
    {
        foreach (string key in new[]
        {
            "generate.keepBoard", "generate.keepBoardHint", "generate.keptHard", "generate.hardPinned",
        })
        {
            Assert.True(UiStrings.Has(key), key);
            Assert.NotEqual(
                UiStrings.Get(key, UiLanguage.Romanian),
                UiStrings.Get(key, UiLanguage.English));
        }
    }
}
