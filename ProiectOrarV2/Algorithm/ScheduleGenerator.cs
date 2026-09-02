using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.OrToolsScheduling;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Generates schedules from a catalog: a thin front for
    /// <see cref="OrToolsScheduleAlgorithm"/> that remembers the data and lets a caller ask for the
    /// whole school or a subset of its classes.
    /// </summary>
    /// <remarks>
    /// This used to pick between two engines through an <c>IScheduleAlgorithm</c> seam. There is one
    /// engine now, so the seam is gone and the concrete type is exposed — which is what the callers
    /// wanted anyway: they all had to downcast to hand over
    /// <see cref="OrToolsScheduleAlgorithm.FixedAssignments"/>.
    /// </remarks>
    public class ScheduleGenerator
    {
        private readonly GetData _data;
        private readonly OrToolsScheduleAlgorithm _algorithm;

        public ScheduleGenerator(GetData data)
            : this(data, new OrToolsScheduleAlgorithm())
        {
        }

        public ScheduleGenerator(GetData data, OrToolsScheduleAlgorithm algorithm)
        {
            _data = data;
            _algorithm = algorithm;
        }

        /// <summary>The engine, so a caller can set the HARD pins or the time budget.</summary>
        public OrToolsScheduleAlgorithm Algorithm => _algorithm;

        /// <summary>The pre-placed lessons the solver must keep. Empty means fully automatic.</summary>
        public IReadOnlyList<FixedAssignment> FixedAssignments
        {
            get => _algorithm.FixedAssignments;
            set => _algorithm.FixedAssignments = value;
        }

        /// <summary>Generates a complete schedule for all classes.</summary>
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

        /// <summary>Generates a schedule for one class only.</summary>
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

        /// <summary>Generates a schedule for specific classes.</summary>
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
            return _algorithm.GenerateBestMany(classes, _data.ClassSubjects, maximumSchedules, candidatePoolSize);
        }

        /// <summary>The data used by this generator.</summary>
        public GetData Data => _data;
    }
}
