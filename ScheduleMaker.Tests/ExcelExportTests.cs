using OfficeOpenXml;
using OfficeOpenXml.Style;
using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// Both Excel writers — the legacy 3-part format (<see cref="ScheduleExporter"/>) and "Orar Unirea"
/// (<see cref="UnireaScheduleExporter"/>): what a timetable cell reads, and that **every** value of
/// every sheet sits in the middle of its cell. The timetables are built by hand, so no engine runs.
/// </summary>
public class ExcelExportTests : IDisposable
{
    private const int FirstLessonRow = 5;   // title, shift line, blank, header row 4
    private const int MondayColumn = 2;     // column 1 is the hour range

    private readonly SchoolSettings _previousSettings = RuntimeSchoolSettings.Current;
    private readonly List<string> _files = new();

    public ExcelExportTests()
    {
        // Both exporters read the statics at construction, so the test states the day it assumes.
        // The language is deliberately left at its default — that default is Romanian, because these
        // sheets are printed for a Romanian school.
        RuntimeSchoolSettings.Current = new SchoolSettings
        {
            StartingHour = 7,
            LastStartingHour = 18,
        };
    }

    public void Dispose()
    {
        RuntimeSchoolSettings.Current = _previousSettings;
        foreach (var path in _files.Where(File.Exists))
        {
            File.Delete(path);
        }
    }

    private string NewFile()
    {
        string path = TempWorkbook.NewPath();
        _files.Add(path);
        return path;
    }

    private static ExcelPackage Open(string path)
    {
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
        return new ExcelPackage(new FileInfo(path));
    }

    /// <summary>One Monday first-period lesson for class 9A in the given room.</summary>
    private static (Schedule Schedule, List<Class> Classes) OneLesson(string classroom)
    {
        var classEntity = Domain.Class(1, "9A");
        var assignment = Domain.Assignment(
            1, classEntity, Domain.Subject(1, "MAT"), Domain.Teacher(1, "POP ANA"));
        var schedule = new Schedule
        {
            TimeSlots = { Domain.Slot(1, assignment, DayOfWeek.Monday, 0, classroom) },
            RequiredClassSubjects = { assignment },
        };

        return (schedule, new List<Class> { classEntity });
    }

    /// <summary>
    /// A morning and an afternoon class sharing room 15, a lesson each, and a printed block — enough
    /// to reach every row kind both writers have: titles, headers, lessons, blocked cells, the
    /// overview's statistics numbers and the teachers sheet.
    /// </summary>
    private static (Schedule Schedule, List<Class> Classes) TwoClasses()
    {
        var teacher = Domain.Teacher(1, "POP ANA");
        var morning = Domain.Class(1, "5A");
        var afternoon = Domain.Class(2, "9A", morningShift: false);
        var first = Domain.Assignment(1, morning, Domain.Subject(1, "MAT"), teacher);
        var second = Domain.Assignment(2, afternoon, Domain.Subject(2, "ROM"), teacher);

        morning.BlockedSlots.Add(new ClassBlockedSlot
        {
            Day = DayOfWeek.Tuesday,
            Period = 1,
            Reason = "Consiliu",
            Display = BlockedHourDisplay.Show,
        });

        var schedule = new Schedule
        {
            TimeSlots =
            {
                Domain.Slot(1, first, DayOfWeek.Monday, 0, "15"),
                Domain.Slot(2, second, DayOfWeek.Monday, 1, "15"),
            },
            RequiredClassSubjects = { first, second },
        };

        return (schedule, new List<Class> { morning, afternoon });
    }

    /// <summary>Every written value of every sheet, with where it sits in its cell.</summary>
    private static void AssertEveryValueIsCentred(ExcelPackage package)
    {
        int checkedCells = 0;

        foreach (var sheet in package.Workbook.Worksheets)
        {
            if (sheet.Dimension is null)
            {
                continue;
            }

            for (int row = sheet.Dimension.Start.Row; row <= sheet.Dimension.End.Row; row++)
            {
                for (int column = sheet.Dimension.Start.Column; column <= sheet.Dimension.End.Column; column++)
                {
                    var cell = sheet.Cells[row, column];
                    if (cell.Value is null)
                    {
                        continue;
                    }

                    checkedCells++;
                    Assert.Equal(
                        ExcelHorizontalAlignment.Center,
                        cell.Style.HorizontalAlignment);
                    Assert.Equal(
                        ExcelVerticalAlignment.Center,
                        cell.Style.VerticalAlignment);
                }
            }
        }

        Assert.True(checkedCells > 0, "the workbook had no values to check");
    }

    // ---- Legacy format: the class-sheet cell ----------------------------------------------------

