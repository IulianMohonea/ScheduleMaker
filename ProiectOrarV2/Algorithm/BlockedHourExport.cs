using System.Collections.Generic;
using System.Linq;
using ProiectOrarV2.Algorithm.Localization;
using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Shared bits both exporters need to print blocked hours. Kept in one place because the two
    /// formats have to agree on what a block reads as, the same way they agree on classroom names.
    /// </summary>
    internal static class BlockedHourExport
    {
        /// <summary>
        /// Every teacher reachable from the exported classes. <c>ExportToExcel</c> is handed classes
        /// and a schedule, never a teacher list, so this is how a teacher who holds no lesson at all
        /// (blocked all week, or a partly-built manual schedule) still reaches the sheets.
        /// </summary>
        public static IReadOnlyList<Teacher> CollectTeachers(IEnumerable<Class> classes)
        {
            return classes
                .SelectMany(classEntity => classEntity.ClassSubjects)
                .Select(classSubject => classSubject.Teacher)
                .Where(teacher => teacher != null)
                .DistinctBy(teacher => teacher.Id)
                .ToList();
        }

        /// <summary>
        /// A restriction's window as printable text: <c>all day</c>, <c>8:00</c> for a single hour,
        /// or <c>8:00-12:00</c>. Bare clock hours on purpose — a restriction belongs to no class, so
        /// there is no shift whose ringing minute could be stamped on it.
        /// </summary>
        public static string FormatHours(TeacherRestriction restriction, Translations translations)
        {
            if (restriction.StartClockHour == null && restriction.EndClockHourExclusive == null)
            {
                return translations.BlockedAllDay;
            }

            int start = restriction.StartClockHour ?? 0;
            int endExclusive = restriction.EndClockHourExclusive ?? start + 1;

            return endExclusive - start <= 1
                ? $"{start}:00"
                : $"{start}:00-{endExclusive}:00";
        }

        /// <summary>The reason in brackets, or nothing when none was given.</summary>
        public static string FormatReasonSuffix(string? reason)
        {
            return string.IsNullOrWhiteSpace(reason) ? string.Empty : $" ({reason.Trim()})";
        }

        /// <summary>
        /// What a <see cref="BlockedHourDisplay.Show"/> block is printed as: its reason, which stands
        /// in for a lesson name, falling back to the localized BLOCKED label when none was typed — an
        /// empty cell would otherwise be indistinguishable from a free hour, which is the one thing a
        /// shown block must not look like.
        /// </summary>
        public static string FormatBlockName(string? reason, Translations translations)
        {
            return string.IsNullOrWhiteSpace(reason) ? translations.BlockedLabel : reason.Trim();
        }
    }
}
