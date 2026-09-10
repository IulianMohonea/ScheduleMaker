using System;
using System.IO;
using System.Linq;
using System.Globalization;
using OfficeOpenXml;
using OfficeOpenXml.Style;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.Localization;
using ProiectOrarV2.Algorithm.ScheduleGrading;
using System.Drawing;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Exports a schedule to an Excel file with formatted timetables for each class
    /// </summary>
    public class ScheduleExporter : IScheduleExporter
    {
        private const int DaysInWeek = 5; // Monday to Friday
        private const string DefaultOutputFolder = @"C:\Users\IulianMohonea\PersonalStuff\Generated Schedules";

        // Fill for an hour somebody blocked, distinct from every subject colour below.
        private static readonly Color BlockedCellColor = Color.FromArgb(214, 214, 214);
        private readonly SchoolSettings _settings;
        private readonly Translations _translations;

        public ScheduleExporter()
        {
            _settings = RuntimeSchoolSettings.Current;
            _translations = LocalizationProvider.Load(_settings.Language);
        }


        
        /// <summary>
        /// Exports the schedule to an Excel file
        /// </summary>
        /// <param name="schedule">The schedule to export</param>
        /// <param name="classes">List of all classes</param>
        /// <param name="filePath">Output file path or folder (if null, generates timestamp-based filename)</param>
        /// <returns>The full path of the created Excel file</returns>
        public string ExportToExcel(Schedule schedule, List<Class> classes, string? filePath = null)
        {
            // Set EPPlus license context (required for EPPlus 5.0+)
            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
            
            filePath = ResolveOutputFilePath(filePath);

            using (var package = new ExcelPackage())
            {
                // Create overview sheet
                CreateOverviewSheet(package, schedule, classes);

                // Create a separate sheet for each class
                foreach (var classEntity in classes)
                {
                    CreateClassScheduleSheet(package, schedule, classEntity);
                }

                // Create teacher schedule sheet
                CreateTeacherScheduleSheet(package, schedule, classes);

                // Save the package
                FileInfo fileInfo = new FileInfo(filePath);
                package.SaveAs(fileInfo);
            }

            return filePath;
        }

        private string ResolveOutputFilePath(string? filePath)
        {
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

            if (string.IsNullOrWhiteSpace(filePath))
            {
                Directory.CreateDirectory(DefaultOutputFolder);
                return Path.Combine(DefaultOutputFolder, $"Schedule_{timestamp}.xlsx");
            }

            if (Directory.Exists(filePath) || string.IsNullOrEmpty(Path.GetExtension(filePath)))
            {
                Directory.CreateDirectory(filePath);
                return Path.Combine(filePath, $"Schedule_{timestamp}.xlsx");
            }

            string? directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            return filePath;
        }

        /// <summary>
        /// Creates an overview sheet with summary information
        /// </summary>
        private void CreateOverviewSheet(ExcelPackage package, Schedule schedule, List<Class> classes)
        {
            var culture = LocalizationProvider.CultureFor(_settings.Language);
            var t = _translations;
            var worksheet = package.Workbook.Worksheets.Add(t.OverviewSheetName);

            // Title
            worksheet.Cells["A1"].Value = t.OverviewTitle;
            worksheet.Cells["A1:E1"].Merge = true;
            worksheet.Cells["A1"].Style.Font.Size = 16;
            worksheet.Cells["A1"].Style.Font.Bold = true;

            // Created date
            worksheet.Cells["A2"].Value = t.GeneratedOn;
            worksheet.Cells["B2"].Value = schedule.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss");
            worksheet.Cells["A2:B2"].Style.Font.Bold = true;

            // Validation status
            worksheet.Cells["A3"].Value = t.Status;
            worksheet.Cells["B3"].Value = schedule.IsValid ? $"? {t.Valid}" : $"? {t.Invalid}";
            worksheet.Cells["B3"].Style.Font.Color.SetColor(schedule.IsValid ? Color.Green : Color.Red);
            worksheet.Cells["A3:B3"].Style.Font.Bold = true;

            // Statistics
            int row = 5;
            worksheet.Cells[$"A{row}"].Value = t.StatisticsHeader;
            worksheet.Cells[$"A{row}:B{row}"].Merge = true;
            worksheet.Cells[$"A{row}"].Style.Font.Bold = true;
            worksheet.Cells[$"A{row}"].Style.Font.Size = 14;
            row++;

            worksheet.Cells[$"A{row}"].Value = t.TotalClasses;
            worksheet.Cells[$"B{row}"].Value = classes.Count;
            row++;

            worksheet.Cells[$"A{row}"].Value = t.TotalScheduledLessons;
            worksheet.Cells[$"B{row}"].Value = schedule.TimeSlots.Count;
            row++;

            var grade = schedule.Grade();
            worksheet.Cells[$"A{row}"].Value = t.TotalScore;
            worksheet.Cells[$"B{row}"].Value = grade.TotalScore;
            row++;

            worksheet.Cells[$"A{row}"].Value = t.HardSubjectLatePenalty;
            worksheet.Cells[$"B{row}"].Value = grade.HardSubjectLatePenalty;
            row++;

            var uniqueTeachers = schedule.TimeSlots
                .Select(ts => ts.ClassSubject.Teacher.Name)
                .Distinct()
                .Count();
            worksheet.Cells[$"A{row}"].Value = t.ActiveTeachers;
            worksheet.Cells[$"B{row}"].Value = uniqueTeachers;
            row++;

            // Conflicts
            row++;
            worksheet.Cells[$"A{row}"].Value = t.ConflictsHeader;
            worksheet.Cells[$"A{row}:B{row}"].Merge = true;
            worksheet.Cells[$"A{row}"].Style.Font.Bold = true;
            worksheet.Cells[$"A{row}"].Style.Font.Size = 14;
            row++;

            var conflicts = schedule.GetConflicts();
            if (conflicts.Count == 0)
            {
                worksheet.Cells[$"A{row}"].Value = t.NoConflictsFound;
                worksheet.Cells[$"A{row}"].Style.Font.Color.SetColor(Color.Green);
            }
            else
            {
                foreach (var conflict in conflicts)
                {
                    worksheet.Cells[$"A{row}"].Value = conflict;
                    worksheet.Cells[$"A{row}:E{row}"].Merge = true;
                    worksheet.Cells[$"A{row}"].Style.Font.Color.SetColor(Color.Red);
                    row++;
                }
            }

            // Auto-fit columns
            worksheet.Cells[worksheet.Dimension.Address].AutoFitColumns();
            CentreSheet(worksheet);
        }

        /// <summary>
        /// Creates a timetable sheet for a specific class
        /// </summary>
        private void CreateClassScheduleSheet(ExcelPackage package, Schedule schedule, Class classEntity)
        {
            var culture = LocalizationProvider.CultureFor(_settings.Language);
            var t = _translations;
            var worksheet = package.Workbook.Worksheets.Add($"{t.ClassSheetPrefix} {classEntity.Name}");

            // Title
            worksheet.Cells["A1"].Value = $"{t.ScheduleForClass} {classEntity.Name}";
            worksheet.Cells["A1:F1"].Merge = true;
            worksheet.Cells["A1"].Style.Font.Size = 14;
            worksheet.Cells["A1"].Style.Font.Bold = true;

            // Shift info
            worksheet.Cells["A2"].Value = $"{t.ProfileLabel}: {classEntity.Profile} | {t.ShiftLabel}: {(classEntity.IsMorningShift ? t.Morning : t.Afternoon)}";
            worksheet.Cells["A2:F2"].Merge = true;

            // Create timetable headers
            int headerRow = 4;
            worksheet.Cells[headerRow, 1].Value = t.HourLabel;
            // Localized day names
            // Capitalised through the provider: Romanian culture spells them "luni", "marti", …
            worksheet.Cells[headerRow, 2].Value = LocalizationProvider.DayName(culture, DayOfWeek.Monday);
            worksheet.Cells[headerRow, 3].Value = LocalizationProvider.DayName(culture, DayOfWeek.Tuesday);
            worksheet.Cells[headerRow, 4].Value = LocalizationProvider.DayName(culture, DayOfWeek.Wednesday);
            worksheet.Cells[headerRow, 5].Value = LocalizationProvider.DayName(culture, DayOfWeek.Thursday);
            worksheet.Cells[headerRow, 6].Value = LocalizationProvider.DayName(culture, DayOfWeek.Friday);

            // Style header row
            using (var range = worksheet.Cells[headerRow, 1, headerRow, 6])
            {
                range.Style.Font.Bold = true;
                range.Style.Fill.PatternType = ExcelFillStyle.Solid;
                range.Style.Fill.BackgroundColor.SetColor(Color.LightBlue);
                range.Style.Border.BorderAround(ExcelBorderStyle.Thin);
            }

            // Get class timeslots
            var classTimeSlots = schedule.TimeSlots
                .Where(ts => ts.ClassId == classEntity.Id)
                .ToList();

            // Determine hour range, widened by any blocked period past the last lesson so a block
            // on the class's final hour still gets a row to be printed in.
            // Rows are periods 0..n of the shared axis, so an empty sheet falls back to the end of
            // the class's day window rather than its length — an afternoon class's 8 periods sit at
            // the *end* of the day, and printing eight rows from 07:30 would mislabel every one.
            int periodCount = classTimeSlots.Any()
                ? classTimeSlots.Max(ts => ts.Hour) + 1
                : _settings.GetDayWindow(classEntity).EndPeriodExclusive;
            // Only a shown block widens the sheet: a no-show one is trying to hide an hour, so
            // growing the timetable to fit it would defeat the point.
            var shownBlocks = classEntity.BlockedSlots
                .Where(blocked => blocked.Display == BlockedHourDisplay.Show)
                .ToList();
            if (shownBlocks.Count > 0)
            {
                periodCount = Math.Max(periodCount, shownBlocks.Max(blocked => blocked.Period) + 1);
            }


            // Fill in the timetable
            for (int periodIndex = 0; periodIndex < periodCount; periodIndex++)
            {
                int row = headerRow + periodIndex + 1;

                // Via the settings so the sheet reads 07:30-08:30 when that shift starts at 07:30.
                worksheet.Cells[row, 1].Value = _settings.FormatPeriodRange(classEntity, periodIndex);
                worksheet.Cells[row, 1].Style.Font.Bold = true;

                // Fill in lessons for each day
                for (int dayOffset = 0; dayOffset < DaysInWeek; dayOffset++)
                {
                    DayOfWeek day = (DayOfWeek)((int)DayOfWeek.Monday + dayOffset);
                    int col = 2 + dayOffset;

                    var lessons = classTimeSlots
                        .Where(ts => ts.Day == day && ts.Hour == periodIndex)
                        .OrderBy(ts => ts.ClassSubject.Subject.Name)
                        .ToList();
                    
                    if (lessons.Count > 0)
                    {
                        string cellValue = string.Join(
                            "\n\n",
                            lessons.Select(lesson =>
                            {
                                // The room leads the cell, ahead of the subject: it used to trail
                                // after the teacher name, which buried it — on a printed sheet the
                                // room is what somebody looks for first. A lesson the catalog gives
                                // no room to simply starts at its subject.
                                string value = $"{lesson.ClassSubject.Subject.Name}\n{lesson.ClassSubject.Teacher.Name}";
                                if (!string.IsNullOrEmpty(lesson.Classroom))
                                {
                                    value = $"{t.RoomLabel} {lesson.Classroom}\n{value}";
                                }

                                return value;
                            }));
                        
                        worksheet.Cells[row, col].Value = cellValue;
                        worksheet.Cells[row, col].Style.WrapText = true;
                        
                        // Color code by subject (simple hash-based coloring)
                        var color = GetSubjectColor(lessons[0].ClassSubject.Subject.Name);
                        worksheet.Cells[row, col].Style.Fill.PatternType = ExcelFillStyle.Solid;
                        worksheet.Cells[row, col].Style.Fill.BackgroundColor.SetColor(color);
                    }
                    else
                    {
                        // A shown block reads as what it is, so whoever prints the sheet can see why
                        // nothing was put there. A no-show block leaves the cell as free as it looks.
                        var block = classEntity.BlockedSlots.FirstOrDefault(blocked =>
                            blocked.Display == BlockedHourDisplay.Show && blocked.Blocks(day, periodIndex));

                        if (block != null)
                        {
                            worksheet.Cells[row, col].Value = string.IsNullOrWhiteSpace(block.Reason)
                                ? t.BlockedLabel
                                : $"{t.BlockedLabel}\n{block.Reason}";
                            worksheet.Cells[row, col].Style.WrapText = true;
                            worksheet.Cells[row, col].Style.Font.Italic = true;
                            worksheet.Cells[row, col].Style.Fill.PatternType = ExcelFillStyle.Solid;
                            worksheet.Cells[row, col].Style.Fill.BackgroundColor.SetColor(BlockedCellColor);
                        }
                    }


                    // Add border to cell
                    worksheet.Cells[row, col].Style.Border.BorderAround(ExcelBorderStyle.Thin);
                }
            }

            // Set column widths
            worksheet.Column(1).Width = 20;
            for (int col = 2; col <= 6; col++)
            {
                worksheet.Column(col).Width = 25;
            }

            // Set row heights
            for (int row = headerRow + 1; row <= headerRow + periodCount; row++)
            {
                worksheet.Row(row).Height = 50;
            }

            CentreSheet(worksheet);
        }

        /// <summary>
        /// Creates a sheet showing all teachers' schedules
        /// </summary>
        private void CreateTeacherScheduleSheet(ExcelPackage package, Schedule schedule, List<Class> classes)
        {
            var culture = LocalizationProvider.CultureFor(_settings.Language);
            var t = _translations;
            var worksheet = package.Workbook.Worksheets.Add(t.TeachersSheetName);

            // Title
            worksheet.Cells["A1"].Value = t.TeachersTitle;
            worksheet.Cells["A1:D1"].Merge = true;
            worksheet.Cells["A1"].Style.Font.Size = 14;
            worksheet.Cells["A1"].Style.Font.Bold = true;

            // Group by teacher. Keyed by id rather than by the Teacher object, so two graphs that
            // describe the same teacher can never open two sections for them.
            var teacherSchedules = schedule.TimeSlots
                .GroupBy(ts => ts.ClassSubject.Teacher.Id)
                .ToDictionary(g => g.Key, g => (Teacher: g.First().ClassSubject.Teacher, Lessons: g.ToList()));

            // A teacher blocked all week may hold no lessons at all, and would otherwise be missing
            // from the sheet entirely — so the roster is "has lessons" plus "has a blocked hour".
            foreach (var teacher in BlockedHourExport.CollectTeachers(classes))
            {
                if (teacher.Restrictions.Any(rule => rule.Display == BlockedHourDisplay.Show) &&
                    !teacherSchedules.ContainsKey(teacher.Id))
                {
                    teacherSchedules[teacher.Id] = (teacher, new List<TimeSlot>());
                }
            }

            int currentRow = 3;

            // Same order as the Unirea sheets and the web app: the school's own number, then the
            // name (Teacher.ByExternalIdThenName). Sorting by name alone would disagree with both.
            foreach (var teacherGroup in teacherSchedules.Values
                .OrderBy(entry => entry.Teacher, Teacher.ByExternalIdThenName))
            {
                var teacher = teacherGroup.Teacher;

                // Teacher name header
                worksheet.Cells[currentRow, 1].Value = $"{t.TeacherLabel} {teacher.Name}";
                worksheet.Cells[currentRow, 1, currentRow, 4].Merge = true;
                worksheet.Cells[currentRow, 1].Style.Font.Bold = true;
                worksheet.Cells[currentRow, 1].Style.Fill.PatternType = ExcelFillStyle.Solid;
                worksheet.Cells[currentRow, 1].Style.Fill.BackgroundColor.SetColor(Color.LightGray);
                currentRow++;

                // Column headers
                worksheet.Cells[currentRow, 1].Value = t.DayLabel;
                worksheet.Cells[currentRow, 2].Value = t.HourLabel;
                worksheet.Cells[currentRow, 3].Value = t.ClassLabel;
                worksheet.Cells[currentRow, 4].Value = t.SubjectLabel;
                
                using (var range = worksheet.Cells[currentRow, 1, currentRow, 4])
                {
                    range.Style.Font.Bold = true;
                    range.Style.Fill.PatternType = ExcelFillStyle.Solid;
                    range.Style.Fill.BackgroundColor.SetColor(Color.LightBlue);
                }
                currentRow++;

                // Lessons sorted by day, then by actual clock hour (period index alone
                // misorders teachers who mix morning- and afternoon-shift classes).
                foreach (var lesson in teacherGroup.Lessons
                    .OrderBy(ts => ts.Day)
                    .ThenBy(ts => _settings.GetClockHour(ts.Class, ts.Hour))
                    .ThenBy(ts => ts.Hour))
                {
                    worksheet.Cells[currentRow, 1].Value = LocalizationProvider.DayName(culture, lesson.Day);
                    worksheet.Cells[currentRow, 2].Value = _settings.FormatPeriodRange(lesson.Class, lesson.Hour);
                    worksheet.Cells[currentRow, 3].Value = lesson.Class.Name;
                    worksheet.Cells[currentRow, 4].Value = lesson.ClassSubject.Subject.Name;
                    currentRow++;
                }

                // The hours this teacher is blocked for, after their lessons: the reason for a gap
                // in the timetable belongs on the same sheet as the timetable. No-show blocks are
                // left out — they are hours the timetable is meant not to mention.
                foreach (var restriction in teacher.Restrictions
                    .Where(rule => rule.Display == BlockedHourDisplay.Show)
                    .OrderBy(rule => rule.Day)
                    .ThenBy(rule => rule.StartClockHour ?? 0))
                {
                    worksheet.Cells[currentRow, 1].Value = LocalizationProvider.DayName(culture, restriction.Day);
                    worksheet.Cells[currentRow, 2].Value = BlockedHourExport.FormatHours(restriction, t);
                    worksheet.Cells[currentRow, 3].Value = t.BlockedLabel;
                    worksheet.Cells[currentRow, 4].Value = restriction.Reason ?? string.Empty;

                    using (var range = worksheet.Cells[currentRow, 1, currentRow, 4])
                    {
                        range.Style.Font.Italic = true;
                        range.Style.Fill.PatternType = ExcelFillStyle.Solid;
                        range.Style.Fill.BackgroundColor.SetColor(BlockedCellColor);
                    }

                    currentRow++;
                }

                currentRow++; // Empty row between teachers
            }

            // Auto-fit columns
            worksheet.Cells[worksheet.Dimension.Address].AutoFitColumns();
            CentreSheet(worksheet);
        }

        /// <summary>
        /// Puts <b>every</b> value of a finished sheet in the middle of its cell, both ways — titles,
        /// hour labels, timetable cells, statistics numbers, the lot. One pass per sheet rather than a
        /// centring call next to each write: cells were left-aligned wherever a write forgot one, and
        /// against a 50pt-tall timetable row a top-left value reads as if it belonged to the row
        /// above. Numbers get it too, which Excel would otherwise right-align.
        /// </summary>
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

        /// <summary>
        /// Gets a color for a subject based on its name (for visual distinction)
        /// </summary>
        private Color GetSubjectColor(string subjectName)
        {
            // Simple hash-based color generation
            int hash = Math.Abs(subjectName.GetHashCode());
            
            // Predefined pastel colors for better readability
            Color[] colors = new[]
            {
                Color.FromArgb(255, 200, 200), // Light red
                Color.FromArgb(200, 255, 200), // Light green
                Color.FromArgb(200, 200, 255), // Light blue
                Color.FromArgb(255, 255, 200), // Light yellow
                Color.FromArgb(255, 200, 255), // Light magenta
                Color.FromArgb(200, 255, 255), // Light cyan
                Color.FromArgb(255, 220, 200), // Light orange
                Color.FromArgb(220, 200, 255), // Light purple
            };

            return colors[hash % colors.Length];
        }
    }
}
