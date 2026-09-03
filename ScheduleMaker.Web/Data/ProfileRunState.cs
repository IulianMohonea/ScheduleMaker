using ProiectOrarV2.Algorithm.Settings;

namespace ScheduleMaker.Web.Data
{
    /// <summary>
    /// Everything tied to one profile's "run" beyond the editable catalog: the settings the run
    /// used, the last Generate choices, and the generated/manual schedule (slots + metadata).
    /// Persisted as a single JSON blob on the profile row so a profile is one atomic snapshot and
    /// new fields can be added without a schema change.
    /// </summary>
    public class ProfileRunState
    {
        // Hour mapping + generation parameters this run was built with.
        public SchoolSettings Settings { get; set; } = new SchoolSettings();

        // Warnings raised by the Excel import that filled this profile (the class-vs-teacher hour
        // mismatches). Kept with the run because generation works from the stored catalog and no
        // longer re-imports the workbook that produced them — this is where they survive now.
        public List<string> ImportWarnings { get; set; } = new();

        // Last-used selections on the Generate page, restored when the profile is reopened.
        public SettingsProfile SettingsProfile { get; set; } = SettingsProfile.DefaultSettings;
        public ExcelFormat ExcelFormat { get; set; } = ExcelFormat.Legacy;
        // An `Algorithm` selection used to live here. There is one engine now, so a run state
        // written by an older build simply carries a property nothing reads — System.Text.Json
        // ignores it, and no profile needs repairing.

        // Schedule metadata.
        public string? ScheduleLabel { get; set; }
        public DateTime? ScheduleCreatedAt { get; set; }
        public int ScheduleScore { get; set; } = int.MaxValue;
        public bool ScheduleIsValid { get; set; }
        public List<string> ScheduleErrors { get; set; } = new();

        // The scheduled lessons (the timetable itself).
        public List<SlotState> Slots { get; set; } = new();

        // Named, restorable checkpoints of the schedule saved by the user.
        public List<ScheduleSnapshot> Snapshots { get; set; } = new();

        /// <summary>
        /// Repairs what a run state saved by an older build carries, and returns itself so a load can
        /// read <c>Deserialize(...).Repaired()</c>. Right now that is the <b>export language</b>:
        /// profiles written before Romanian became the default hold <c>"en-US"</c> in their settings
        /// blob, which is why their Excel exports came out saying "Monday" and "Room:". Nothing in the
        /// app can choose that value — the Generate page's two presets are the only writers and both
        /// are Romanian — so an English tag in a stored blob is a stale default rather than a choice,
        /// and this is where it stops following the profile around. Snapshots carry their own settings
        /// copy, so they are repaired too.
        /// </summary>
        public ProfileRunState Repaired()
        {
            Settings = RepairSettings(Settings);
            foreach (var snapshot in Snapshots)
            {
                snapshot.Settings = RepairSettings(snapshot.Settings);
            }

            return this;
        }

        private static SchoolSettings RepairSettings(SchoolSettings settings)
        {
            if (settings.Language is { } language &&
                language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                settings.Language = new SchoolSettings().Language;
            }

            return settings;
        }
    }

    /// <summary>A named saved copy of a schedule at a point in time, restorable on demand.</summary>
    public class ScheduleSnapshot
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }

        // Snapshot of the schedule's settings + metadata, mirroring ProfileRunState.
        public SchoolSettings Settings { get; set; } = new SchoolSettings();
        public string? ScheduleLabel { get; set; }
        public int ScheduleScore { get; set; } = int.MaxValue;
        public bool ScheduleIsValid { get; set; }
        public List<string> ScheduleErrors { get; set; } = new();
        public List<SlotState> Slots { get; set; } = new();
    }

    /// <summary>Storage form of a <c>TimeSlot</c> — ids only; rebuilt against the loaded graph.</summary>
    public class SlotState
    {
        public int Id { get; set; }
        public int ClassId { get; set; }
        public int ClassSubjectId { get; set; }
        public int Day { get; set; }
        public int Hour { get; set; }
        public string? Classroom { get; set; }

        // Whether the hour is a HARD pin the next run must keep — see TimeSlot.HardPinned. The run
        // state is one JSON blob, so this needed no schema change; a state written before it existed
        // simply deserializes to false, which is the same answer its Id 0 slots used to give.
        public bool HardPinned { get; set; }
    }
}
