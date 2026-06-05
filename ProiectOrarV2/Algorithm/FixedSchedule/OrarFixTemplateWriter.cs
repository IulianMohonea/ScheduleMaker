using OfficeOpenXml;
using OfficeOpenXml.Style;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.FixedSchedule
{
    /// <summary>
    /// Writes an EMPTY OrarFix.xlsx the user can fill in by hand: one worksheet per
    /// weekday, one row per teacher, clock-hour columns spanning the shared room timeline.
    /// The user types a class name into a cell to pin "this teacher teaches this class at
    /// this hour on this day"; the solver then treats it as immutable. Empty cells are
    /// left for the solver to decide.
    /// </summary>
    public class OrarFixTemplateWriter
    {
        public string Write(IReadOnlyList<Teacher> teachers, SchoolSettings settings, string filePath)
        {
            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

            int firstClockHour = settings.StartingHourMorning;
            int lastClockHourExclusive = settings.StartingHourMorning + settings.RoomDayLengthPeriods;

            string fullPath = Path.GetFullPath(filePath);
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using (var package = new ExcelPackage())
            {
                foreach (var (_, sheetName) in OrarFixLayout.Days)
                {
                    var worksheet = package.Workbook.Worksheets.Add(sheetName);

                    worksheet.Cells[OrarFixLayout.HeaderRow, OrarFixLayout.TeacherColumn].Value =
                        OrarFixLayout.TeacherColumnHeader;

                    int column = OrarFixLayout.FirstHourColumn;
                    for (int clockHour = firstClockHour; clockHour < lastClockHourExclusive; clockHour++)
                    {
                        worksheet.Cells[OrarFixLayout.HeaderRow, column].Value = OrarFixLayout.FormatClockHour(clockHour);
                        column++;
                    }

                    worksheet.Cells[OrarFixLayout.HeaderRow, 1, OrarFixLayout.HeaderRow, column - 1].Style.Font.Bold = true;

                    int row = OrarFixLayout.HeaderRow + 1;
                    foreach (var teacher in teachers)
                    {
                        worksheet.Cells[row, OrarFixLayout.TeacherColumn].Value = teacher.Name;
                        row++;
                    }

                    worksheet.Cells[OrarFixLayout.HeaderRow + 1, OrarFixLayout.TeacherColumn,
                        Math.Max(OrarFixLayout.HeaderRow + 1, row - 1), OrarFixLayout.TeacherColumn].Style.Font.Bold = true;

                    worksheet.View.FreezePanes(OrarFixLayout.HeaderRow + 1, OrarFixLayout.FirstHourColumn);
                    worksheet.Column(OrarFixLayout.TeacherColumn).Width = 28;
                }

                package.SaveAs(new FileInfo(fullPath));
            }

            return fullPath;
        }
    }
}
