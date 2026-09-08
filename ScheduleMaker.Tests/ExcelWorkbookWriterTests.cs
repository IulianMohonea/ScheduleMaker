using OfficeOpenXml;
using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Import;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// <see cref="ExcelScheduleDataWorkbookWriter"/> — the catalog written back out as an input workbook.
/// What matters is the round trip: what the importer read, written and read again, is the same
/// model with the same warnings. The schema is asserted through the importer's own constants, so a
/// change to either side shows up here. No engine runs.
/// </summary>
public class ExcelWorkbookWriterTests : IDisposable
{
    // The shift rule the importer derives from; explicit so the test does not depend on the statics.
    private static readonly SchoolSettings Settings = new();

    private readonly List<string> _files = new();

    public void Dispose()
    {
        foreach (var path in _files.Where(File.Exists))
        {
            File.Delete(path);
        }
    }

    // --- Helpers -----------------------------------------------------------------------------

    private static ExcelScheduleDataImportResult Import(ExcelWorkbookSnapshot workbook) =>
        new ExcelScheduleDataImporter(Settings).Import(workbook);

    private string Save(byte[] workbook)
    {
        string path = TempWorkbook.NewPath();
        _files.Add(path);
        File.WriteAllBytes(path, workbook);
        return path;
    }

    private ExcelScheduleDataImportResult WriteAndReadBack(IEnumerable<ClassSubject> assignments) =>
        Import(new ExcelScheduleDataReader().ReadWorkbook(Save(new ExcelScheduleDataWorkbookWriter().Build(assignments))));

    private static ExcelPackage Open(string path)
    {
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
        return new ExcelPackage(new FileInfo(path));
    }

    /// <summary>
    /// A workbook exercising everything the schema can carry: several teachers, classes across the
    /// two shifts, a multi-room pair (<c>"14, 16"</c>), two teachers on one code, a pair whose
    /// <c>Sali</c> cell is blank, and a taught pair the class summary never mentions (a warning).
    /// </summary>
    private static ExcelWorkbookSnapshot RichWorkbook() => Workbooks.Of(
        Workbooks.ClassesSheet(
            ("9A", "MAT", "12"),
            ("9A", "FR/GER", "14, 16"),
            ("9A", "EDF", ""),
            ("10B", "MAT", "12"),
            ("10B", "GER", "41"),
            ("5A", "ROM", "3")),
        Workbooks.TeachersSheet(
            ("POP ANA", "9A", "MAT", 4),
            ("POP ANA", "10B", "MAT", 4),
            ("ION DAN", "9A", "FR/GER", 2),
            ("RUSU MARIA", "9A", "FR/GER", 2),
            ("ION DAN", "10B", "GER", 2),
            ("VOICU ȘTEFAN", "9A", "EDF", 2),
            ("MUNTEANU IOANA", "5A", "ROM", 5),
            ("MUNTEANU IOANA", "5A", "BIO", 1)));

    private static IEnumerable<(int, string, bool, string, int?)> ClassShape(ExcelScheduleDataImportResult result) =>
        result.Classes.Select(c => (c.Id, c.Name, c.IsMorningShift, c.Profile, c.MaxHoursPerDay));

    private static IEnumerable<(int, string, int?, int, bool)> SubjectShape(ExcelScheduleDataImportResult result) =>
        result.Subjects.Select(s => (s.Id, s.Name, s.MaxHoursPerDay, s.MinConsecutiveHours, s.PreferDistributedSchedule));

    private static IEnumerable<(int, string)> TeacherShape(ExcelScheduleDataImportResult result) =>
        result.Teachers.Select(t => (t.Id, t.Name));

    private static IEnumerable<(int, string, string, string, int, string?)> AssignmentShape(ExcelScheduleDataImportResult result) =>
        result.ClassSubjects.Select(cs =>
            (cs.Id, cs.Teacher.Name, cs.Class.Name, cs.Subject.Name, cs.NumberOfHoursPerWeek, cs.PreferredClassroom));

    // --- Round trip ----------------------------------------------------------------------------

    [Fact]
    public void RoundTrip_ImportWriteImport_GivesTheSameModelAndTheSameWarnings()
    {
        var original = Import(RichWorkbook());
        Assert.NotEmpty(original.Warnings);   // the BIO pair has no class-summary row

        var again = WriteAndReadBack(original.ClassSubjects);

        Assert.Equal(ClassShape(original), ClassShape(again));
        Assert.Equal(SubjectShape(original), SubjectShape(again));
        Assert.Equal(TeacherShape(original), TeacherShape(again));
        Assert.Equal(AssignmentShape(original), AssignmentShape(again));
        Assert.Equal(original.Warnings, again.Warnings);
    }

