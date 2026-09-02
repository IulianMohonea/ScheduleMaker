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
            : this(RuntimeSchoolSettings.Current)
        {
            // Read at construction time, like the legacy exporter: callers set the statics first.
        }

        /// <param name="settings">
        /// The settings the schedule was built with (period-to-clock-hour mapping, export language),
        /// for a caller that already holds them and should not have to go through the statics — the
        /// web app's download endpoint does exactly that, as it does for the CSV twin.
        /// </param>
        public UnireaScheduleExporter(SchoolSettings settings)
        {
            _settings = settings;
        }

        /// <summary>A timestamped name for the workbook, matching the CSV bundle's <c>Orar_Unirea_*</c>.</summary>
        public static string SuggestedFileName() =>
            $"Orar_Unirea_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";

        public string ExportToExcel(Schedule schedule, List<Class> classes, string? filePath = null)
        {
            filePath = ResolveOutputFilePath(filePath);
            File.WriteAllBytes(filePath, BuildWorkbook(schedule, classes));
            return filePath;
        }

        /// <summary>
        /// The whole styled workbook as bytes — what <see cref="ExportToExcel"/> writes to disk, and
        /// what the web app streams straight to the browser. Twin of
        /// <see cref="UnireaCsvExporter.BuildZip"/>, so a download needs no temporary file.
        /// </summary>
        public byte[] BuildWorkbook(Schedule schedule, List<Class> classes)
        {
            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

            var sheets = new UnireaScheduleLayout(_settings).Build(schedule, classes);

            using var package = new ExcelPackage();
            foreach (var sheet in sheets)
            {
                WriteSheet(package, sheet);
            }

            return package.GetAsByteArray();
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
                        break;

                    case UnireaRowKind.TeacherRow:
                        // The row number is a number, as it is in the hand-kept original.
                        if (int.TryParse(layoutRow.Cells[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
                        {
                            worksheet.Cells[row, 1].Value = number;
                        }

                        WriteCells(worksheet, row, layoutRow, fromColumn: 2);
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

            CentreSheet(worksheet);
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
        }

        /// <summary>
        /// Puts <b>every</b> value of a finished sheet in the middle of its cell, both ways — the
        /// title, the SALA room numbers, the class codes, the subject cells, the teacher row numbers
        /// and the <c>Obs:</c> notes under the grid alike.
        /// </summary>
        /// <remarks>
        /// One pass over the sheet, run after everything is written, rather than a centring call per
        /// row: a row kind that forgot one used to print top-left (the notes did), and numbers would
        /// otherwise be right-aligned by Excel. It is also deliberately not a side effect of
        /// <see cref="ApplyGridBorders"/> — narrowing the bordered box would silently take the
        /// alignment with it, and where a value sits in its cell is not the border pass's business.
        /// </remarks>
        private static void CentreSheet(ExcelWorksheet worksheet)
        {
            if (worksheet.Dimension is null)
            {
                return;
            }

            using var range = worksheet.Cells[worksheet.Dimension.Address];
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
