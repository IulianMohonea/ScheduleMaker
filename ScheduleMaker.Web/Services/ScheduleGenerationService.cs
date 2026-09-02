using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Classrooms;
using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.OrToolsScheduling;
using ProiectOrarV2.Algorithm.ScheduleGrading;
using ProiectOrarV2.Algorithm.Settings;

namespace ScheduleMaker.Web.Services
{
    /// <summary>
    /// Web-facing wrapper around the same pipeline the console <c>ScheduleExample.DemonstrateUsage</c>
    /// runs: pick a settings profile and an Excel format, solve the caller's catalog with
    /// <see cref="OrToolsScheduleAlgorithm"/>, validate the result and (optionally) export it to
    /// Excel. Instead of writing to the console it returns a structured
    /// <see cref="ScheduleGenerationResult"/> the UI can render.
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
        /// what an Excel import loaded into it), <b>not</b> a workbook re-read from disk. It must
        /// stay a private copy: the generated <c>Schedule</c> holds references to these very
        /// <c>Class</c>/<c>ClassSubject</c> objects, so a shared graph would let a later catalog edit
        /// rewrite a timetable that has already been produced. See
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
            ExcelFormat excelFormat,
            bool exportToExcel)
        {
            // Mirror the console selectors: they set the same static runtime state before generating.
            RuntimeSchoolSettings.Current = settings;
            RuntimeSchoolSettings.CurrentProfile = profile;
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

            // Everything placed BY HAND in the Schedule editor becomes a HARD pin the solver must
            // keep. Matched by class/subject/teacher name rather than id, which also covers a
            // schedule carried over from a catalog whose ids have since been rebuilt.
            var (manualPins, manualWarnings) = BuildManualPins(_scheduleState.Current, data, settings);

            var allFixedWarnings = fixedSchedule.Warnings.Concat(manualWarnings).ToList();

            // Every pin — OrarFix's and the editor's — is a HARD constraint of the model.
            var engine = new OrToolsScheduleAlgorithm
            {
                FixedAssignments = fixedSchedule.Assignments.Concat(manualPins).ToList(),
            };

            var generator = new ScheduleGenerator(data, engine);
            var schedules = generator.GenerateBestSchedules(
                settings.ScheduleExportCount, settings.ScheduleCandidatePoolSize);

            var best = schedules.FirstOrDefault() ?? new Schedule();

            var result = new ScheduleGenerationResult
            {
                CatalogWarnings = FindCatalogWarnings(data),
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

        /// <summary>
        /// What is odd about the catalog <b>as it stands</b> — recomputed on every run, so it can
        /// never tell the user about something they have already fixed.
        /// </summary>
        /// <remarks>
        /// This replaced echoing the stored Excel import warnings, which were a snapshot of the
        /// workbook: they survived every hand edit and one of them ("listed in the class summary but
        /// no teacher summary row assigns it") described a row the import turns into nothing at all,
        /// so no amount of editing could clear it. The import's own findings still live on the
        /// profile and are shown on the Data page against the file that produced them.
        /// </remarks>
        private static List<string> FindCatalogWarnings(GetData data)
        {
            var warnings = new List<string>();

            foreach (var assignment in data.ClassSubjects
                .Where(assignment => assignment.NumberOfHoursPerWeek <= 0)
                .OrderBy(assignment => assignment.Class.Name)
                .ThenBy(assignment => assignment.Subject.Name))
            {
                warnings.Add(
                    $"{assignment.Class.Name} - {assignment.Subject.Name} ({assignment.Teacher.Name}) " +
                    "has no weekly hours, so nothing will be scheduled for it.");
            }

            foreach (var assignment in data.ClassSubjects
                .Where(assignment => string.IsNullOrWhiteSpace(assignment.PreferredClassroom))
                .OrderBy(assignment => assignment.Class.Name)
                .ThenBy(assignment => assignment.Subject.Name))
            {
                // A lesson with no room books none, so it can share an hour with anything — see
                // ClassroomHelper. Worth saying out loud; it is usually a missing catalog row.
                warnings.Add(
                    $"{assignment.Class.Name} - {assignment.Subject.Name} has no classroom, " +
                    "so it takes up no room and cannot clash over one.");
            }

            foreach (var classEntity in data.Classes
                .Where(classEntity => data.ClassSubjects.All(assignment => assignment.ClassId != classEntity.Id))
                .OrderBy(classEntity => classEntity.Name))
            {
                warnings.Add($"Class {classEntity.Name} has no assignments, so its timetable will be empty.");
            }

            return warnings;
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
                // Hand-placed only. A generated lesson carries Id 0 (the solution reader leaves it
                // there) while Place/MoveSlot stamp a real id, so this is the line between "a human
                // put this here" and "the last run did". Pinning a whole generated timetable would
                // make every regeneration reproduce it — and would let a schedule built before the
                // shifts existed override them, which is exactly what a shift must not allow.
                if (slot.Id == 0)
                {
                    continue;
                }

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
