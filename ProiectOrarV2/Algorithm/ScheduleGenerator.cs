using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Generates schedules from class and subject data
    /// </summary>
    public class ScheduleGenerator
    {
        private readonly GetData _data;
        private int _timeSlotIdCounter = 1;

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
            var schedule = new Schedule();
            _timeSlotIdCounter = 1;

            foreach (var classEntity in _data.Classes)
            {
                ScheduleClass(schedule, classEntity);
            }

            return schedule;
        }

        /// <summary>
        /// Generates a schedule for a specific class only
        /// </summary>
        /// <param name="classEntity">The class to schedule</param>
        /// <returns>A schedule with only that class scheduled</returns>
        public Schedule GenerateScheduleForClass(Class classEntity)
        {
            var schedule = new Schedule();
            _timeSlotIdCounter = 1;

            ScheduleClass(schedule, classEntity);

            return schedule;
        }

        /// <summary>
        /// Generates a schedule for specific classes
        /// </summary>
        /// <param name="classes">The classes to schedule</param>
        /// <returns>A schedule with the specified classes scheduled</returns>
        public Schedule GenerateScheduleForClasses(IEnumerable<Class> classes)
        {
            var schedule = new Schedule();
            _timeSlotIdCounter = 1;

            foreach (var classEntity in classes)
            {
                ScheduleClass(schedule, classEntity);
            }

            return schedule;
        }

        /// <summary>
        /// Schedules all subjects for a specific class
        /// </summary>
        private void ScheduleClass(Schedule schedule, Class classEntity)
        {
            var classSubjects = _data.ClassSubjects
                .Where(cs => cs.ClassId == classEntity.Id)
                .ToList();

            // Calculate starting hour offset based on class to avoid conflicts
            int baseHour = GetBaseHourForClass(classEntity);

            foreach (var classSubject in classSubjects)
            {
                ScheduleClassSubject(schedule, classEntity, classSubject, baseHour);
            }
        }

        /// <summary>
        /// Schedules a specific subject for a class
        /// </summary>
        private void ScheduleClassSubject(Schedule schedule, Class classEntity, ClassSubject classSubject, int baseHour)
        {
            int hoursScheduled = 0;
            int currentDay = 0;
            int currentHour = baseHour;
            int maxHoursPerDay = classSubject.Subject.MaxHoursPerDay;
            int hoursScheduledToday = 0;

            while (hoursScheduled < classSubject.NumberOfHoursPerWeek)
            {
                DayOfWeek day = GetDayOfWeek(currentDay);

                // Check if we can add more hours for this subject today
                if (hoursScheduledToday >= maxHoursPerDay)
                {
                    // Move to next day
                    currentDay++;
                    hoursScheduledToday = 0;
                    currentHour = baseHour;
                    continue;
                }

                // Check if slot is available (no conflicts)
                if (!HasConflict(schedule, classEntity.Id, classSubject.TeacherId, day, currentHour))
                {
                    schedule.TimeSlots.Add(new TimeSlot
                    {
                        Id = _timeSlotIdCounter++,
                        ClassId = classEntity.Id,
                        Class = classEntity,
                        ClassSubjectId = classSubject.Id,
                        ClassSubject = classSubject,
                        Day = day,
                        Hour = currentHour,
                        Classroom = GetClassroom(classSubject)
                    });

                    hoursScheduled++;
                    hoursScheduledToday++;
                    classSubject.ScheduledHours++;
                }

                // Move to next slot
                currentHour++;
                if (currentHour > classEntity.MaxHoursPerDay)
                {
                    currentDay++;
                    currentHour = baseHour;
                    hoursScheduledToday = 0;
                }

                // Safety: prevent infinite loop (max 50 attempts per hour)
                if (currentDay > 25)
                {
                    Console.WriteLine($"Warning: Could not fully schedule {classSubject.Subject.Name} for {classEntity.Name}. Scheduled {hoursScheduled}/{classSubject.NumberOfHoursPerWeek} hours.");
                    break;
                }
            }
        }

        /// <summary>
        /// Checks if there's a conflict at the given day/hour
        /// </summary>
        private bool HasConflict(Schedule schedule, int classId, int teacherId, DayOfWeek day, int hour)
        {
            return schedule.TimeSlots.Any(ts =>
                ts.Day == day &&
                ts.Hour == hour &&
                (ts.ClassId == classId || ts.ClassSubject.TeacherId == teacherId));
        }

        /// <summary>
        /// Gets the day of week from a day index (0 = Monday, 4 = Friday, wraps around)
        /// </summary>
        private DayOfWeek GetDayOfWeek(int dayIndex)
        {
            // Monday = 1, so we add 1 to get correct DayOfWeek
            return (DayOfWeek)((dayIndex % 5) + 1);
        }

        /// <summary>
        /// Gets a base hour for a class to help distribute lessons and avoid conflicts
        /// </summary>
        private int GetBaseHourForClass(Class classEntity)
        {
            // Distribute classes across different starting hours
            return (classEntity.Id % 3) + 1;
        }

        /// <summary>
        /// Gets a classroom assignment for a subject
        /// </summary>
        private string GetClassroom(ClassSubject classSubject)
        {
            // Simple room assignment based on class and subject
            int roomBase = (classSubject.ClassId * 100) + classSubject.SubjectId;
            return $"Room {roomBase}";
        }

        /// <summary>
        /// Gets the data used by this generator
        /// </summary>
        public GetData Data => _data;
    }
}
