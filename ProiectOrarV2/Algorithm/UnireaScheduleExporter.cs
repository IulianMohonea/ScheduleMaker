using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OfficeOpenXml;
using OfficeOpenXml.Style;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Exports a schedule in the "Orar Unirea" layout: one worksheet per weekday for the
    /// class timetables and one worksheet per weekday for the teacher timetables, mirroring
    /// the printed Unirea schedules.
    ///
    /// The layout itself — which room owns which column, what a cell reads, where the grid box ends
    /// — belongs to <see cref="UnireaScheduleLayout"/>, shared with <see cref="UnireaCsvExporter"/>.
    /// All this class adds is the workbook: fonts, merges, borders and column widths.
    /// </summary>
    public class UnireaScheduleExporter : IScheduleExporter
    {
        private const string DefaultOutputFolder = @"C:\Users\IulianMohonea\PersonalStuff\Generated Schedules";

        private readonly SchoolSettings _settings;

        public UnireaScheduleExporter()
        {
            // Read at construction time, like the legacy exporter: callers set the statics first.
            _settings = RuntimeSchoolSettings.Current;
        }

        public string ExportToExcel(Schedule schedule, List<Class> classes, string? filePath = null)
        {
            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
            filePath = ResolveOutputFilePath(filePath);

            var sheets = new UnireaScheduleLayout(_settings).Build(schedule, classes);

            using (var package = new ExcelPackage())
            {
                foreach (var sheet in sheets)
                {
                    WriteSheet(package, sheet);
                }

                package.SaveAs(new FileInfo(filePath));
            }

            return filePath;
        }

        // ---- Workbook writer ---------------------------------------------------------

        private static void WriteSheet(ExcelPackage package, UnireaLayoutSheet sheet)
        {
            var worksheet = package.Workbook.Worksheets.Add(sheet.Name);
            int lastColumn = sheet.ColumnCount;

            for (int rowIndex = 0; rowIndex < sheet.Rows.Count; rowIndex++)
            {
                int row = rowIndex + 1;
                var layoutRow = sheet.Rows[rowIndex];

                switch (layoutRow.Kind)
                {
                    case UnireaRowKind.Title:
                        worksheet.Cells[row, 1, row, lastColumn].Merge = true;
                        worksheet.Cells[row, 1].Value = layoutRow.Cells[0];
                        worksheet.Cells[row, 1].Style.Font.Size = 14;
                        worksheet.Cells[row, 1].Style.Font.Bold = true;
                        worksheet.Cells[row, 1].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
                        break;

                    case UnireaRowKind.RoomHeader:
                    case UnireaRowKind.ColumnHeader:
                        WriteCells(worksheet, row, layoutRow, fromColumn: 1);
                        StyleHeaderRange(worksheet, row, 1, lastColumn);
                        break;

                    case UnireaRowKind.ClassHeader:
                        // The label column of a class-name row stays blank, and unstyled with it.
                        WriteCells(worksheet, row, layoutRow, fromColumn: 2);
                        StyleHeaderRange(worksheet, row, 2, lastColumn);
                        break;

                    case UnireaRowKind.Lesson:
                        WriteCells(worksheet, row, layoutRow, fromColumn: 1);
                        worksheet.Cells[row, 1].Style.Font.Bold = true;
                        CentreRange(worksheet, row, 1, lastColumn);
                        break;

                    case UnireaRowKind.TeacherRow:
                        // The row number is a number, as it is in the hand-kept original.
                        if (int.TryParse(layoutRow.Cells[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
                        {
                            worksheet.Cells[row, 1].Value = number;
                        }

                        WriteCells(worksheet, row, layoutRow, fromColumn: 2);
                        CentreRange(worksheet, row, 1, lastColumn);
                        break;

                    case UnireaRowKind.NotesLabel:
                        worksheet.Cells[row, 1].Value = layoutRow.Cells[0];
                        worksheet.Cells[row, 1].Style.Font.Bold = true;
                        break;

                    case UnireaRowKind.Note:
                        worksheet.Cells[row, 1].Value = layoutRow.Cells[0];
                        worksheet.Cells[row, 1, row, lastColumn].Merge = true;
                        break;

                    case UnireaRowKind.Blank:
                        break;
                }
            }

            ApplyGridBorders(worksheet, sheet.GridFirstRow, 1, sheet.GridLastRow, lastColumn);

            for (int column = 1; column <= lastColumn && column <= sheet.ColumnWidths.Count; column++)
            {
                worksheet.Column(column).Width = sheet.ColumnWidths[column - 1];
            }
        }

        /// <summary>
        /// Writes a row's cells from <paramref name="fromColumn"/> on. Empty cells are skipped rather
        /// than written as blank strings, so a padded layout row doesn't fill the sheet with cells
        /// that only look empty.
        /// </summary>
        private static void WriteCells(ExcelWorksheet worksheet, int row, UnireaLayoutRow layoutRow, int fromColumn)
        {
            for (int column = fromColumn; column <= layoutRow.Cells.Count; column++)
            {
                string text = layoutRow.Cells[column - 1];
                if (text.Length > 0)
                {
                    worksheet.Cells[row, column].Value = text;
                }
            }
        }

        private static void StyleHeaderRange(ExcelWorksheet worksheet, int row, int fromColumn, int toColumn)
        {
            if (toColumn < fromColumn)
            {
                return;
            }

            worksheet.Cells[row, fromColumn, row, toColumn].Style.Font.Bold = true;
            CentreRange(worksheet, row, fromColumn, toColumn);
        }

        /// <summary>
        /// Centres a row's cells both ways — the class codes in a class-name row, the room numbers in a
        /// SALA row, the subject codes in a lesson row.
        /// </summary>
        /// <remarks>
        /// Applied per row rather than relied upon as a side effect of <see cref="ApplyGridBorders"/>,
        /// which also centres its range: narrowing the bordered box would otherwise silently take the
        /// alignment with it, and where a value sits in its cell is not the border pass's business.
        /// </remarks>
        private static void CentreRange(ExcelWorksheet worksheet, int row, int fromColumn, int toColumn)
        {
            if (toColumn < fromColumn)
            {
                return;
            }

            using var range = worksheet.Cells[row, fromColumn, row, toColumn];
            range.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            range.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
        }

        private static void ApplyGridBorders(ExcelWorksheet worksheet, int fromRow, int fromColumn, int toRow, int toColumn)
        {
            if (fromRow < 1 || toRow < fromRow || toColumn < fromColumn)
            {
                return;
            }

            using var range = worksheet.Cells[fromRow, fromColumn, toRow, toColumn];
            range.Style.Border.Top.Style = ExcelBorderStyle.Thin;
            range.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
            range.Style.Border.Left.Style = ExcelBorderStyle.Thin;
            range.Style.Border.Right.Style = ExcelBorderStyle.Thin;
            range.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            range.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
        }

        private string ResolveOutputFilePath(string? filePath)
        {
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

            if (string.IsNullOrWhiteSpace(filePath))
            {
                Directory.CreateDirectory(DefaultOutputFolder);
                return Path.Combine(DefaultOutputFolder, $"Orar_Unirea_{timestamp}.xlsx");
            }

            if (Directory.Exists(filePath) || string.IsNullOrEmpty(Path.GetExtension(filePath)))
            {
                Directory.CreateDirectory(filePath);
                return Path.Combine(filePath, $"Orar_Unirea_{timestamp}.xlsx");
            }

            string? directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            return filePath;
        }
    }
}
