using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Common contract for schedule-building engines (the legacy early-first search
    /// and the Google OR-Tools CP-SAT solver). Keeping a shared surface lets the rest
    /// of the application select an engine at runtime without caring how it works.
    /// </summary>
    public interface IScheduleAlgorithm
    {
        Schedule Generate(IEnumerable<Class> classes, IEnumerable<ClassSubject> allClassSubjects);

        List<Schedule> GenerateMany(IEnumerable<Class> classes, IEnumerable<ClassSubject> allClassSubjects, int maximumSchedules);

        List<Schedule> GenerateBestMany(
            IEnumerable<Class> classes,
            IEnumerable<ClassSubject> allClassSubjects,
            int maximumSchedules,
            int candidatePoolSize);
    }
}
