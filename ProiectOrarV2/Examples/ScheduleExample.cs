using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.OrToolsScheduling;
using ProiectOrarV2.Algorithm.ScheduleGrading;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Examples
{
    /// <summary>
    /// Example demonstrating how to use the school scheduling models
    /// </summary>
    public class ScheduleExample
    {
        public static bool DemonstrateUsage(string? dataPath = null)
        {
            dataPath ??= DataPathResolver.Resolve(RuntimeSchoolSettings.Current.DataExcelPath);

            // Load data
            var data = new GetData(dataPath);
            var settings = RuntimeSchoolSettings.Current;

            // Load any HARD pre-placed lessons (OrarFix.xlsx). Empty/missing => full auto.
            var fixedSchedule = new FixedScheduleReader().Read(
                DataPathResolver.Resolve(settings.OrarFixExcelPath), data, settings);

            Console.WriteLine("=== SCHOOL SCHEDULE DATA ===\n");
            if (!string.IsNullOrWhiteSpace(dataPath))
            {
                Console.WriteLine($"Loaded data from: {dataPath}");
                if (data.ImportWarnings.Count > 0)
                {
                    Console.WriteLine($"Import warnings: {data.ImportWarnings.Count}");
                    foreach (var warning in data.ImportWarnings.Take(20))
                    {
                        Console.WriteLine($"  - {warning}");
                    }

                    Console.WriteLine();
                }
            }

            // Display all teachers and their assignments
            Console.WriteLine("TEACHERS:");
            foreach (var teacher in data.Teachers)
            {
                Console.WriteLine($"  {teacher.Name} (ID: {teacher.Id})");
                Console.WriteLine($"    Locked: {teacher.IsLocked}");
                Console.WriteLine($"    Teaching:");
                
                foreach (var classSubject in teacher.ClassSubjects)
                {
                    Console.WriteLine($"      - {classSubject.Subject.Name} for class {classSubject.Class.Name} ({classSubject.NumberOfHoursPerWeek}h/week)");
                }
                Console.WriteLine();
            }

            // Display all classes and their subjects
            Console.WriteLine("\nCLASSES:");
            foreach (var classEntity in data.Classes)
            {
                Console.WriteLine($"  {classEntity.Name} (ID: {classEntity.Id})");
                Console.WriteLine($"    Profile: {classEntity.Profile}");
                Console.WriteLine($"    Shift: {(classEntity.IsMorningShift ? "Morning" : "Afternoon")}");
                Console.WriteLine($"    Max hours/day: {DescribeLimit(classEntity.MaxHoursPerDay)}");
                Console.WriteLine($"    Subjects:");
                
                foreach (var classSubject in classEntity.ClassSubjects)
                {
                    Console.WriteLine($"      - {classSubject.Subject.Name} taught by {classSubject.Teacher.Name} ({classSubject.NumberOfHoursPerWeek}h/week)");
                }
                
                int totalHours = classEntity.ClassSubjects.Sum(cs => cs.NumberOfHoursPerWeek);
                Console.WriteLine($"    Total hours per week: {totalHours}");
                Console.WriteLine();
            }

            // Display all subjects
            Console.WriteLine("\nSUBJECTS CATALOG:");
            foreach (var subject in data.Subjects)
            {
                Console.WriteLine($"  {subject.Name} (ID: {subject.Id})");
                Console.WriteLine($"    Max hours per day: {DescribeLimit(subject.MaxHoursPerDay)}");
                Console.WriteLine($"    Min consecutive hours: {subject.MinConsecutiveHours}");
                Console.WriteLine($"    Prefer distributed: {subject.PreferDistributedSchedule}");
            }

            // Generate schedule using the ScheduleGenerator
            Console.WriteLine("\n\n=== GENERATING SCHEDULE ===\n");
            
            var algorithm = ScheduleAlgorithmFactory.Create(RuntimeSchoolSettings.CurrentAlgorithm);

            if (fixedSchedule.Assignments.Count > 0 || fixedSchedule.Warnings.Count > 0)
            {
                Console.WriteLine($"Fixed (HARD) lessons from OrarFix: {fixedSchedule.Assignments.Count} pinned.");
                foreach (var warning in fixedSchedule.Warnings.Take(20))
                {
                    Console.WriteLine($"  - {warning}");
                }

                Console.WriteLine();
            }

            if (algorithm is OrToolsScheduleAlgorithm orToolsAlgorithm)
            {
                orToolsAlgorithm.FixedAssignments = fixedSchedule.Assignments;
            }
            else if (fixedSchedule.Assignments.Count > 0)
            {
                Console.WriteLine("Note: OrarFix pins are only enforced by the Google (OR-Tools) algorithm; they were ignored for the selected engine.\n");
            }

            var generator = new ScheduleGenerator(data, algorithm);
            int candidatePoolSize = settings.ScheduleCandidatePoolSize;
            var generatedSchedules = generator.GenerateBestSchedules(settings.ScheduleExportCount, candidatePoolSize);
            var firstGeneratedSchedule = generatedSchedules.FirstOrDefault() ?? new Schedule();

            if (!firstGeneratedSchedule.IsValid)
            {
                var generationErrors = firstGeneratedSchedule.GenerationErrors.Any()
                    ? firstGeneratedSchedule.GenerationErrors
                    : firstGeneratedSchedule.GetConflicts();

                Console.WriteLine("Schedule generation stopped because the input restrictions cannot be satisfied:");
                foreach (var error in generationErrors)
                {
                    Console.WriteLine($"  - {error}");
                }

                return false;
            }

            var schedulesToExport = generatedSchedules;
            var schedule = schedulesToExport.FirstOrDefault() ?? new Schedule();
            var grade = schedule.Grade();

            Console.WriteLine($"{schedulesToExport.Count} schedule(s) generated for export. Showing the best one:");
            Console.WriteLine($"Teacher schedule holes: {grade.TeacherScheduleHoleCount}");
            foreach (var slot in schedule.TimeSlots.OrderBy(s => s.Class.Name).ThenBy(s => s.Day).ThenBy(s => s.Hour))
            {
                int clockHour = settings.GetClockHour(slot.Class, slot.Hour);
                Console.WriteLine($"  {slot.Class.Name} | {slot.Day} Period {slot.Hour} ({clockHour}:00-{clockHour + 1}:00): {slot.ClassSubject.Subject.Name} (Teacher: {slot.ClassSubject.Teacher.Name}, Room: {slot.Classroom})");
            }

            // Validate schedule
            Console.WriteLine("\n\n=== SCHEDULE VALIDATION ===\n");
            var conflicts = schedule.GetConflicts();
            
            if (conflicts.Count == 0)
            {
                Console.WriteLine("? No conflicts found!");
            }
            else
            {
                Console.WriteLine($"? Found {conflicts.Count} conflicts:");
                foreach (var conflict in conflicts)
                {
                    Console.WriteLine($"  - {conflict}");
                }
            }

            // Export to Excel
            Console.WriteLine("\n\n=== EXPORTING TO EXCEL ===\n");
            try
            {
                var exporter = ScheduleExporterFactory.Create(RuntimeSchoolSettings.CurrentExcelFormat);
                var exportBatch = new ScheduleExportBatch(exporter);
                var outputPaths = exportBatch.Export(schedulesToExport, data.Classes, RuntimeSchoolSettings.CurrentProfileName);
                Console.WriteLine($"? {outputPaths.Count} schedule(s) exported successfully to:");
                Console.WriteLine($"  {Path.GetDirectoryName(outputPaths.FirstOrDefault() ?? string.Empty)}");
                return outputPaths.Count > 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"? Error exporting to Excel: {ex.Message}");
                return false;
            }
        }

        /// <summary>A daily hour limit for the console: the number, or that there isn't one.</summary>
        private static string DescribeLimit(int? maxHoursPerDay) =>
            maxHoursPerDay?.ToString() ?? "no limit";
    }
}
