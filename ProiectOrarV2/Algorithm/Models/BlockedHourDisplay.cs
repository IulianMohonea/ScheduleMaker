namespace ProiectOrarV2.Algorithm.Models
{
    /// <summary>
    /// What a blocked hour does to the generated timetable. **Both kinds block equally** — nothing may
    /// ever be scheduled into a blocked hour, whichever this is; the difference is only whether the
    /// hour is printed once the timetable exists.
    /// </summary>
    /// <remarks>
    /// The distinction exists because the two real cases want opposite things. An hour the school
    /// simply does not teach in should read as if it were not part of the day at all. An hour taken by
    /// something that *is* an appointment — a staff meeting, a shared lab slot — should appear in the
    /// timetable so whoever reads it knows what is happening then, with the reason standing in for a
    /// lesson name.
    /// <para>
    /// <see cref="NoShow"/> is 0, so it is the default and what a block saved before this existed
    /// deserialises to: nothing that was invisible in an export becomes visible on its own.
    /// </para>
    /// </remarks>
    public enum BlockedHourDisplay
    {
        /// <summary>Not printed anywhere: the hour reads as if it were not part of the day.</summary>
        NoShow = 0,

        /// <summary>Printed in the timetable, the block's reason standing in for a lesson name.</summary>
        Show = 1,
    }
}
