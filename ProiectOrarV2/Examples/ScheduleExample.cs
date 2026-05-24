using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Examples
{
    /// <summary>
    /// Example demonstrating how to use the school scheduling models
    /// </summary>
    public class ScheduleExample
    {
        public static void DemonstrateUsage()
        {
            // Load data
            var data = new GetData();

            Console.WriteLine("=== SCHOOL SCHEDULE DATA ===\n");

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
                Console.WriteLine($"    Max hours/day: {classEntity.MaxHoursPerDay}");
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
                Console.WriteLine($"    Max hours per day: {subject.MaxHoursPerDay}");
                Console.WriteLine($"    Min consecutive hours: {subject.MinConsecutiveHours}");
                Console.WriteLine($"    Prefer distributed: {subject.PreferDistributedSchedule}");
            }

            // Generate schedule using the ScheduleGenerator
            Console.WriteLine("\n\n=== GENERATING SCHEDULE ===\n");
            
            var generator = new ScheduleGenerator(data);
            var schedule = generator.GenerateSchedule();

            Console.WriteLine("Schedule generated:");
            foreach (var slot in schedule.TimeSlots.OrderBy(s => s.Class.Name).ThenBy(s => s.Day).ThenBy(s => s.Hour))
            {
                Console.WriteLine($"  {slot.Class.Name} | {slot.Day} Hour {slot.Hour}: {slot.ClassSubject.Subject.Name} (Teacher: {slot.ClassSubject.Teacher.Name}, Room: {slot.Classroom})");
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
                var exporter = new ScheduleExporter();
                string outputPath = exporter.ExportToExcel(schedule, data.Classes);
                Console.WriteLine($"? Schedule exported successfully to:");
                Console.WriteLine($"  {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"? Error exporting to Excel: {ex.Message}");
            }
        }
    }
}
