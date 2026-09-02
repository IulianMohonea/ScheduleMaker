using Google.OrTools.Sat;
using ProiectOrarV2.Algorithm.Classrooms;
using ProiectOrarV2.Algorithm.Scheduling;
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
                            Classroom = ResolveChosenRoom(solver, model, classSubject, placement.DayIndex, period)
                        });
                    }
                }
            }

            return timeSlots;
        }

        /// <summary>
        /// The room this lesson was actually put in. A lesson whose catalog row names one room is
        /// stamped with it; one that names several is taught in <b>one</b> of them, chosen by the
        /// solver, so the claim that came back true is the answer. Falling back to
        /// <see cref="ClassroomHelper.ResolveLabel"/> covers a lesson the catalog gives no room,
        /// which is also what the web editor's <c>Place</c> stamps.
        /// </summary>
        private static string ResolveChosenRoom(
            CpSolver solver, OrToolsScheduleModel model, ClassSubject classSubject, int dayIndex, int period)
        {
            var rooms = ClassroomHelper.GetOccupiedRooms(classSubject);
            if (rooms.Count <= 1)
            {
                return ClassroomHelper.ResolveLabel(classSubject);
            }

            string owner = string.IsNullOrWhiteSpace(classSubject.SharedLessonGroupId)
                ? $"c{classSubject.ClassId}"
                : $"s{classSubject.SharedLessonGroupId}";

            foreach (string room in rooms)
            {
                var key = new RoomClaimKey(room.ToUpperInvariant(), dayIndex, period, owner);
                if (model.RoomClaims.TryGetValue(key, out var claim) && solver.Value(claim) != 0)
                {
                    return room;
                }
            }

            return ClassroomHelper.ResolveLabel(classSubject);
        }
    }
}
