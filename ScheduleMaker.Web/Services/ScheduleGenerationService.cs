using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.OrToolsScheduling;
using ProiectOrarV2.Algorithm.ScheduleGrading;
using ProiectOrarV2.Algorithm.Settings;

namespace ScheduleMaker.Web.Services
{
    /// <summary>
    /// Web-facing wrapper around the same pipeline the console <c>ScheduleExample.DemonstrateUsage</c>
    /// runs: pick a settings profile / algorithm / Excel format, generate the best schedules from the
    /// caller's catalog, validate them and (optionally) export to Excel. Instead of writing to the
    /// console it returns a structured <see cref="ScheduleGenerationResult"/> the UI can render.
    /// </summary>
    public class ScheduleGenerationService
    {
        private readonly ScheduleStateService _scheduleState;

        public ScheduleGenerationService(ScheduleStateService scheduleState)
        {
            _scheduleState = scheduleState;
        }

        /// <param name="data">
        /// The catalog to schedule — the active profile's own data (what the editor pages show and
        /// what an Excel import loaded into it), <b>not</b> a workbook re-read from disk. It must be
        /// a private copy: the engines mutate <c>ClassSubject.ScheduledHours</c> in place, so handing
        /// over the live graph would corrupt what the UI is bound to. See
        /// <see cref="SchoolDataService.CloneDataForGeneration"/>.
        /// </param>
        /// <param name="settings">
        /// The active profile's <b>saved</b> settings, not a freshly loaded preset — a preset is only
        /// the suggestion the Settings page starts from, and generation has to honour what the user
        /// then edited and saved (shift hours and all).
        /// </param>
        public ScheduleGenerationResult Generate(
            GetData data,
            SchoolSettings settings,
            SettingsProfile profile,
            AlgorithmChoice algorithm,
            ExcelFormat excelFormat,
            bool exportToExcel)
        {
            // Mirror the console selectors: they set the same static runtime state before generating.
            RuntimeSchoolSettings.Current = settings;
            RuntimeSchoolSettings.CurrentProfile = profile;
            RuntimeSchoolSettings.CurrentAlgorithm = algorithm;
            RuntimeSchoolSettings.CurrentExcelFormat = excelFormat;

            if (data.Classes.Count == 0 || data.ClassSubjects.Count == 0)
            {
                // Nothing to schedule. Say so instead of quietly generating a timetable for data the
                // user never loaded, which is what falling back to a workbook path used to do.
                return new ScheduleGenerationResult
                {
                    Succeeded = false,
                    Conflicts = { "gen.error.noData" },
                };
            }

            var fixedSchedule = new FixedScheduleReader().Read(
                DataPathResolver.Resolve(settings.OrarFixExcelPath), data, settings);

            // Treat everything placed by hand in the Schedule editor as HARD pins the solver
            // must keep. They are matched by class/subject/teacher name rather than id, which also
            // covers a schedule carried over from a catalog whose ids have since been rebuilt.
            var (manualPins, manualWarnings) = BuildManualPins(_scheduleState.Current, data, settings);

            var allFixedWarnings = fixedSchedule.Warnings.Concat(manualWarnings).ToList();
            if (manualPins.Count > 0 && algorithm != AlgorithmChoice.Google)
            {
                // A UiStrings key, not a sentence: this service is a singleton shared by every tab,
                // so the Generate page resolves it in the viewer's language (UiPreferences.TOrSelf).
                allFixedWarnings.Add("gen.warn.manualPinsLegacy");
            }

            var engine = ScheduleAlgorithmFactory.Create(algorithm);
            if (engine is OrToolsScheduleAlgorithm orToolsAlgorithm)
            {
                orToolsAlgorithm.FixedAssignments = fixedSchedule.Assignments.Concat(manualPins).ToList();
            }

            var generator = new ScheduleGenerator(data, engine);
            var schedules = generator.GenerateBestSchedules(
                settings.ScheduleExportCount, settings.ScheduleCandidatePoolSize);

            var best = schedules.FirstOrDefault() ?? new Schedule();

            var result = new ScheduleGenerationResult
            {
                ImportWarnings = data.ImportWarnings.ToList(),
                FixedLessonCount = fixedSchedule.Assignments.Count,
                ManualFixedCount = manualPins.Count,
                FixedLessonWarnings = allFixedWarnings,
                GeneratedCount = schedules.Count,
                SourceClassCount = data.Classes.Count,
                SourceTeacherCount = data.Teachers.Count,
                SourceAssignmentCount = data.ClassSubjects.Count,
            };

            if (!best.IsValid)
            {
                result.Succeeded = false;
                result.Conflicts = best.GenerationErrors.Any()
                    ? best.GenerationErrors.ToList()
                    : best.GetConflicts();
                return result;
            }

            result.Succeeded = true;
            result.Schedule = best;
            result.Settings = settings;
            result.Conflicts = best.GetConflicts();
            result.TeacherScheduleHoleCount = best.Grade().TeacherScheduleHoleCount;
            result.Slots = BuildSlotRows(best, settings);

            if (exportToExcel)
            {
                try
                {
                    var exporter = ScheduleExporterFactory.Create(excelFormat);
                    var exportBatch = new ScheduleExportBatch(exporter);
                    var outputPaths = exportBatch.Export(
                        schedules, data.Classes, RuntimeSchoolSettings.CurrentProfileName);
                    result.ExportedPaths = outputPaths.ToList();
                }
                catch (Exception ex)
                {
                    result.ExportError = ex.Message;
                }
            }

            return result;
        }

