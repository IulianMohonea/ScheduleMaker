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
        /// Parse an exported file. Throws <see cref="ProfileBundleException"/> — carrying a
        /// translation key for the page to render — when the file is not a bundle this build reads.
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
                throw new ProfileBundleException("bundle.err.invalidJson", ex.Message);
            }

            if (bundle is null)
            {
                throw new ProfileBundleException("bundle.err.empty");
            }

            if (!string.Equals(bundle.App, AppMarker, StringComparison.OrdinalIgnoreCase))
            {
                throw new ProfileBundleException("bundle.err.wrongApp");
            }

            if (bundle.Version > CurrentVersion)
            {
                throw new ProfileBundleException("bundle.err.newerVersion", bundle.Version, CurrentVersion);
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

        /// <summary>
        /// Counts a page needs to summarise what an imported file holds. The sentence itself is built
        /// on the page (keys <c>bundle.counts</c>…) so it can be shown in the viewer's language.
        /// </summary>
        public (int Teachers, int Classes, int Subjects, int Assignments, int Lessons, int Snapshots) Counts() =>
            (Teachers.Count, Classes.Count, Subjects.Count, ClassSubjects.Count,
             RunState.Slots.Count, RunState.Snapshots.Count);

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
            RunState.ImportWarnings ??= new();
            RunState.ScheduleErrors ??= new();
            RunState.Slots ??= new();
            RunState.Snapshots ??= new();
        }
    }
}
