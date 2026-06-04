using Google.OrTools.Sat;
using ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers;
using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.OrToolsScheduling
{
    /// <summary>
    /// Turns a solved CP-SAT assignment into the <see cref="TimeSlot"/> list the rest of
    /// the application already understands. Each chosen block emits one TimeSlot per
    /// member class-subject for every covered period.
    /// </summary>
    internal static class OrToolsSolutionReader
    {
        public static List<TimeSlot> ReadTimeSlots(CpSolver solver, OrToolsScheduleModel model)
        {
            var days = ClassDailyLoadPlan.SchoolDays;
            var timeSlots = new List<TimeSlot>();

            foreach (var placement in model.Placements)
            {
                if (solver.Value(placement.Variable) == 0)
                {
                    continue;
                }

                var day = days[placement.DayIndex];

                for (int offset = 0; offset < placement.Block.Length; offset++)
                {
                    int period = placement.StartPeriod + offset;

                    foreach (var classSubject in placement.Block.ClassSubjects)
                    {
                        timeSlots.Add(new TimeSlot
                        {
                            ClassId = classSubject.ClassId,
                            Class = classSubject.Class,
                            ClassSubjectId = classSubject.Id,
                            ClassSubject = classSubject,
                            Day = day,
                            Hour = period,
                            Classroom = ResolveClassroom(classSubject)
                        });
                    }
                }
            }

            return timeSlots;
        }

        // Mirrors EarlyFirstScheduleAlgorithm.GetClassroom so exports look identical.
        private static string ResolveClassroom(ClassSubject classSubject)
        {
            if (!string.IsNullOrWhiteSpace(classSubject.PreferredClassroom))
            {
                return classSubject.PreferredClassroom;
            }

            if (!string.IsNullOrWhiteSpace(classSubject.SharedLessonGroupId))
            {
                return $"Room {classSubject.SharedLessonGroupId}";
            }

            int roomBase = (classSubject.ClassId * 100) + classSubject.SubjectId;
            return $"Room {roomBase}";
        }
    }
}