        // Convert the hand-built schedule's lessons into HARD pins against the generation data.
        // TimeSlot.Hour is the class-local period (0 = first lesson of the class's shift), which
        // is independent of the clock start hour, so it can be reused as the pin period directly.
        private static (List<FixedAssignment> Pins, List<string> Warnings) BuildManualPins(
            Schedule? manual, GetData data, SchoolSettings settings)
        {
            var pins = new List<FixedAssignment>();
            var warnings = new List<string>();

            if (manual is null || manual.TimeSlots.Count == 0)
            {
                return (pins, warnings);
            }

            foreach (var slot in manual.TimeSlots)
            {
                var classSubject = data.ClassSubjects.FirstOrDefault(cs =>
                    cs.Class.Name == slot.Class.Name &&
                    cs.Subject.Name == slot.ClassSubject.Subject.Name &&
                    cs.Teacher.Name == slot.ClassSubject.Teacher.Name);

                if (classSubject is null)
                {
                    warnings.Add(
                        $"Manual lesson {slot.Class.Name}/{slot.ClassSubject.Subject.Name} " +
                        $"({slot.ClassSubject.Teacher.Name}) at {slot.Day} could not be matched to the " +
                        "generation data and was skipped.");
                    continue;
                }

                int clockHour = settings.GetClockHour(classSubject.Class, slot.Hour);
                pins.Add(new FixedAssignment(classSubject, slot.Day, slot.Hour, clockHour));
            }

            return (pins, warnings);
        }

        private static List<ScheduleSlotRow> BuildSlotRows(Schedule schedule, SchoolSettings settings)
        {
            return schedule.TimeSlots
                .OrderBy(slot => slot.Class.Name, SchoolDataService.ClassNameComparer)
                .ThenBy(slot => slot.Day)
                .ThenBy(slot => slot.Hour)
                .Select(slot =>
                {
                    return new ScheduleSlotRow(
                        slot.Class.Name,
                        slot.Day,
                        slot.Hour,
                        settings.GetClockHour(slot.Class, slot.Hour),
                        // Formatted here, where the class (and so its shift's ringing minute) is known.
                        settings.FormatPeriodRange(slot.Class, slot.Hour),
                        slot.ClassSubject.Subject.Name,
                        slot.ClassSubject.Teacher.Name,
                        slot.Classroom);
                })
                .ToList();
        }
    }
}