    [Fact]
    public void RoundTrip_ThroughGetData_UsesTheWholeCatalog()
    {
        // The web endpoint hands the writer a GetData, so cover that overload through the real
        // reader → importer entry point rather than a hand-built graph.
        string source = TempWorkbook.NewPath();
        _files.Add(source);
        TempWorkbook.WriteSummary(
            source,
            new[] { ("9A", "MAT", "12"), ("9A", "FR", "14, 16") },
            new[] { ("POP ANA", "9A", "MAT", 4), ("ION DAN", "9A", "FR", 2) });
        var data = new GetData(source, Settings);

        var again = new GetData(Save(new ExcelScheduleDataWorkbookWriter().Build(data)), Settings);

        Assert.Equal(data.Classes.Select(c => (c.Name, c.IsMorningShift)), again.Classes.Select(c => (c.Name, c.IsMorningShift)));
        Assert.Equal(data.Subjects.Select(s => s.Name), again.Subjects.Select(s => s.Name));
        Assert.Equal(data.Teachers.Select(t => t.Name), again.Teachers.Select(t => t.Name));
        Assert.Equal(
            data.ClassSubjects.Select(cs => (cs.Teacher.Name, cs.Class.Name, cs.Subject.Name, cs.NumberOfHoursPerWeek, cs.PreferredClassroom)),
            again.ClassSubjects.Select(cs => (cs.Teacher.Name, cs.Class.Name, cs.Subject.Name, cs.NumberOfHoursPerWeek, cs.PreferredClassroom)));
        Assert.Empty(again.ImportWarnings);
    }

    [Fact]
    public void RoundTrip_LegacyFourColumnInput_ComesBackInTheModernLayoutWithTheSameModel()
    {
        var original = Import(Workbooks.Of(
            Workbooks.LegacyClassesSheet(("9A", "MAT", 4, "12"), ("9A", "FR", 2, "14, 16")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4), ("ION DAN", "9A", "FR", 2))));

        string path = Save(new ExcelScheduleDataWorkbookWriter().Build(original.ClassSubjects));
        var again = Import(new ExcelScheduleDataReader().ReadWorkbook(path));

