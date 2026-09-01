using OfficeOpenXml;
using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Import;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// <see cref="ExcelScheduleDataReader"/> — the format-agnostic half of the import: a real .xlsx in,
/// non-blank trimmed cells out, no schema knowledge. Also covers the <see cref="GetData"/> entry
/// point that the console and the web app both call.
/// </summary>
public class ExcelReaderTests : IDisposable
{
    private readonly string _workbookPath =
        Path.Combine(Path.GetTempPath(), $"schedulemaker-tests-{Guid.NewGuid():N}.xlsx");

    public void Dispose()
    {
        if (File.Exists(_workbookPath))
        {
            File.Delete(_workbookPath);
        }
    }

    [Fact]
    public void ReadWorkbook_RecordsOnlyNonBlankCells_Trimmed()
    {
        WriteWorkbook(sheet =>
        {
            sheet.Cells["A1"].Value = "  padded  ";
            sheet.Cells["B1"].Value = "   ";       // whitespace only
            sheet.Cells["C1"].Value = "kept";
            sheet.Cells["A3"].Value = 42;          // numbers arrive as their displayed text
        });

        var sheetSnapshot = Assert.Single(new ExcelScheduleDataReader().ReadWorkbook(_workbookPath).Worksheets);

        Assert.Equal(new[] { "padded", "kept", "42" }, sheetSnapshot.Cells.Select(cell => cell.Text));
        Assert.DoesNotContain(sheetSnapshot.Cells, cell => cell.Column == 2);
    }

    [Fact]
    public void ReadWorkbook_KeepsAddressesAndTheUsedRange()
    {
        WriteWorkbook(sheet =>
        {
            sheet.Cells["B2"].Value = "first";
            sheet.Cells["D5"].Value = "last";
        });

        var sheetSnapshot = Assert.Single(new ExcelScheduleDataReader().ReadWorkbook(_workbookPath).Worksheets);

        Assert.Equal(2, sheetSnapshot.StartRow);
        Assert.Equal(2, sheetSnapshot.StartColumn);
        Assert.Equal(5, sheetSnapshot.EndRow);
        Assert.Equal(4, sheetSnapshot.EndColumn);
        Assert.Equal("B2", sheetSnapshot.Cells.First().Address);
        Assert.Equal("D5", sheetSnapshot.Cells.Last().Address);
        Assert.Equal(new[] { "first" }, sheetSnapshot.GetRow(2).Select(cell => cell.Text));
    }

    [Fact]
    public void ReadWorkbook_EmptySheetProducesAnEmptySnapshot()
    {
        WriteWorkbook(_ => { });

        var sheetSnapshot = Assert.Single(new ExcelScheduleDataReader().ReadWorkbook(_workbookPath).Worksheets);

        Assert.Empty(sheetSnapshot.Cells);
    }

    [Fact]
    public void ReadWorkbook_MissingFileThrowsFileNotFound()
    {
        var reader = new ExcelScheduleDataReader();

        Assert.Throws<FileNotFoundException>(() => reader.ReadWorkbook(_workbookPath));
    }

    [Fact]
    public void ReadWorkbook_BlankPathThrowsArgumentException()
    {
        var reader = new ExcelScheduleDataReader();

        Assert.Throws<ArgumentException>(() => reader.ReadWorkbook("  "));
    }

    [Fact]
    public void GetData_ReadsAnExcelFileIntoTheModel()
    {
        WriteSummaryWorkbook();

        var data = new GetData(_workbookPath);

        Assert.Equal(new[] { "9A" }, data.Classes.Select(item => item.Name));
        Assert.Equal(new[] { "POP ANA" }, data.Teachers.Select(item => item.Name));
        Assert.Equal(4, Assert.Single(data.ClassSubjects).NumberOfHoursPerWeek);
        Assert.NotNull(data.SourceWorkbook);
        Assert.Empty(data.ImportWarnings);
    }

    [Fact]
    public void GetData_RejectsNonExcelInput()
    {
        string csvPath = Path.ChangeExtension(_workbookPath, ".csv");
        File.WriteAllText(csvPath, "not a workbook");

        try
        {
            Assert.Throws<NotSupportedException>(() => new GetData(csvPath));
        }
        finally
        {
            File.Delete(csvPath);
        }
    }

    private void WriteWorkbook(Action<ExcelWorksheet> fill)
    {
        // Every EPPlus entry point has to declare the noncommercial licence (EPPlus is pinned at
        // 5.8.14, the last Polyform version) — including this one.
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

        using var package = new ExcelPackage();
        fill(package.Workbook.Worksheets.Add("Sheet1"));
        package.SaveAs(new FileInfo(_workbookPath));
    }

    private void WriteSummaryWorkbook()
    {
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

        using var package = new ExcelPackage();

        var classes = package.Workbook.Worksheets.Add(Workbooks.ClassesSheetName);
        classes.Cells["A4"].Value = "Clasa";
        classes.Cells["B4"].Value = "Materie";
        classes.Cells["C4"].Value = "Sali";
        classes.Cells["A5"].Value = "9A";
        classes.Cells["B5"].Value = "MAT";
        classes.Cells["C5"].Value = "12";

        var teachers = package.Workbook.Worksheets.Add(Workbooks.TeachersSheetName);
        teachers.Cells["A4"].Value = "Profesor";
        teachers.Cells["B4"].Value = "Clasa";
        teachers.Cells["C4"].Value = "Materie";
        teachers.Cells["D4"].Value = "Ore_pe_saptamana";
        teachers.Cells["A5"].Value = "POP ANA";
        teachers.Cells["B5"].Value = "9A";
        teachers.Cells["C5"].Value = "MAT";
        teachers.Cells["D5"].Value = 4;

        package.SaveAs(new FileInfo(_workbookPath));
    }
}
