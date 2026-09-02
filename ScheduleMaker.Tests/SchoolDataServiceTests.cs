using ScheduleMaker.Web.Services;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// <see cref="ScheduleMaker.Web.Services.SchoolDataService"/> — the hub that owns the active
/// profile's catalog and run state. Covers the Excel upload path, write-through editing, and the
/// isolated copy generation consumes.
/// </summary>
public class SchoolDataServiceTests : IDisposable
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

    private string Workbook(
        (string Class, string Subject, string Rooms)[] classRows,
        (string Teacher, string Class, string Subject, int Hours)[] teacherRows)
    {
        string path = TempWorkbook.NewPath();
        TempWorkbook.WriteSummary(path, classRows, teacherRows);
        _workbooks.Add(path);
        return path;
    }

    private Task<ExcelImportOutcome> ImportAsync(string path) =>
        ImportAsync(path, Path.GetFileName(path));

    private async Task<ExcelImportOutcome> ImportAsync(string path, string fileName)
    {
        await using var stream = File.OpenRead(path);
        return await _host.Data.ImportFromExcelAsync(stream, fileName);
    }

    private string SimpleWorkbook() => Workbook(
        new[] { ("9A", "MAT", "12"), ("9A", "ROM", "12") },
        new[] { ("POP ANA", "9A", "MAT", 4), ("ION DAN", "9A", "ROM", 4) });

    [Fact]
    public void AFreshStoreSeedsOneEmptyDefaultProfile()
    {
        Assert.Equal("Default", Assert.Single(_host.Data.Profiles).Name);
        Assert.Empty(_host.Data.Data.Classes);
        Assert.Empty(_host.Data.Data.Teachers);
    }

    [Fact]
    public async Task ImportFromExcel_FillsTheActiveProfile()
    {
        await ImportAsync(SimpleWorkbook());

        Assert.Single(_host.Data.Data.Classes);
        Assert.Equal(2, _host.Data.Data.Teachers.Count);
        Assert.Equal(2, _host.Data.Data.ClassSubjects.Count);
        Assert.True(_host.Data.UsingExcel);
        Assert.NotNull(_host.Data.SourcePath);
    }

    [Fact]
    public async Task ImportFromExcel_RecordsTheImportWarningsOnTheProfileButNotOnTheGenerationCopy()
    {
        // ROM is declared for the class but nobody teaches it.
        await ImportAsync(Workbook(
            new[] { ("9A", "MAT", "12"), ("9A", "ROM", "12") },
            new[] { ("POP ANA", "9A", "MAT", 4) }));

        var warning = Assert.Single(_host.Data.ImportWarnings);
        Assert.Contains("9A - ROM", warning);

        // They belong to the profile, not to the in-memory graph: a reload must still have them.
        _host.Data.SwitchProfile(_host.Data.ActiveProfileId);
        Assert.Single(_host.Data.ImportWarnings);

        // But they are NOT handed to a generation run. They describe the workbook that was
        // imported — this one is about a row the import turns into no assignment at all — so
        // replaying them told the user about problems no edit of theirs could ever clear.
        // Generation warns about the catalog it is given instead.
        Assert.Empty(_host.Data.CloneDataForGeneration().ImportWarnings);
    }

    [Fact]
    public async Task EditingTheCatalogDropsTheStaleImportWarnings()
    {
        // ROM is declared for the class but nobody teaches it, so the import flags it.
        await ImportAsync(Workbook(
            new[] { ("9A", "MAT", "12"), ("9A", "ROM", "12") },
            new[] { ("POP ANA", "9A", "MAT", 4) }));

        Assert.Single(_host.Data.ImportWarnings);

        // Removing the subject the warning is about must not leave the warning behind: it described
        // the workbook, and this catalog is no longer that workbook. Any hand edit does it.
        var subject = _host.Data.Data.Subjects.First(item => item.Name == "MAT");
        _host.Data.RemoveSubject(subject.Id);

        Assert.Empty(_host.Data.ImportWarnings);

        // And it stays gone across a reload — the run state was saved, not just the field.
        _host.Data.SwitchProfile(_host.Data.ActiveProfileId);
        Assert.Empty(_host.Data.ImportWarnings);
    }

    [Fact]
    public async Task ImportFromExcel_IntoAnEmptyProfile_FillsItInPlace()
    {
        // Nothing to preserve, so no second profile is made — a fresh start plus one import must
        // not leave a stray empty profile behind.
        var outcome = await ImportAsync(SimpleWorkbook());

        Assert.False(outcome.CreatedProfile);
        Assert.Equal("Default", Assert.Single(_host.Data.Profiles).Name);
        Assert.Equal("Default", outcome.ProfileName);
    }

    [Fact]
    public async Task ImportFromExcel_OverANonEmptyProfile_LandsInANewOne()
    {
        await ImportAsync(SimpleWorkbook());
        int firstProfileId = _host.Data.ActiveProfileId;

        var outcome = await ImportAsync(Workbook(
            new[] { ("5A", "BIO", "25") },
            new[] { ("MARIN ELENA", "5A", "BIO", 1) }));

        // The workbook is active in a profile of its own …
        Assert.True(outcome.CreatedProfile);
        Assert.NotEqual(firstProfileId, _host.Data.ActiveProfileId);
        Assert.Equal("5A", Assert.Single(_host.Data.Data.Classes).Name);
        Assert.Equal("MARIN ELENA", Assert.Single(_host.Data.Data.Teachers).Name);

        // … and the profile it was imported over still holds every row it had.
        var kept = _host.Repository.LoadProfile(firstProfileId);
        Assert.Equal("9A", Assert.Single(kept.Classes).Name);
        Assert.Equal(2, kept.Teachers.Count);
        Assert.Equal(2, kept.ClassSubjects.Count);
    }

    [Fact]
    public async Task ImportFromExcel_OverANonEmptyProfile_KeepsThatProfileSwitchable()
    {
        await ImportAsync(SimpleWorkbook());
        int firstProfileId = _host.Data.ActiveProfileId;

        await ImportAsync(Workbook(
            new[] { ("5A", "BIO", "25") },
            new[] { ("MARIN ELENA", "5A", "BIO", 1) }));
        _host.Data.SwitchProfile(firstProfileId);

        // Switching back is the whole recovery story, so it has to actually work.
        Assert.Equal(2, _host.Data.Profiles.Count);
        Assert.Equal("9A", Assert.Single(_host.Data.Data.Classes).Name);
    }

    [Fact]
    public async Task ImportFromExcel_NamesTheNewProfileAfterTheWorkbook()
    {
        string workbook = SimpleWorkbook();
        await ImportAsync(workbook, "Date_Reale.xlsx");

        var second = await ImportAsync(workbook, "Date_Reale.xlsx");
        var third = await ImportAsync(workbook, "Date_Reale.xlsx");

        // The extension is dropped, and a name already taken is suffixed the way a profile-file
        // import suffixes one — an import is always additive, so the names have to stay distinct.
        Assert.Equal("Date_Reale", second.ProfileName);
        Assert.Equal("Date_Reale (2)", third.ProfileName);
    }

    [Fact]
    public void EditsAreWrittenThroughImmediately()
    {
        var teacher = _host.Data.AddTeacher("POP ANA");
        var subject = _host.Data.AddSubject("MAT", 2, 1, true);
        var classEntity = _host.Data.AddClass("9A", "Test", true, 6);
        _host.Data.AddAssignment(teacher.Id, classEntity.Id, subject.Id, 4);

        // Re-reading the profile from SQLite must show the same thing: there is no Save button.
        var reloaded = _host.Repository.LoadProfile(_host.Data.ActiveProfileId);

        Assert.Equal("POP ANA", Assert.Single(reloaded.Teachers).Name);
        Assert.Equal(4, Assert.Single(reloaded.ClassSubjects).NumberOfHoursPerWeek);
    }

    [Fact]
    public void AnAssignmentKeepsTheRoomItWasAddedWith()
    {
        var teacher = _host.Data.AddTeacher("POP ANA");
        var subject = _host.Data.AddSubject("MAT", 2, 1, true);
        var classEntity = _host.Data.AddClass("9A", "Test", true, 6);

        // Typed with stray padding, and as a two-room list — the shape the Sali column uses when a
        // subject's groups run at once in two rooms. Stored verbatim apart from the trim.
        _host.Data.AddAssignment(teacher.Id, classEntity.Id, subject.Id, 4, "  14, 16 ");

        Assert.Equal("14, 16", Assert.Single(_host.Data.Data.ClassSubjects).PreferredClassroom);
        Assert.Equal(
            "14, 16",
            Assert.Single(_host.Repository.LoadProfile(_host.Data.ActiveProfileId).ClassSubjects)
                .PreferredClassroom);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AnAssignmentWithNoRoomStoresNullRatherThanBlank(string? room)
    {
        var teacher = _host.Data.AddTeacher("POP ANA");
        var subject = _host.Data.AddSubject("MAT", 2, 1, true);
        var classEntity = _host.Data.AddClass("9A", "Test", true, 6);

        _host.Data.AddAssignment(teacher.Id, classEntity.Id, subject.Id, 4, room);

        // Null is how the catalog says "nowhere stated" — ClassroomHelper books nothing for such a
        // lesson, and a surviving "   " would read as a room name in an export.
        Assert.Null(Assert.Single(_host.Data.Data.ClassSubjects).PreferredClassroom);
    }

    [Fact]
    public void RemovingAClassCascadesToItsAssignments()
    {
        var teacher = _host.Data.AddTeacher("POP ANA");
        var subject = _host.Data.AddSubject("MAT", 2, 1, true);
        var first = _host.Data.AddClass("9A", "Test", true, 6);
        var second = _host.Data.AddClass("9B", "Test", true, 6);
        _host.Data.AddAssignment(teacher.Id, first.Id, subject.Id, 4);
        _host.Data.AddAssignment(teacher.Id, second.Id, subject.Id, 4);

        _host.Data.RemoveClass(first.Id);

        Assert.Equal("9B", Assert.Single(_host.Data.Data.Classes).Name);
        Assert.Equal(second.Id, Assert.Single(_host.Data.Data.ClassSubjects).ClassId);
        Assert.Single(_host.Repository.LoadProfile(_host.Data.ActiveProfileId).ClassSubjects);
    }

    [Fact]
    public async Task CloneDataForGeneration_IsASeparateGraphWithTheSameIds()
    {
        await ImportAsync(SimpleWorkbook());

        var copy = _host.Data.CloneDataForGeneration();

        Assert.NotSame(_host.Data.Data, copy);
        Assert.Equal(
            _host.Data.Data.ClassSubjects.Select(cs => cs.Id).OrderBy(id => id),
            copy.ClassSubjects.Select(cs => cs.Id).OrderBy(id => id));
        Assert.All(copy.ClassSubjects, assignment =>
            Assert.DoesNotContain(_host.Data.Data.ClassSubjects, live => ReferenceEquals(live, assignment)));
    }

    [Fact]
    public async Task CloneDataForGeneration_ProtectsTheLiveGraphFromWritesToTheCopy()
    {
        await ImportAsync(SimpleWorkbook());
        var copy = _host.Data.CloneDataForGeneration();

        // Whatever a run writes on its own copy must not reach the graph the pages are bound to.
        foreach (var assignment in copy.ClassSubjects)
        {
            assignment.ScheduledHours = 3;
        }

        Assert.All(_host.Data.Data.ClassSubjects, assignment => Assert.Equal(0, assignment.ScheduledHours));
    }

    [Fact]
    public void CloneDataForGeneration_ReflectsEditsMadeSinceTheImport()
    {
        var teacher = _host.Data.AddTeacher("POP ANA");
        var subject = _host.Data.AddSubject("MAT", 2, 1, true);
        var first = _host.Data.AddClass("9A", "Test", true, 6);
        var second = _host.Data.AddClass("9B", "Test", true, 6);
        _host.Data.AddAssignment(teacher.Id, first.Id, subject.Id, 4);
        _host.Data.AddAssignment(teacher.Id, second.Id, subject.Id, 4);

        _host.Data.RemoveClass(second.Id);

        Assert.Equal("9A", Assert.Single(_host.Data.CloneDataForGeneration().Classes).Name);
    }

    [Fact]
    public async Task Clean_EmptiesTheCatalogAndItsWarnings()
    {
        await ImportAsync(Workbook(
            new[] { ("9A", "MAT", "12"), ("9A", "ROM", "12") },
            new[] { ("POP ANA", "9A", "MAT", 4) }));
        Assert.NotEmpty(_host.Data.Data.ImportWarnings);

        _host.Data.Clean();

        Assert.Empty(_host.Data.Data.Classes);
        Assert.Empty(_host.Data.Data.ClassSubjects);
        Assert.Empty(_host.Data.CloneDataForGeneration().ImportWarnings);
        Assert.False(_host.Data.UsingExcel);
    }

    [Fact]
    public void CloneSettings_HandsOutADetachedCopy()
    {
        var staged = _host.Data.CloneSettings();
        staged.StartingHour = 9;

        Assert.NotEqual(9, _host.Data.Settings.StartingHour);

        _host.Data.SaveSettings(staged);

        Assert.Equal(9, _host.Data.Settings.StartingHour);
    }

    [Fact]
    public void SavedSettingsSurviveAProfileReload()
    {
        // Values no preset would hand out, so the assertion cannot pass by defaulting.
        var staged = _host.Data.CloneSettings();
        staged.LastStartingHour = 17;
        staged.StartingMinute = 15;
        _host.Data.SaveSettings(staged);

        _host.Data.SwitchProfile(_host.Data.ActiveProfileId);

        Assert.Equal(17, _host.Data.Settings.LastStartingHour);
        Assert.Equal(15, _host.Data.Settings.StartingMinute);
    }

    [Fact]
    public async Task SwitchingProfilesSwapsTheWholeWorkingSet()
    {
        await ImportAsync(SimpleWorkbook());
        int imported = _host.Data.ActiveProfileId;

        // CreateProfile makes the new profile the active one.
        _host.Data.CreateProfile("Empty");
        Assert.Empty(_host.Data.Data.Classes);

        _host.Data.SwitchProfile(imported);
        Assert.Single(_host.Data.Data.Classes);
    }

    [Fact]
    public async Task SwitchingToAProfileTheServiceHasNotSeenIsIgnored()
    {
        // The service switches only between the profiles it has listed; an id created behind its
        // back (straight through the repository) leaves the active dataset alone rather than
        // loading something the UI never offered.
        await ImportAsync(SimpleWorkbook());
        var unknown = _host.Repository.CreateProfile("Created behind the service");

        _host.Data.SwitchProfile(unknown.Id);

        Assert.NotEqual(unknown.Id, _host.Data.ActiveProfileId);
        Assert.Single(_host.Data.Data.Classes);
    }
}