        Assert.Equal(AssignmentShape(original), AssignmentShape(again));
        using var package = Open(path);
        var classes = package.Workbook.Worksheets[ExcelScheduleDataSchema.ClassesSheetName];
        // Three columns: the hours column the old layout carried is not written back.
        Assert.Equal(3, classes.Dimension.End.Column);
    }

    [Fact]
    public void RoundTrip_MultiRoomPair_SurvivesVerbatim()
    {
        var original = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "FR", "14, 16")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "FR", 2), ("ION DAN", "9A", "FR", 2))));

        string path = Save(new ExcelScheduleDataWorkbookWriter().Build(original.ClassSubjects));
        var again = Import(new ExcelScheduleDataReader().ReadWorkbook(path));

        Assert.All(again.ClassSubjects, cs => Assert.Equal("14, 16", cs.PreferredClassroom));
        using var package = Open(path);
        var classes = package.Workbook.Worksheets[ExcelScheduleDataSchema.ClassesSheetName];
        // One class-sheet row for the pair, however many teachers hold it; the room list as one cell.
        Assert.Equal(ExcelScheduleDataSchema.FirstDataRow, classes.Dimension.End.Row);
        Assert.Equal("14, 16", classes.Cells[ExcelScheduleDataSchema.FirstDataRow, ExcelScheduleDataSchema.ClassesSheetRoomsColumn].Text);
    }

    // --- Schema ------------------------------------------------------------------------------

    [Fact]
    public void Build_WritesBothSheets_WithTheHeadersInRowFourAndDataFromRowFive()
    {
        var original = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "MAT", "12")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4))));

        using var package = Open(Save(new ExcelScheduleDataWorkbookWriter().Build(original.ClassSubjects)));

        Assert.Equal(
            new[] { ExcelScheduleDataSchema.ClassesSheetName, ExcelScheduleDataSchema.TeachersSheetName },
            package.Workbook.Worksheets.Select(sheet => sheet.Name));
        Assert.Equal("Clase - rezumat", ExcelScheduleDataSchema.ClassesSheetName);
        Assert.Equal("Profesori - rezumat", ExcelScheduleDataSchema.TeachersSheetName);

        var classes = package.Workbook.Worksheets[ExcelScheduleDataSchema.ClassesSheetName];
        Assert.Equal(new[] { "Clasa", "Materie", "Sali" }, RowText(classes, 4, 3));
        Assert.Equal(new[] { "9A", "MAT", "12" }, RowText(classes, 5, 3));
        Assert.True(classes.Cells[4, 1].Style.Font.Bold);

        var teachers = package.Workbook.Worksheets[ExcelScheduleDataSchema.TeachersSheetName];
        Assert.Equal(new[] { "Profesor", "Clasa", "Materie", "Ore_pe_saptamana" }, RowText(teachers, 4, 4));
        Assert.Equal(new[] { "POP ANA", "9A", "MAT", "4" }, RowText(teachers, 5, 4));
        Assert.True(teachers.Cells[4, 1].Style.Font.Bold);

        // Rows 2–3 stay empty; row 1 carries only a description the importer never reads.
        Assert.All(new[] { classes, teachers }, sheet =>
        {
            Assert.Equal(string.Empty, sheet.Cells[2, 1].Text);
            Assert.Equal(string.Empty, sheet.Cells[3, 1].Text);
            Assert.Equal(string.Empty, sheet.Cells[1, 2].Text);
        });
    }

    [Fact]
    public void Build_RoomsColumnIsFoundByTheImporterThroughItsHeader()
    {
        // The importer locates Sali by header text; the writer uses the same constant, so the header
        // it writes is the one the importer looks for — put in the position the importer defaults to.
        var original = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "MAT", "12")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4))));

        using var package = Open(Save(new ExcelScheduleDataWorkbookWriter().Build(original.ClassSubjects)));
        var classes = package.Workbook.Worksheets[ExcelScheduleDataSchema.ClassesSheetName];

        var header = classes.Cells[ExcelScheduleDataSchema.HeaderRow, ExcelScheduleDataSchema.ClassesSheetRoomsColumn];
        Assert.Equal(ExcelScheduleDataSchema.RoomsHeaderLabel, header.Text);
        Assert.Equal("Sali", header.Text);
    }

    [Fact]
    public void Build_OrdersTeacherRowsByTeacherThenClassGradeThenSubject()
    {
        // Scrambled on purpose: the importer's own order (class, subject, teacher) is not the one a
        // person reads a teacher's load in.
        var original = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("10A", "MAT", "1"), ("9A", "MAT", "1"), ("9A", "FIZ", "1"), ("5A", "MAT", "1")),
            Workbooks.TeachersSheet(
                ("POP ANA", "10A", "MAT", 4),
                ("ION DAN", "9A", "FIZ", 2),
                ("POP ANA", "9A", "MAT", 4),
                ("POP ANA", "9A", "FIZ", 1),
                ("POP ANA", "5A", "MAT", 4))));

        using var package = Open(Save(new ExcelScheduleDataWorkbookWriter().Build(original.ClassSubjects)));
        var teachers = package.Workbook.Worksheets[ExcelScheduleDataSchema.TeachersSheetName];

        var rows = Enumerable.Range(5, 5).Select(row => string.Join("|", RowText(teachers, row, 3))).ToList();
        Assert.Equal(
            new[] { "ION DAN|9A|FIZ", "POP ANA|5A|MAT", "POP ANA|9A|FIZ", "POP ANA|9A|MAT", "POP ANA|10A|MAT" },
            rows);
    }

    // --- Rooms -------------------------------------------------------------------------------

    [Fact]
    public void Build_PairWithNoRoom_IsLeftOffTheClassSheet_SoTheImportWarnsAgain()
    {
        // null (no class-summary row at import, or added on the Teachers page with no room) → no row;
        // "" (a class-summary row with a blank Sali cell) → a row with a blank cell. The importer
        // tells the two apart, so the writer keeps them apart.
        var original = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "MAT", "12"), ("9A", "EDF", "")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4), ("ION DAN", "9A", "EDF", 2), ("ION DAN", "9A", "BIO", 1))));
        Assert.Null(original.ClassSubjects.Single(cs => cs.Subject.Name == "BIO").PreferredClassroom);
        Assert.Equal(string.Empty, original.ClassSubjects.Single(cs => cs.Subject.Name == "EDF").PreferredClassroom);

        string path = Save(new ExcelScheduleDataWorkbookWriter().Build(original.ClassSubjects));

        using (var package = Open(path))
        {
            var classes = package.Workbook.Worksheets[ExcelScheduleDataSchema.ClassesSheetName];
            var pairs = Enumerable.Range(5, classes.Dimension.End.Row - 4)
                .Select(row => (Subject: classes.Cells[row, 2].Text, Rooms: classes.Cells[row, 3].Text))
                .ToList();
            Assert.Equal(new[] { ("EDF", ""), ("MAT", "12") }, pairs);
        }

        var again = Import(new ExcelScheduleDataReader().ReadWorkbook(path));
        Assert.Null(again.ClassSubjects.Single(cs => cs.Subject.Name == "BIO").PreferredClassroom);
        Assert.Equal(string.Empty, again.ClassSubjects.Single(cs => cs.Subject.Name == "EDF").PreferredClassroom);
        Assert.Equal(
            "9A - BIO: taught but missing from the class summary, so it has no room.",
            Assert.Single(again.Warnings));
    }

    [Fact]
    public void Build_AssignmentsOfOnePairThatDisagreeOnRooms_WriteTheUnion()
    {
        // Only the web UI can produce this (rooms are per assignment there, per pair in the
        // workbook). The sheet has one cell for the pair, so it carries every room either names.
        var classEntity = Domain.Class(1, "9A");
        var subject = Domain.Subject(1, "FR");
        var one = Domain.Assignment(1, classEntity, subject, Domain.Teacher(1, "POP ANA"), 2, preferredClassroom: "14");
        var two = Domain.Assignment(2, classEntity, subject, Domain.Teacher(2, "ION DAN"), 2, preferredClassroom: "14, 16");

        var again = WriteAndReadBack(new[] { one, two });

        Assert.All(again.ClassSubjects, cs => Assert.Equal("14, 16", cs.PreferredClassroom));
    }

    // --- What is not carried ------------------------------------------------------------------

    [Fact]
    public void Build_EmptyCatalog_IsAHeadersOnlyTemplate_ThatImportsToNothing()
    {
        string path = Save(new ExcelScheduleDataWorkbookWriter().Build(Enumerable.Empty<ClassSubject>()));

        using (var package = Open(path))
        {
            var classes = package.Workbook.Worksheets[ExcelScheduleDataSchema.ClassesSheetName];
            var teachers = package.Workbook.Worksheets[ExcelScheduleDataSchema.TeachersSheetName];
            Assert.Equal(new[] { "Clasa", "Materie", "Sali" }, RowText(classes, 4, 3));
            Assert.Equal(new[] { "Profesor", "Clasa", "Materie", "Ore_pe_saptamana" }, RowText(teachers, 4, 4));
            Assert.Equal(4, classes.Dimension.End.Row);
            Assert.Equal(4, teachers.Dimension.End.Row);
        }

        var result = Import(new ExcelScheduleDataReader().ReadWorkbook(path));
        Assert.Empty(result.Classes);
        Assert.Empty(result.Subjects);
        Assert.Empty(result.Teachers);
        Assert.Empty(result.ClassSubjects);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Build_EntitiesWithoutAnAssignment_AreNotCarried()
    {
        // A class the summary declares but nobody teaches exists in the model with no assignments;
        // the workbook derives classes from assignment rows, so it has nowhere to put such a class —
        // and the "declared but untaught" warning goes with it.
        var original = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "MAT", "12"), ("9B", "MAT", "13")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4))));
        Assert.Equal(new[] { "9A", "9B" }, original.Classes.Select(c => c.Name));
        Assert.Single(original.Warnings);

        var again = WriteAndReadBack(original.ClassSubjects);

        Assert.Equal(new[] { "9A" }, again.Classes.Select(c => c.Name));
        Assert.Empty(again.Warnings);
    }

    // --- File name -----------------------------------------------------------------------------

    [Theory]
    [InlineData("Date_Reale_v2", "Date_Reale_v2.xlsx")]
    [InlineData("Liceul Unirea 2025/2026", "Liceul-Unirea-2025-2026.xlsx")]
    [InlineData("  ---  ", "Date.xlsx")]
    [InlineData("", "Date.xlsx")]
    [InlineData(null, "Date.xlsx")]
    public void SuggestedFileName_IsTheProfileNameMadeSafe(string? profileName, string expected)
    {
        Assert.Equal(expected, ExcelScheduleDataWorkbookWriter.SuggestedFileName(profileName));
    }

    private static string[] RowText(ExcelWorksheet sheet, int row, int columns) =>
        Enumerable.Range(1, columns).Select(column => sheet.Cells[row, column].Text).ToArray();
}
