using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.TeacherRestrictions
{
    public class TeacherRestrictionHelper
    {
        private readonly SchoolSettings _settings;

        public TeacherRestrictionHelper(SchoolSettings settings)
        {
            _settings = settings;
        }

        public bool CanTeach(ClassSubject classSubject, DayOfWeek day, int periodIndex)
        {
            return CanTeach(classSubject.Teacher, classSubject.Class, day, periodIndex);
        }

        // Converts a class's local period index into its wall-clock hour, accounting for the
        // class's shift starting hour. Two classes on different shifts share a clock hour when
        // their shifts overlap, even though their local period indices differ.
        public int GetClockHour(Class classEntity, int periodIndex)
        {
            return _settings.GetClockHour(classEntity, periodIndex);
        }

        public bool CanTeach(Teacher teacher, Class classEntity, DayOfWeek day, int periodIndex)
        {
            return GetRestrictionViolation(teacher, classEntity, day, periodIndex) == null;
        }

        public bool CanTeachBlock(ClassSubject classSubject, DayOfWeek day, IEnumerable<int> periodIndexes)
        {
            return periodIndexes.All(periodIndex => CanTeach(classSubject, day, periodIndex));
        }

        public int CountAvailableSchoolSlots(Teacher teacher, IEnumerable<Class> classes)
        {
            return classes
                .SelectMany(classEntity => ClassDailySlots(classEntity))
                .Where(slot => CanTeach(teacher, slot.Class, slot.Day, slot.PeriodIndex))
                .Select(slot => new
                {
                    slot.Day,
                    ClockHour = _settings.GetClockHour(slot.Class, slot.PeriodIndex)
                })
                .Distinct()
                .Count();
        }

        public int CountAvailableClassSubjectSlots(ClassSubject classSubject)
        {
            return ClassDailySlots(classSubject.Class)
                .Count(slot => CanTeach(classSubject, slot.Day, slot.PeriodIndex));
        }

        public int CountAvailableClassSubjectDays(ClassSubject classSubject)
        {
            return ClassDailySlots(classSubject.Class)
                .Where(slot => CanTeach(classSubject, slot.Day, slot.PeriodIndex))
                .Select(slot => slot.Day)
                .Distinct()
                .Count();
        }

        public string? GetRestrictionViolation(ClassSubject classSubject, DayOfWeek day, int periodIndex)
        {
            return GetRestrictionViolation(classSubject.Teacher, classSubject.Class, day, periodIndex);
        }

        /// <summary>
        /// Why this class may not be taught at all in the given period, or <c>null</c> when it may.
        /// Independent of who would teach it — a blocked class hour blocks every subject.
        /// </summary>
        public string? GetClassBlockViolation(Class classEntity, DayOfWeek day, int periodIndex)
        {
            var block = classEntity.BlockedSlots.FirstOrDefault(slot => slot.Blocks(day, periodIndex));
            if (block == null)
            {
                return null;
            }

            int clockHour = _settings.GetClockHour(classEntity, periodIndex);
            string where = $"{classEntity.Name} is blocked on {day} at {clockHour}:00";

            return string.IsNullOrWhiteSpace(block.Reason) ? where : $"{where} ({block.Reason})";
        }

        public string? GetRestrictionViolation(Teacher teacher, Class classEntity, DayOfWeek day, int periodIndex)
        {
            int clockHour = _settings.GetClockHour(classEntity, periodIndex);

            // A class-level block is checked here too, so every caller that already asks "can this
            // lesson go in this slot?" — the model builder, Schedule.GetConflicts and the web
            // editor — honours it without a second hook.
            string? classBlock = GetClassBlockViolation(classEntity, day, periodIndex);
            if (classBlock != null)
            {
                return classBlock;
            }

            if (teacher.UnavailableDays.Contains(day))
            {
                return $"unavailable on {day}";
            }

            if (teacher.UnavailableHours.Contains(periodIndex))
            {
                return $"unavailable during period {periodIndex}";
            }

            var blockedRule = teacher.Restrictions
                .FirstOrDefault(restriction => restriction.Blocks(day, clockHour));

            return blockedRule == null
                ? null
                : BuildRuleDescription(blockedRule, $"no teaching on {day} at {clockHour}:00");
        }

        public static TeacherRestriction NoTeachingIn(DayOfWeek day, string? reason = null)
        {
            return new TeacherRestriction
            {
                Day = day,
                Reason = reason ?? $"No teaching on {day}"
            };
        }

        /// <summary>
        /// One blocked clock hour — what the schedule editor's "block this hour" writes. Clock
        /// hours, not periods: a teacher can hold a morning and an afternoon class, so the same
        /// period means two different times to them.
        /// </summary>
        /// <remarks>
        /// Unlike the two <c>NoTeachingIn</c> overloads this leaves a blank reason blank instead of
        /// substituting a generated sentence: the reason is the user's own optional note, and the
        /// editor has to be able to tell "no reason given" from one it wrote itself. Engine messages
        /// still read well — <c>BuildRuleDescription</c> supplies the fallback at display time.
        /// </remarks>
        public static TeacherRestriction NoTeachingAt(
            DayOfWeek day,
            int clockHour,
            string? reason = null,
            BlockedHourDisplay display = BlockedHourDisplay.NoShow)
        {
            return new TeacherRestriction
            {
                Day = day,
                StartClockHour = clockHour,
                EndClockHourExclusive = clockHour + 1,
                Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
                Display = display,
            };
        }

        public static TeacherRestriction NoTeachingIn(
            DayOfWeek day,
            int startClockHour,
            int endClockHourExclusive,
            string? reason = null)
        {
            return new TeacherRestriction
            {
                Day = day,
                StartClockHour = startClockHour,
                EndClockHourExclusive = endClockHourExclusive,
                Reason = reason ?? $"No teaching on {day} from {startClockHour}:00 until before {endClockHourExclusive}:00"
            };
        }

        private static string BuildRuleDescription(TeacherRestriction restriction, string fallback)
        {
            return string.IsNullOrWhiteSpace(restriction.Reason) ? fallback : restriction.Reason;
        }

        /// <summary>
        /// Every (day, period) cell a class could be taught in — the periods of its
        /// <see cref="SchoolSettings.GetDayWindow"/>, which is its shift's share of the day narrowed
        /// again by its own daily limit if it set one. Instance rather than static because that is a
        /// settings question.
        /// </summary>
        private IEnumerable<(Class Class, DayOfWeek Day, int PeriodIndex)> ClassDailySlots(Class classEntity)
        {
            var window = _settings.GetDayWindow(classEntity);

            foreach (var day in GetSchoolDays())
            {
                foreach (int periodIndex in window.Periods())
                {
                    yield return (classEntity, day, periodIndex);
                }
            }
        }

        private static IEnumerable<DayOfWeek> GetSchoolDays()
        {
            yield return DayOfWeek.Monday;
            yield return DayOfWeek.Tuesday;
            yield return DayOfWeek.Wednesday;
            yield return DayOfWeek.Thursday;
            yield return DayOfWeek.Friday;
        }
    }

}
