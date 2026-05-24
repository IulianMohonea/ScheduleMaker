using System;
using System.IO;
using System.Linq;
using OfficeOpenXml;
using OfficeOpenXml.Style;
using ProiectOrarV2.Algorithm.Models;
using System.Drawing;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Exports a schedule to an Excel file with formatted timetables for each class
    /// </summary>
    public class ScheduleExporter
    {
        private const int DaysInWeek = 5; // Monday to Friday
        private const int StartHour = 8; // School starts at 8:00 AM
        private const string DefaultOutputFolder = @"C:\Users\alexa\Desktop\ExampleofSchedules";
        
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
                CreateTeacherScheduleSheet(package, schedule);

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
            var worksheet = package.Workbook.Worksheets.Add("Overview");

            // Title
            worksheet.Cells["A1"].Value = "SCHOOL SCHEDULE OVERVIEW";
            worksheet.Cells["A1:E1"].Merge = true;
            worksheet.Cells["A1"].Style.Font.Size = 16;
            worksheet.Cells["A1"].Style.Font.Bold = true;
            worksheet.Cells["A1"].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;

            // Created date
            worksheet.Cells["A2"].Value = "Generated on:";
            worksheet.Cells["B2"].Value = schedule.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss");
            worksheet.Cells["A2:B2"].Style.Font.Bold = true;

            // Validation status
            worksheet.Cells["A3"].Value = "Status:";
            worksheet.Cells["B3"].Value = schedule.IsValid ? "? VALID" : "? INVALID";
            worksheet.Cells["B3"].Style.Font.Color.SetColor(schedule.IsValid ? Color.Green : Color.Red);
            worksheet.Cells["A3:B3"].Style.Font.Bold = true;

            // Statistics
            int row = 5;
            worksheet.Cells[$"A{row}"].Value = "STATISTICS";
            worksheet.Cells[$"A{row}:B{row}"].Merge = true;
            worksheet.Cells[$"A{row}"].Style.Font.Bold = true;
            worksheet.Cells[$"A{row}"].Style.Font.Size = 14;
            row++;

            worksheet.Cells[$"A{row}"].Value = "Total Classes:";
            worksheet.Cells[$"B{row}"].Value = classes.Count;
            row++;

            worksheet.Cells[$"A{row}"].Value = "Total Scheduled Lessons:";
            worksheet.Cells[$"B{row}"].Value = schedule.TimeSlots.Count;
            row++;

            var uniqueTeachers = schedule.TimeSlots
                .Select(ts => ts.ClassSubject.Teacher.Name)
                .Distinct()
                .Count();
            worksheet.Cells[$"A{row}"].Value = "Active Teachers:";
            worksheet.Cells[$"B{row}"].Value = uniqueTeachers;
            row++;

            // Conflicts
            row++;
            worksheet.Cells[$"A{row}"].Value = "CONFLICTS";
            worksheet.Cells[$"A{row}:B{row}"].Merge = true;
            worksheet.Cells[$"A{row}"].Style.Font.Bold = true;
            worksheet.Cells[$"A{row}"].Style.Font.Size = 14;
            row++;

            var conflicts = schedule.GetConflicts();
            if (conflicts.Count == 0)
            {
                worksheet.Cells[$"A{row}"].Value = "No conflicts found!";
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
        }

        /// <summary>
        /// Creates a timetable sheet for a specific class
        /// </summary>
        private void CreateClassScheduleSheet(ExcelPackage package, Schedule schedule, Class classEntity)
        {
            var worksheet = package.Workbook.Worksheets.Add($"Class {classEntity.Name}");

            // Title
            worksheet.Cells["A1"].Value = $"Schedule for Class {classEntity.Name}";
            worksheet.Cells["A1:F1"].Merge = true;
            worksheet.Cells["A1"].Style.Font.Size = 14;
            worksheet.Cells["A1"].Style.Font.Bold = true;
            worksheet.Cells["A1"].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;

            // Shift info
            worksheet.Cells["A2"].Value = $"Profile: {classEntity.Profile} | Shift: {(classEntity.IsMorningShift ? "Morning" : "Afternoon")}";
            worksheet.Cells["A2:F2"].Merge = true;
            worksheet.Cells["A2"].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;

            // Create timetable headers
            int headerRow = 4;
            worksheet.Cells[headerRow, 1].Value = "Hour";
            worksheet.Cells[headerRow, 2].Value = "Monday";
            worksheet.Cells[headerRow, 3].Value = "Tuesday";
            worksheet.Cells[headerRow, 4].Value = "Wednesday";
            worksheet.Cells[headerRow, 5].Value = "Thursday";
            worksheet.Cells[headerRow, 6].Value = "Friday";

            // Style header row
            using (var range = worksheet.Cells[headerRow, 1, headerRow, 6])
            {
                range.Style.Font.Bold = true;
                range.Style.Fill.PatternType = ExcelFillStyle.Solid;
                range.Style.Fill.BackgroundColor.SetColor(Color.LightBlue);
                range.Style.Border.BorderAround(ExcelBorderStyle.Thin);
                range.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            }

            // Get class timeslots
            var classTimeSlots = schedule.TimeSlots
                .Where(ts => ts.ClassId == classEntity.Id)
                .ToList();

            // Determine hour range
            int maxHour = classTimeSlots.Any() ? classTimeSlots.Max(ts => ts.Hour) : classEntity.MaxHoursPerDay;
            
            // Fill in the timetable
            for (int hour = 1; hour <= maxHour; hour++)
            {
                int row = headerRow + hour;
                
                // Hour label (e.g., "1 (8:00-9:00)")
                worksheet.Cells[row, 1].Value = $"{hour} ({StartHour + hour - 1}:00-{StartHour + hour}:00)";
                worksheet.Cells[row, 1].Style.Font.Bold = true;

                // Fill in lessons for each day
                for (int dayOffset = 0; dayOffset < DaysInWeek; dayOffset++)
                {
                    DayOfWeek day = (DayOfWeek)((int)DayOfWeek.Monday + dayOffset);
                    int col = 2 + dayOffset;

                    var lesson = classTimeSlots.FirstOrDefault(ts => ts.Day == day && ts.Hour == hour);
                    
                    if (lesson != null)
                    {
                        string cellValue = $"{lesson.ClassSubject.Subject.Name}\n{lesson.ClassSubject.Teacher.Name}";
                        if (!string.IsNullOrEmpty(lesson.Classroom))
                        {
                            cellValue += $"\nRoom: {lesson.Classroom}";
                        }
                        
                        worksheet.Cells[row, col].Value = cellValue;
                        worksheet.Cells[row, col].Style.WrapText = true;
                        worksheet.Cells[row, col].Style.VerticalAlignment = ExcelVerticalAlignment.Top;
                        
                        // Color code by subject (simple hash-based coloring)
                        var color = GetSubjectColor(lesson.ClassSubject.Subject.Name);
                        worksheet.Cells[row, col].Style.Fill.PatternType = ExcelFillStyle.Solid;
                        worksheet.Cells[row, col].Style.Fill.BackgroundColor.SetColor(color);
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
            for (int row = headerRow + 1; row <= headerRow + maxHour; row++)
            {
                worksheet.Row(row).Height = 50;
            }
        }

        /// <summary>
        /// Creates a sheet showing all teachers' schedules
        /// </summary>
        private void CreateTeacherScheduleSheet(ExcelPackage package, Schedule schedule)
        {
            var worksheet = package.Workbook.Worksheets.Add("Teachers");

            // Title
            worksheet.Cells["A1"].Value = "TEACHER SCHEDULES";
            worksheet.Cells["A1:D1"].Merge = true;
            worksheet.Cells["A1"].Style.Font.Size = 14;
            worksheet.Cells["A1"].Style.Font.Bold = true;
            worksheet.Cells["A1"].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;

            // Group by teacher
            var teacherSchedules = schedule.TimeSlots
                .GroupBy(ts => ts.ClassSubject.Teacher)
                .OrderBy(g => g.Key.Name)
                .ToList();

            int currentRow = 3;

            foreach (var teacherGroup in teacherSchedules)
            {
                var teacher = teacherGroup.Key;
                
                // Teacher name header
                worksheet.Cells[currentRow, 1].Value = $"Teacher: {teacher.Name}";
                worksheet.Cells[currentRow, 1, currentRow, 4].Merge = true;
                worksheet.Cells[currentRow, 1].Style.Font.Bold = true;
                worksheet.Cells[currentRow, 1].Style.Fill.PatternType = ExcelFillStyle.Solid;
                worksheet.Cells[currentRow, 1].Style.Fill.BackgroundColor.SetColor(Color.LightGray);
                currentRow++;

                // Column headers
                worksheet.Cells[currentRow, 1].Value = "Day";
                worksheet.Cells[currentRow, 2].Value = "Hour";
                worksheet.Cells[currentRow, 3].Value = "Class";
                worksheet.Cells[currentRow, 4].Value = "Subject";
                
                using (var range = worksheet.Cells[currentRow, 1, currentRow, 4])
                {
                    range.Style.Font.Bold = true;
                    range.Style.Fill.PatternType = ExcelFillStyle.Solid;
                    range.Style.Fill.BackgroundColor.SetColor(Color.LightBlue);
                }
                currentRow++;

                // Lessons sorted by day and hour
                foreach (var lesson in teacherGroup.OrderBy(ts => ts.Day).ThenBy(ts => ts.Hour))
                {
                    worksheet.Cells[currentRow, 1].Value = lesson.Day.ToString();
                    worksheet.Cells[currentRow, 2].Value = $"{lesson.Hour} ({StartHour + lesson.Hour - 1}:00)";
                    worksheet.Cells[currentRow, 3].Value = lesson.Class.Name;
                    worksheet.Cells[currentRow, 4].Value = lesson.ClassSubject.Subject.Name;
                    currentRow++;
                }

                currentRow++; // Empty row between teachers
            }

            // Auto-fit columns
            worksheet.Cells[worksheet.Dimension.Address].AutoFitColumns();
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
