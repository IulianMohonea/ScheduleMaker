namespace ProiectOrarV2.Algorithm.ScheduleGrading
{
    public static class ScheduleGradingSettings
    {
        public static string[] HardSubjectNameParts { get; set; } =
        {
            "Matematica",
            "Romana"
        };

        public static int HardSubjectLateStartHour { get; set; } = 4;
        public static int HardSubjectLatePenaltyPerPeriod { get; set; } = 1;

        /// <summary>
        /// Whether a subject counts as "hard" — the one place that question is answered, so the
        /// grader and the solver's objective cannot drift apart. Matching is a case-insensitive
        /// <b>substring</b> of <see cref="HardSubjectNameParts"/>.
        /// </summary>
        /// <remarks>
        /// ⚠️ Imported data names subjects by code (<c>MAT</c>, <c>ROM</c>) while the default parts
        /// are full words, so this returns false for every real assignment and the penalty is
        /// effectively 0 there. Add the codes to <see cref="HardSubjectNameParts"/> to switch it on —
        /// but mind the substring match: <c>"MAT"</c> also matches <c>INFORMATICA</c>.
        /// </remarks>
        public static bool IsHardSubject(string? subjectName)
        {
            return !string.IsNullOrWhiteSpace(subjectName)
                && HardSubjectNameParts.Any(namePart =>
                    subjectName.Contains(namePart, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Cost per period a class's day starts after the first hour its shift allows. Both ends of
        /// the shift are <b>hard</b> (a morning class starts at 07:30 or 08:30, an afternoon one at
        /// 11:30 or later); within what remains, this is what makes it start as early as it can.
        /// </summary>
        /// <remarks>
        /// A preference, not a rule, and the only soft term above the teacher gaps. Nothing else
        /// competes with it any more: room sharing became a hard constraint, so the solver cannot buy
        /// room comfort with a late start — it either fits or generation says which room does not.
        /// </remarks>
        public static int LateDayStartPenaltyPerPeriod { get; set; } = 10;
    }
}