    [Fact]
    public void AClassCellLeadsWithTheRoom()
    {
        // The room used to trail after the teacher name, where it read as an afterthought.
        var (schedule, classes) = OneLesson("12");
        string path = NewFile();
        new ScheduleExporter().ExportToExcel(schedule, classes, path);

        using var package = Open(path);
        Assert.Equal(
            "Sala: 12\nMAT\nPOP ANA",
            package.Workbook.Worksheets["Clasa 9A"].Cells[FirstLessonRow, MondayColumn].GetValue<string>());
    }

    [Fact]
    public void ALessonWithNoRoomStartsAtItsSubject()
    {
        var (schedule, classes) = OneLesson(string.Empty);
        string path = NewFile();
        new ScheduleExporter().ExportToExcel(schedule, classes, path);

        using var package = Open(path);
        Assert.Equal(
            "MAT\nPOP ANA",
            package.Workbook.Worksheets["Clasa 9A"].Cells[FirstLessonRow, MondayColumn].GetValue<string>());
    }

    // ---- The sheets are labelled in Romanian ---------------------------------------------------

    [Fact]
    public void TheSheetsAreLabelledInRomanianWithNoLanguageAsked()
    {
        // Nothing here asks for a language: `new SchoolSettings()` is already Romanian, so a profile
        // with no opinion prints "Ora" and "Luni" rather than "Hour" and "Monday".
        var (schedule, classes) = OneLesson("12");
        string path = NewFile();
        new ScheduleExporter().ExportToExcel(schedule, classes, path);

        using var package = Open(path);
        var sheet = package.Workbook.Worksheets["Clasa 9A"];

        Assert.Equal("Ora", sheet.Cells[4, 1].GetValue<string>());
        // Capitalised: Romanian culture spells the day "luni", which reads as a typo in a header.
        Assert.Equal("Luni", sheet.Cells[4, MondayColumn].GetValue<string>());
        Assert.Equal("Vineri", sheet.Cells[4, 6].GetValue<string>());
        Assert.Contains("Prezentare", package.Workbook.Worksheets.Select(worksheet => worksheet.Name));
    }

    [Fact]
    public void TheUnireaDayTitleIsRomanianToo()
    {
        var (schedule, classes) = TwoClasses();
        string path = NewFile();
        new UnireaScheduleExporter().ExportToExcel(schedule, classes, path);

        using var package = Open(path);
        // The layout upper-cases its own day title; the sheet names were always fixed Romanian.
        Assert.Equal("LUNI", package.Workbook.Worksheets["Elevi_Luni"].Cells[1, 1].GetValue<string>());
    }

    [Fact]
    public void AnExplicitEnglishTagStillExportsInEnglish()
    {
        // Romanian is the default, not a hard-coding: an `en-*` tag still switches every label.
        RuntimeSchoolSettings.Current = new SchoolSettings
        {
            StartingHour = 7,
            LastStartingHour = 18,
            Language = "en-US",
        };

        var (schedule, classes) = OneLesson("12");
        string path = NewFile();
        new ScheduleExporter().ExportToExcel(schedule, classes, path);

        using var package = Open(path);
        var sheet = package.Workbook.Worksheets["Class 9A"];

        Assert.Equal("Monday", sheet.Cells[4, MondayColumn].GetValue<string>());
        Assert.Equal(
            "Room: 12\nMAT\nPOP ANA",
            sheet.Cells[FirstLessonRow, MondayColumn].GetValue<string>());
    }

    // ---- Both formats: everything sits in the middle of its cell -------------------------------

    [Fact]
    public void EveryValueOfTheLegacyWorkbookIsCentred()
    {
        // Includes the overview's statistics — numbers, which Excel would right-align by default.
        var (schedule, classes) = TwoClasses();
        string path = NewFile();
        new ScheduleExporter().ExportToExcel(schedule, classes, path);

        using var package = Open(path);
        AssertEveryValueIsCentred(package);
    }

    [Fact]
    public void EveryValueOfTheUnireaWorkbookIsCentred()
    {
        // Includes the teacher sheets' row numbers and the notes under the grid.
        var (schedule, classes) = TwoClasses();
        string path = NewFile();
        new UnireaScheduleExporter().ExportToExcel(schedule, classes, path);

        using var package = Open(path);
        AssertEveryValueIsCentred(package);
    }

    [Fact]
    public void TheUnireaWorkbookTheWebAppStreamsIsTheSameWorkbook()
    {
        // The download endpoint hands the browser these bytes instead of writing a file, and it
        // passes the settings in rather than through the statics — so it must produce the same ten
        // styled sheets ExportToExcel writes.
        var (schedule, classes) = TwoClasses();
        byte[] workbook = new UnireaScheduleExporter(RuntimeSchoolSettings.Current)
            .BuildWorkbook(schedule, classes);

        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
        using var stream = new MemoryStream(workbook);
        using var package = new ExcelPackage(stream);

        Assert.Equal(10, package.Workbook.Worksheets.Count);
        AssertEveryValueIsCentred(package);
    }
}
