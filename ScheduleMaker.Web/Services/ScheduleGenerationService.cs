using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Classrooms;
using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.OrToolsScheduling;
using ProiectOrarV2.Algorithm.ScheduleGrading;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;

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
        /// <param name="keepBoardLessons">
        /// Keep the timetable already on the board: every lesson still on it is pinned, so a run
        /// re-places <b>only</b> the hours that were taken off it. This is the default, and it is
        /// what makes "generate, throw away the Tuesday I don't like, generate again" work — without
        /// it the second run is free to move everything the first one got right. False pins only the
        /// hard-pinned lessons, which is how a genuinely fresh timetable is asked for.
        /// </param>
        public ScheduleGenerationResult Generate(
            GetData data,
            SchoolSettings settings,
            SettingsProfile profile,
            ExcelFormat excelFormat,
            bool exportToExcel,
            bool keepBoardLessons = true)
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

            // What is on the Schedule editor's board becomes a HARD pin the solver must keep — every
            // lesson of it by default, only the hand-placed ones when a fresh timetable was asked
            // for. Matched by class/subject/teacher name rather than id, which also covers a
            // schedule carried over from a catalog whose ids have since been rebuilt.
            var board = BuildBoardPins(_scheduleState.Current, data, settings, keepBoardLessons);

            var allFixedWarnings = fixedSchedule.Warnings.Concat(board.Warnings).ToList();

            // Every pin — OrarFix's and the editor's — is a HARD constraint of the model.
            var engine = new OrToolsScheduleAlgorithm
            {
                FixedAssignments = fixedSchedule.Assignments.Concat(board.Pins).ToList(),
            };

            var generator = new ScheduleGenerator(data, engine);
            var schedules = generator.GenerateBestSchedules(
                settings.ScheduleExportCount, settings.ScheduleCandidatePoolSize);

            var best = schedules.FirstOrDefault() ?? new Schedule();

            var result = new ScheduleGenerationResult
            {
                CatalogWarnings = FindCatalogWarnings(data),
                FixedLessonCount = fixedSchedule.Assignments.Count,
                HardPinnedFixedCount = board.HardPinnedCount,
                KeptFixedCount = board.KeptCount,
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

            // The solver's answer is a brand-new set of lessons, so the flags the board carried are
            // not on it — put the hard pins back before anything else sees the timetable, or the very
            // next run would be free to move an hour somebody nailed down.
            RestoreHardPins(best, board.HardPins);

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

        /// <summary>What the board contributed to a run, and what it could not.</summary>
        /// <param name="Pins">Its lessons as HARD pins — every one of them binds the model.</param>
        /// <param name="HardPins">
        /// The subset somebody hard-pinned. They are the promises: they bind whether or not the rest
        /// of the board was kept, they are never released, and <see cref="RestoreHardPins"/> puts the
        /// flag back on the timetable the run produces so a promise outlives the run that honours it.
        /// </param>
        /// <param name="Warnings">One line per lesson that could not be kept, and why.</param>
        public sealed record BoardPins(
            List<FixedAssignment> Pins, List<FixedAssignment> HardPins, List<string> Warnings)
        {
            /// <summary>Of <see cref="Pins"/>, the ones somebody hard-pinned.</summary>
            public int HardPinnedCount => HardPins.Count;

            /// <summary>
            /// Of <see cref="Pins"/>, the ones kept only because the run was asked to keep the board:
            /// hours the last run chose and nobody has promised anything about.
            /// </summary>
            public int KeptCount => Pins.Count - HardPins.Count;
        }

        /// <summary>
        /// The lessons on the Schedule editor's board, as HARD pins for the next run.
        /// <c>TimeSlot.Hour</c> is the class-local period (0 = the first lesson of the class's day),
        /// which is independent of the clock start hour, so it is the pin period directly.
        /// </summary>
        /// <param name="keepGeneratedLessons">
        /// <b>True (what the Generate page sends by default):</b> every lesson on the board is
        /// pinned, the ones a previous run produced included, so this run fills only the hours that
        /// were taken off it — delete the Tuesday you did not like, run again, and the rest of the
        /// week is exactly where you left it. <b>False:</b> only the hard-pinned lessons are pinned,
        /// which is how a genuinely fresh timetable is asked for.
        /// </param>
        /// <remarks>
        /// <para>
        /// <c>TimeSlot.HardPinned</c> says which hours are promises, and that is what decides how a
        /// pin the catalog no longer fits is treated. A <b>hard-pinned</b> cell stays HARD even once
        /// it is blocked: the model refuses the run and names the lesson, which is the whole point of
        /// pinning. An unpinned cell is nobody's promise, so a rule that has since made it illegal
        /// releases it, with a warning, and the run places that hour somewhere legal instead of
        /// failing wholesale.
        /// </para>
        /// <para>
        /// <b>Nothing sets the flag but the pushpin on the board tile.</b> Neither <c>Place</c> nor
        /// <c>MoveSlot</c> pins, which is the difference that matters from the old <c>Id != 0</c>
        /// marker: that one turned every hour anybody dropped into a cell the next run could not
        /// move. So an hour placed by hand and left alone is kept by <b>this</b> run (it is on the
        /// board) and re-placed freely by a run asked for a fresh timetable — pin it if it has to
        /// survive that too.
        /// </para>
        /// <para>
        /// The board is capped at what the catalog still asks for, too: an assignment cut from 5
        /// weekly hours to 3 cannot keep 5 pinned ones, and pinning them anyway is an
        /// <c>INFEASIBLE</c> with nothing to read. Hard-pinned lessons claim those hours first.
        /// </para>
        /// </remarks>
        public static BoardPins BuildBoardPins(
            Schedule? board, GetData data, SchoolSettings settings, bool keepGeneratedLessons)
        {
            var pins = new List<FixedAssignment>();
            var hardPins = new List<FixedAssignment>();
            var warnings = new List<string>();

            if (board is null || board.TimeSlots.Count == 0)
            {
                return new BoardPins(pins, hardPins, warnings);
            }

            var restrictions = new TeacherRestrictionHelper(settings);
            var pinnedHours = new Dictionary<int, int>();

            // Hard-pinned first, so that when a weekly total no longer covers the board it is the
            // promised hour that survives and the last run's that goes. Then day and hour, so the
            // order lessons happen to sit in a list decides nothing.
            var ordered = board.TimeSlots
                .OrderBy(slot => slot.HardPinned ? 0 : 1)
                .ThenBy(slot => slot.Class.Name, SchoolDataService.ClassNameComparer)
                .ThenBy(slot => slot.Day)
                .ThenBy(slot => slot.Hour);

            foreach (var slot in ordered)
            {
                if (!slot.HardPinned && !keepGeneratedLessons)
                {
                    continue;
                }

                var classSubject = data.ClassSubjects.FirstOrDefault(cs =>
                    cs.Class.Name == slot.Class.Name &&
                    cs.Subject.Name == slot.ClassSubject.Subject.Name &&
                    cs.Teacher.Name == slot.ClassSubject.Teacher.Name);

                if (classSubject is null)
                {
                    warnings.Add($"{Describe(slot)} could not be matched to the generation data and was skipped.");
                    continue;
                }

                if (slot.Hour < 0 || slot.Hour >= settings.PeriodsPerDay)
                {
                    warnings.Add($"{Describe(slot)} is outside the school day and was not kept.");
                    continue;
                }

                // Only for an hour nobody promised — see the remarks.
                if (!slot.HardPinned && !restrictions.CanTeach(classSubject, slot.Day, slot.Hour))
                {
                    warnings.Add(
                        $"{Describe(slot)} is a blocked hour now, so it was released instead of kept — " +
                        "this run may place it elsewhere.");
                    continue;
                }

                pinnedHours.TryGetValue(classSubject.Id, out int alreadyPinned);
                if (alreadyPinned >= classSubject.NumberOfHoursPerWeek)
                {
                    warnings.Add(
                        $"{Describe(slot)} is more hours than the catalog gives it " +
                        $"({classSubject.NumberOfHoursPerWeek} a week), so it was not kept.");
                    continue;
                }

                pinnedHours[classSubject.Id] = alreadyPinned + 1;
                var pin = new FixedAssignment(
                    classSubject, slot.Day, slot.Hour, settings.GetClockHour(classSubject.Class, slot.Hour));
                pins.Add(pin);

                if (slot.HardPinned)
                {
                    hardPins.Add(pin);
                }
            }

            return new BoardPins(pins, hardPins, warnings);
        }

        /// <summary>
        /// Re-flag the hours of a freshly solved timetable that were hard-pinned into it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A hard pin is a promise about a cell, not about one run: it has to still be a pin on the
        /// timetable the run produces. <c>OrToolsSolutionReader</c> builds every lesson from scratch,
        /// so without this the flag would live exactly as long as the board it was set on — the run
        /// would honour it once and the next one would be free to move that hour.
        /// </para>
        /// <para>
        /// Matched by assignment id, day and period, which is precisely where a
        /// <see cref="FixedAssignment"/> forced the hour to be: the pins and the solution are read
        /// against the same catalog graph. <b>OrarFix pins are deliberately not included</b> — those
        /// live in their workbook and are re-read on every run, so flagging them here would put a pin
        /// on the board that the board cannot lift.
        /// </para>
        /// </remarks>
        public static void RestoreHardPins(Schedule schedule, IEnumerable<FixedAssignment> hardPins)
        {
            var pinnedCells = hardPins
                .Select(pin => (pin.ClassSubject.Id, pin.Day, pin.Period))
                .ToHashSet();

            if (pinnedCells.Count == 0)
            {
                return;
            }

            foreach (var slot in schedule.TimeSlots)
            {
                if (pinnedCells.Contains((slot.ClassSubjectId, slot.Day, slot.Hour)))
                {
                    slot.HardPinned = true;
                }
            }
        }

        // How a lesson is named in the warnings above: enough to find it on the board.
        private static string Describe(TimeSlot slot) =>
            $"{slot.Class.Name}/{slot.ClassSubject.Subject.Name} ({slot.ClassSubject.Teacher.Name}) " +
            $"at {slot.Day} period {slot.Hour + 1}";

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
