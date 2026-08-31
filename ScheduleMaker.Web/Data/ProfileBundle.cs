using System.Text;
using System.Text.Json;

namespace ScheduleMaker.Web.Data
{
    /// <summary>
    /// A whole profile in portable form — the catalog rows plus the <see cref="ProfileRunState"/> —
    /// written as one JSON file that can be carried to another computer and imported there. The file
    /// deliberately mirrors the stored rows so a new column flows into it without a second mapping to
    /// keep in sync; the rows' <c>ProfileId</c> is a storage detail with no meaning in a bundle, so it
    /// is zeroed on export and stamped with the target profile on import.
    /// </summary>
    public class ProfileBundle
    {
        /// <summary>Bumped when the shape changes; an import refuses anything newer than it reads.</summary>
        public const int CurrentVersion = 1;

        private const string AppMarker = "ScheduleMaker";

        // Indented so the file stays readable/diffable; case-insensitive on read so a hand-edited
        // file with camelCase names still loads.
        private static readonly JsonSerializerOptions FileOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
        };

        public int Version { get; set; } = CurrentVersion;
        public string App { get; set; } = AppMarker;
        public DateTime ExportedAt { get; set; } = DateTime.Now;

        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }

        // Hour settings, Generate choices, the schedule and its snapshots. The schedule parts are
        // empty when the export deliberately carried only the inputs.
        public ProfileRunState RunState { get; set; } = new();

        public List<TeacherEntity> Teachers { get; set; } = new();
        public List<ClassEntity> Classes { get; set; } = new();
        public List<SubjectEntity> Subjects { get; set; } = new();
        public List<ClassSubjectEntity> ClassSubjects { get; set; } = new();

        public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, FileOptions);

        /// <summary>
        /// Parse an exported file. Throws <see cref="InvalidDataException"/> with a message meant for
        /// the user when the file is not a bundle this build can read.
        /// </summary>
        public static async Task<ProfileBundle> ReadAsync(Stream stream, CancellationToken ct = default)
        {
            ProfileBundle? bundle;
            try
            {
                bundle = await JsonSerializer.DeserializeAsync<ProfileBundle>(stream, FileOptions, ct);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"Not a valid profile file — {ex.Message}");
            }

            if (bundle is null)
            {
                throw new InvalidDataException("The file is empty.");
            }

            if (!string.Equals(bundle.App, AppMarker, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("This file was not exported by School Schedule Maker.");
            }

            if (bundle.Version > CurrentVersion)
            {
                throw new InvalidDataException(
                    $"The file was exported by a newer version (format {bundle.Version}; this build reads {CurrentVersion}).");
            }

            bundle.Normalize();
            return bundle;
        }

        /// <summary>A safe download name, e.g. <c>2025-2026-Draft.schedulemaker.json</c>.</summary>
        public string SuggestedFileName()
        {
            // Anything that is not a letter or digit becomes a single dash, so "2023 - 2024 test"
            // reads as "2023-2024-test" rather than "2023---2024-test".
            var safe = new StringBuilder();
            foreach (char c in Name.Trim())
            {
                if (char.IsLetterOrDigit(c))
                {
                    safe.Append(c);
                }
                else if (safe.Length > 0 && safe[^1] != '-')
                {
                    safe.Append('-');
                }
            }

            string stem = safe.ToString().Trim('-');
            return string.IsNullOrEmpty(stem)
                ? "profile.schedulemaker.json"
                : $"{stem}.schedulemaker.json";
        }

        /// <summary>Short summary of what an imported file holds, shown before/after the import.</summary>
        public string Describe() =>
            $"{Teachers.Count} teachers, {Classes.Count} classes, {Subjects.Count} subjects, " +
            $"{ClassSubjects.Count} assignments" +
            (RunState.Slots.Count > 0 ? $", a schedule of {RunState.Slots.Count} lessons" : ", no schedule") +
            (RunState.Snapshots.Count > 0 ? $" and {RunState.Snapshots.Count} snapshot(s)" : string.Empty);

        // A file may legitimately omit sections, and an explicit JSON null would otherwise leave a
        // null list for the import to trip over.
        private void Normalize()
        {
            Teachers ??= new();
            Classes ??= new();
            Subjects ??= new();
            ClassSubjects ??= new();
            RunState ??= new();
            RunState.Settings ??= new();
            RunState.ScheduleErrors ??= new();
            RunState.Slots ??= new();
            RunState.Snapshots ??= new();
        }
    }
}
