using OfficeOpenXml;

namespace ScheduleMaker.Tests;

/// <summary>
/// Writes throwaway .xlsx files for the tests that need a real workbook on disk (the reader, the
/// OrarFix pin reader, and the web app's upload path, all of which take a path or a stream).
/// </summary>
internal static class TempWorkbook
{
    public static string NewPath(string extension = ".xlsx") =>
        Path.Combine(Path.GetTempPath(), $"schedulemaker-tests-{Guid.NewGuid():N}{extension}");

    public static void Write(string path, Action<ExcelPackage> fill)
    {
        // EPPlus 5.8.14 throws on first use without this — every entry point has to declare it.
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

        using var package = new ExcelPackage();
        fill(package);
        package.SaveAs(new FileInfo(path));
    }

    /// <summary>A minimal but valid <c>Date_Reale.xlsx</c>-shaped workbook.</summary>
    public static void WriteSummary(
        string path,
        (string Class, string Subject, string Rooms)[] classRows,
        (string Teacher, string Class, string Subject, int Hours)[] teacherRows)
    {
        Write(path, package =>
        {
            var classes = package.Workbook.Worksheets.Add(Workbooks.ClassesSheetName);
            classes.Cells["A4"].Value = "Clasa";
            classes.Cells["B4"].Value = "Materie";
            classes.Cells["C4"].Value = "Sali";
            for (int index = 0; index < classRows.Length; index++)
            {
                int row = 5 + index;
                classes.Cells[row, 1].Value = classRows[index].Class;
                classes.Cells[row, 2].Value = classRows[index].Subject;
                classes.Cells[row, 3].Value = classRows[index].Rooms;
            }

            var teachers = package.Workbook.Worksheets.Add(Workbooks.TeachersSheetName);
            teachers.Cells["A4"].Value = "Profesor";
            teachers.Cells["B4"].Value = "Clasa";
            teachers.Cells["C4"].Value = "Materie";
            teachers.Cells["D4"].Value = "Ore_pe_saptamana";
            for (int index = 0; index < teacherRows.Length; index++)
            {
                int row = 5 + index;
                teachers.Cells[row, 1].Value = teacherRows[index].Teacher;
                teachers.Cells[row, 2].Value = teacherRows[index].Class;
                teachers.Cells[row, 3].Value = teacherRows[index].Subject;
                teachers.Cells[row, 4].Value = teacherRows[index].Hours;
            }
        });
    }

    /// <summary>
    /// An OrarFix day sheet: teachers down column A, clock hours across row 1, a filled cell naming
    /// the class (optionally <c>Class:SUBJECT</c>) that teacher takes at that hour.
    /// </summary>
    public static void WriteOrarFix(
        string path,
        string sheetName,
        int[] clockHours,
        params (string Teacher, string?[] Cells)[] rows)
    {
        Write(path, package =>
        {
            var sheet = package.Workbook.Worksheets.Add(sheetName);
            sheet.Cells["A1"].Value = "Profesor";
            for (int index = 0; index < clockHours.Length; index++)
            {
                sheet.Cells[1, 2 + index].Value = $"{clockHours[index]}:00";
            }

            for (int rowIndex = 0; rowIndex < rows.Length; rowIndex++)
            {
                int row = 2 + rowIndex;
                sheet.Cells[row, 1].Value = rows[rowIndex].Teacher;
                var cells = rows[rowIndex].Cells;
                for (int index = 0; index < cells.Length; index++)
                {
                    if (!string.IsNullOrWhiteSpace(cells[index]))
                    {
                        sheet.Cells[row, 2 + index].Value = cells[index];
                    }
                }
            }
        });
    }
}
