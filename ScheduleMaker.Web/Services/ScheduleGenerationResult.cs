using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ScheduleMaker.Web.Services
{
    /// <summary>
    /// Everything the UI needs to render after a generation run, in place of the console output.
    /// </summary>
    public class ScheduleGenerationResult
    {
        public bool Succeeded { get; set; }

        // What the run was actually built from: counts taken off the catalog handed to the engine,
        // so the page can state the source instead of leaving the user to guess.
        public int SourceClassCount { get; set; }
        public int SourceTeacherCount { get; set; }
        public int SourceAssignmentCount { get; set; }

        public Schedule? Schedule { get; set; }
        public SchoolSettings? Settings { get; set; }

        public int GeneratedCount { get; set; }
        public int TeacherScheduleHoleCount { get; set; }

        public int FixedLessonCount { get; set; }

        // Lessons placed by hand in the Schedule editor and enforced as HARD pins.
        public int ManualFixedCount { get; set; }

        public List<string> FixedLessonWarnings { get; set; } = new();

        /// <summary>
        /// What is odd about the catalog this run was given, worked out at run time. Not the Excel
        /// import's warnings: those describe a workbook, live on the profile and are shown on the
        /// Data page.
        /// </summary>
        public List<string> CatalogWarnings { get; set; } = new();

        public List<string> Conflicts { get; set; } = new();

        public List<ScheduleSlotRow> Slots { get; set; } = new();

        public List<string> ExportedPaths { get; set; } = new();
        public string? ExportError { get; set; }
    }

    /// <summary>
    /// A single rendered lesson row, flattened for display.
    /// </summary>
    public record ScheduleSlotRow(
        string ClassName,
        DayOfWeek Day,
        int Period,
        int ClockHour,
        // Wall-clock range, e.g. "07:30-08:30" — built with the settings because the shift's ringing
        // minute is a setting, and ClockHour alone cannot express it.
        string TimeLabel,
        string Subject,
        string Teacher,
        string Classroom);
}
