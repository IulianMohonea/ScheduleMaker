using ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers;

namespace ProiectOrarV2.Algorithm.FixedSchedule
{
    /// <summary>
    /// Single source of truth for the OrarFix.xlsx layout, shared by the template writer
    /// and the reader so they never drift apart. Layout: one worksheet per weekday,
    /// teachers down the rows, clock hours across the columns, a filled cell holding the
    /// class taught by that teacher at that hour.
    /// </summary>
    internal static class OrarFixLayout
    {
        public const int HeaderRow = 1;        // clock-hour labels live here
        public const int TeacherColumn = 1;    // column A holds teacher names
        public const int FirstHourColumn = 2;  // first clock-hour column (B)
        public const string TeacherColumnHeader = "Profesor";

        // Day sheets are written in this order; names match the school's Romanian usage.
        public static readonly IReadOnlyList<(DayOfWeek Day, string SheetName)> Days = BuildDays();

        // Accepts the Romanian names this tool writes plus English fallbacks, case-insensitive.
        private static readonly Dictionary<string, DayOfWeek> DayByName = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Luni"] = DayOfWeek.Monday,
            ["Marti"] = DayOfWeek.Tuesday,
            ["Miercuri"] = DayOfWeek.Wednesday,
            ["Joi"] = DayOfWeek.Thursday,
            ["Vineri"] = DayOfWeek.Friday,
            ["Monday"] = DayOfWeek.Monday,
            ["Tuesday"] = DayOfWeek.Tuesday,
            ["Wednesday"] = DayOfWeek.Wednesday,
            ["Thursday"] = DayOfWeek.Thursday,
            ["Friday"] = DayOfWeek.Friday
        };

        public static bool TryGetDay(string sheetName, out DayOfWeek day)
        {
            return DayByName.TryGetValue(sheetName.Trim(), out day);
        }

        public static string FormatClockHour(int clockHour) => $"{clockHour}:00";

        // Parses "7:00", "13", "08:00" etc. back to the integer hour.
        public static bool TryParseClockHour(string text, out int clockHour)
        {
            clockHour = 0;
            string digits = new string(text.Trim().TakeWhile(char.IsDigit).ToArray());
            return int.TryParse(digits, out clockHour);
        }

        private static (DayOfWeek, string)[] BuildDays()
        {
            string[] names = { "Luni", "Marti", "Miercuri", "Joi", "Vineri" };
            var schoolDays = ClassDailyLoadPlan.SchoolDays;
            var result = new (DayOfWeek, string)[schoolDays.Length];
            for (int index = 0; index < schoolDays.Length; index++)
            {
                result[index] = (schoolDays[index], names[index]);
            }

            return result;
        }
    }
}
