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
        public AlgorithmChoice Algorithm { get; set; } = AlgorithmChoice.Legacy;
        public ExcelFormat ExcelFormat { get; set; } = ExcelFormat.Legacy;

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
    }
}
