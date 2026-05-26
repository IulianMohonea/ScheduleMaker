using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Extension methods for Schedule to make common operations easier
    /// </summary>
    public static class ScheduleExtensions
    {
        /// <summary>
        /// Exports this schedule to an Excel file
        /// </summary>
        /// <param name="schedule">The schedule to export</param>
        /// <param name="classes">List of classes in the schedule</param>
        /// <param name="filePath">Optional file path</param>
        /// <returns>Path to the created Excel file</returns>
        public static string ExportToExcel(this Schedule schedule, List<Class> classes, string? filePath = null)
        {
            var exporter = new ScheduleExporter();
            return exporter.ExportToExcel(schedule, classes, filePath);
        }

        /// <summary>
        /// Exports this schedule to Excel and opens it automatically
        /// </summary>
        /// <param name="schedule">The schedule to export</param>
        /// <param name="classes">List of classes in the schedule</param>
        /// <param name="filePath">Optional file path</param>
        public static void ExportAndOpen(this Schedule schedule, List<Class> classes, string? filePath = null)
        {
            var path = schedule.ExportToExcel(classes, filePath);
            
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"File created at {path}, but could not open automatically: {ex.Message}");
            }
        }

        /// <summary>
        /// Gets a summary of the schedule
        /// </summary>
        public static string GetSummary(this Schedule schedule)
        {
            var summary = new System.Text.StringBuilder();
            summary.AppendLine("Schedule Summary:");
            summary.AppendLine($"  Created: {schedule.CreatedAt:yyyy-MM-dd HH:mm:ss}");
            summary.AppendLine($"  Status: {(schedule.IsValid ? "Valid" : "Invalid")}");
            summary.AppendLine($"  Total lessons: {schedule.TimeSlots.Count}");
            
            var classCounts = schedule.TimeSlots
                .GroupBy(ts => ts.Class.Name)
                .OrderBy(g => g.Key)
                .Select(g => $"{g.Key}: {g.Count()} lessons")
                .ToList();
            
            summary.AppendLine($"  Classes: {classCounts.Count}");
            foreach (var classCount in classCounts)
            {
                summary.AppendLine($"    {classCount}");
            }
            
            return summary.ToString();
        }

        /// <summary>
        /// Gets all lessons for a specific class
        /// </summary>
        public static List<TimeSlot> GetLessonsForClass(this Schedule schedule, Class classEntity)
        {
            return schedule.TimeSlots
                .Where(ts => ts.ClassId == classEntity.Id)
                .OrderBy(ts => ts.Day)
                .ThenBy(ts => ts.Hour)
                .ToList();
        }

        /// <summary>
        /// Gets all lessons for a specific teacher
        /// </summary>
        public static List<TimeSlot> GetLessonsForTeacher(this Schedule schedule, Teacher teacher)
        {
            return schedule.TimeSlots
                .Where(ts => ts.ClassSubject.TeacherId == teacher.Id)
                .OrderBy(ts => ts.Day)
                .ThenBy(ts => ts.Hour)
                .ToList();
        }

        /// <summary>
        /// Gets all lessons on a specific day
        /// </summary>
        public static List<TimeSlot> GetLessonsForDay(this Schedule schedule, DayOfWeek day)
        {
            return schedule.TimeSlots
                .Where(ts => ts.Day == day)
                .OrderBy(ts => ts.Hour)
                .ThenBy(ts => ts.Class.Name)
                .ToList();
        }

        /// <summary>
        /// Checks if a timeslot would create a conflict
        /// </summary>
        public static bool WouldCreateConflict(this Schedule schedule, TimeSlot newSlot)
        {
            // Check teacher conflict
            var teacherConflict = schedule.TimeSlots.Any(ts =>
                ts.ClassSubject.TeacherId == newSlot.ClassSubject.TeacherId &&
                ts.Day == newSlot.Day &&
                ts.Hour == newSlot.Hour &&
                !IsSameSharedLesson(ts.ClassSubject, newSlot.ClassSubject));

            // Check class conflict
            var classConflict = schedule.TimeSlots.Any(ts =>
                ts.ClassId == newSlot.ClassId &&
                ts.Day == newSlot.Day &&
                ts.Hour == newSlot.Hour &&
                !IsSameParallelLesson(ts.ClassSubject, newSlot.ClassSubject));

            return teacherConflict || classConflict;
        }

        /// <summary>
        /// Adds a timeslot if it doesn't create a conflict
        /// </summary>
        public static bool TryAddTimeSlot(this Schedule schedule, TimeSlot timeSlot)
        {
            if (schedule.WouldCreateConflict(timeSlot))
            {
                return false;
            }

            schedule.TimeSlots.Add(timeSlot);
            return true;
        }

        private static bool IsSameParallelLesson(ClassSubject existing, ClassSubject candidate)
        {
            return !string.IsNullOrWhiteSpace(existing.ParallelGroupId) &&
                existing.ParallelGroupId == candidate.ParallelGroupId;
        }

        private static bool IsSameSharedLesson(ClassSubject existing, ClassSubject candidate)
        {
            return !string.IsNullOrWhiteSpace(existing.SharedLessonGroupId) &&
                existing.SharedLessonGroupId == candidate.SharedLessonGroupId;
        }
    }
}
