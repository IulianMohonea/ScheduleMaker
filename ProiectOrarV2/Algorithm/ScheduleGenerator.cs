using ProiectOrarV2.Algorithm.ConstraintScheduling;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.ScheduleSelection;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Generates schedules from class and subject data
    /// </summary>
    public class ScheduleGenerator
    {
        private readonly GetData _data;
        private readonly EarlyFirstScheduleAlgorithm _algorithm = new EarlyFirstScheduleAlgorithm();
        private readonly ScheduleCandidateSelector _candidateSelector = new ScheduleCandidateSelector();

        public ScheduleGenerator(GetData data)
        {
            _data = data;
        }

        /// <summary>
        /// Generates a complete schedule for all classes
        /// </summary>
        /// <returns>A schedule with all classes scheduled</returns>
        public Schedule GenerateSchedule()
        {
            return _algorithm.Generate(_data.Classes, _data.ClassSubjects);
        }

        public List<Schedule> GenerateSchedules(int maximumSchedules)
        {
            return _algorithm.GenerateMany(_data.Classes, _data.ClassSubjects, maximumSchedules);
        }

        public List<Schedule> GenerateBestSchedules(int maximumSchedules, int candidatePoolSize)
        {
            return GenerateBestSchedulesForClasses(_data.Classes, maximumSchedules, candidatePoolSize);
        }

        /// <summary>
        /// Generates a schedule for a specific class only
        /// </summary>
        /// <param name="classEntity">The class to schedule</param>
        /// <returns>A schedule with only that class scheduled</returns>
        public Schedule GenerateScheduleForClass(Class classEntity)
        {
            return _algorithm.Generate(new[] { classEntity }, _data.ClassSubjects);
        }

        public List<Schedule> GenerateSchedulesForClass(Class classEntity, int maximumSchedules)
        {
            return _algorithm.GenerateMany(new[] { classEntity }, _data.ClassSubjects, maximumSchedules);
        }

        public List<Schedule> GenerateBestSchedulesForClass(Class classEntity, int maximumSchedules, int candidatePoolSize)
        {
            return GenerateBestSchedulesForClasses(new[] { classEntity }, maximumSchedules, candidatePoolSize);
        }

        /// <summary>
        /// Generates a schedule for specific classes
        /// </summary>
        /// <param name="classes">The classes to schedule</param>
        /// <returns>A schedule with the specified classes scheduled</returns>
        public Schedule GenerateScheduleForClasses(IEnumerable<Class> classes)
        {
            return _algorithm.Generate(classes, _data.ClassSubjects);
        }

        public List<Schedule> GenerateSchedulesForClasses(IEnumerable<Class> classes, int maximumSchedules)
        {
            return _algorithm.GenerateMany(classes, _data.ClassSubjects, maximumSchedules);
        }

        public List<Schedule> GenerateBestSchedulesForClasses(IEnumerable<Class> classes, int maximumSchedules, int candidatePoolSize)
        {
            if (maximumSchedules <= 0)
            {
                return new List<Schedule>();
            }

            int resolvedCandidatePoolSize = Math.Max(maximumSchedules, candidatePoolSize);
            var candidates = _algorithm.GenerateMany(classes, _data.ClassSubjects, resolvedCandidatePoolSize);

            return _candidateSelector.SelectForExport(candidates, maximumSchedules);
        }

        /// <summary>
        /// Gets the data used by this generator
        /// </summary>
        public GetData Data => _data;
    }
}
