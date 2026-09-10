namespace ScheduleMaker.Web.Data
{
    /// <summary>
    /// A named, fully isolated saved dataset ("Profile" in the UI). Every other row carries a
    /// <c>ProfileId</c> so switching profiles swaps the entire working set.
    /// </summary>
    public class DataProfileEntity
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }

        // Serialized ProfileRunState: settings, Generate choices and the schedule for this run.
        public string RunStateJson { get; set; } = "{}";
    }

    // The entities below are flat rows: no EF navigation/relations are configured. The mapper
    // (ProfileRepository) rebuilds the in-memory object graph from these, the same way the rest of
    // the app wires up the navigation collections. Each uses a composite key (ProfileId, Id) where
    // Id is the app-assigned domain id, scoped within a profile.

    public class TeacherEntity
    {
        public int ProfileId { get; set; }
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;

        // The school's own identifier for the teacher; empty = not given, and not unique. Added
        // after the first release, so SchemaUpgrade.AddedColumns carries it onto databases created
        // before it — and it began life as an INTEGER, so SchemaUpgrade.RetypedColumns rebuilds it
        // as TEXT on a database that got that first shape.
        public string ExternalId { get; set; } = string.Empty;
        public bool IsLocked { get; set; }

        // List<DayOfWeek> / List<int> / List<TeacherRestriction> serialized as JSON to avoid extra
        // tables (these are small, read-as-a-whole constraint lists).
        public string UnavailableDaysJson { get; set; } = "[]";
        public string UnavailableHoursJson { get; set; } = "[]";
        public string RestrictionsJson { get; set; } = "[]";
    }

    public class ClassEntity
    {
        public int ProfileId { get; set; }
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Profile { get; set; } = string.Empty;
        public bool IsMorningShift { get; set; }

        // Null = no daily limit, which is the default. On a database created while this column was
        // NOT NULL, SchemaUpgrade rebuilds it — see SchemaUpgrade.NullableColumns.
        public int? MaxHoursPerDay { get; set; }

        // List<ClassBlockedSlot> as JSON, for the same reason the teacher's constraint lists are:
        // small, read as a whole, and not worth a table. The hours this class may not be taught in.
        public string BlockedSlotsJson { get; set; } = "[]";
    }

    public class SubjectEntity
    {
        public int ProfileId { get; set; }
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;

        // Null = no daily limit; see the note on ClassEntity.
        public int? MaxHoursPerDay { get; set; }
        public int MinConsecutiveHours { get; set; }
        public bool PreferDistributedSchedule { get; set; }
    }

    public class ClassSubjectEntity
    {
        public int ProfileId { get; set; }
        public int Id { get; set; }
        public int ClassId { get; set; }
        public int SubjectId { get; set; }
        public int TeacherId { get; set; }
        public int NumberOfHoursPerWeek { get; set; }
        public string? ParallelGroupId { get; set; }
        public string? SharedLessonGroupId { get; set; }
        public string? SynchronizedScheduleGroupId { get; set; }
        public string? DisplayAlias { get; set; }
        public string? PreferredClassroom { get; set; }
        public int ScheduledHours { get; set; }
    }
}
