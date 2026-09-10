using System.Globalization;

namespace ProiectOrarV2.Algorithm.Models
{
    public class Teacher
    {
        public int Id { get; set; }
        public string Name { get; set; }

        // The school's own identifier for the teacher (a catalog or payroll code, say). Free
        // TEXT, because a school's codes are not arithmetic: "07", "A12" and "1-b" are all things
        // a register holds, and an int silently ate the leading zero. Empty = not given, the
        // default. NOT unique: several teachers may share one. Its only job is ordering — see
        // ByExternalIdThenName below; no constraint, no lookup and no rule reads it.
        public string ExternalId { get; set; } = string.Empty;

        /// <summary>
        /// <b>The one order teachers are listed in</b>: <see cref="ExternalId"/> first, then the
        /// name, case-insensitively, because an id may be shared by several teachers. Everything
        /// that shows teachers in sequence sorts with this: the web catalog
        /// (<c>SchoolDataService.TeacherComparer</c> is this comparer), the schedule editor's
        /// dropdowns and row list, and the teacher sheets of both Excel exports
        /// (<c>UnireaScheduleLayout.BuildTeacherOrder</c>, <c>ScheduleExporter</c>). Sort a new
        /// teacher list with this rather than by name, or that list will disagree with the others.
        /// </summary>
        public static readonly IComparer<Teacher> ByExternalIdThenName = Comparer<Teacher>.Create(
            (a, b) =>
            {
                int byExternalId = CompareExternalIds(a.ExternalId, b.ExternalId);
                return byExternalId != 0
                    ? byExternalId
                    : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

        /// <summary>
        /// Two <see cref="ExternalId"/>s in the order a person reading a numbered staff list
        /// expects: the unnumbered first, then whole numbers <b>by value</b> — plain text order
        /// puts "10" before "2", which is the whole reason this is not a bare
        /// <see cref="string.Compare(string, string, StringComparison)"/> — then anything with a
        /// letter in it, alphabetically. "07" and "7" are therefore the same id, and equal ids fall
        /// through to the name, which is the point of the field not being unique.
        /// </summary>
        private static int CompareExternalIds(string? left, string? right)
        {
            string a = left?.Trim() ?? string.Empty;
            string b = right?.Trim() ?? string.Empty;

            if (a.Length == 0 || b.Length == 0)
            {
                return a.Length == b.Length ? 0 : (a.Length == 0 ? -1 : 1);
            }

            bool aIsNumber = long.TryParse(a, NumberStyles.Integer, CultureInfo.InvariantCulture, out long aValue);
            bool bIsNumber = long.TryParse(b, NumberStyles.Integer, CultureInfo.InvariantCulture, out long bValue);

            if (aIsNumber && bIsNumber)
            {
                return aValue.CompareTo(bValue);
            }

            // A plain number comes before a code that is not one; two codes compare as text.
            return aIsNumber != bIsNumber
                ? (aIsNumber ? -1 : 1)
                : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // Tracks if teacher is assigned to specific time slots (locked schedule)
        public bool IsLocked { get; set; } = false;

        // Days when teacher is unavailable (optional constraint)
        public List<DayOfWeek> UnavailableDays { get; set; } = new List<DayOfWeek>();

        // Time slots when teacher is unavailable (optional constraint)
        public List<int> UnavailableHours { get; set; } = new List<int>();

        // Granular blocked teaching windows. By default all days and hours are available.
        public List<TeacherRestriction> Restrictions { get; set; } = new List<TeacherRestriction>();

        // Navigation property - which subjects this teacher teaches
        public List<ClassSubject> ClassSubjects { get; set; } = new List<ClassSubject>();
    }
}
