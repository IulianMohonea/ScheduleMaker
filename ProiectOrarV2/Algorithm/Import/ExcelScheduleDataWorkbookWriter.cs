using System.Text;
using OfficeOpenXml;
using ProiectOrarV2.Algorithm.Classrooms;
using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.Import
{
    /// <summary>
    /// Writes a catalog back out as an <b>input</b> workbook — the two summary sheets exactly as
    /// <see cref="ExcelScheduleDataImporter"/> reads them — so a profile that was edited in the web
    /// app can be downloaded, worked on in Excel and imported again. It is the importer's inverse for
    /// everything the workbook can carry: importing what this writes gives back the same classes,
    /// subjects, teachers and assignments, with the same coverage warnings.
    /// </summary>
    /// <remarks>
    /// Everything comes from the assignments (<see cref="ClassSubject"/>): the teacher sheet is one
    /// row per assignment, the class sheet one row per distinct (class, subject) pair with that
    /// pair's rooms. That is also the workbook's limit — the importer derives classes, subjects and
    /// teachers from those rows, so an entity with no assignment has nowhere to go and is not carried;
    /// nor are blocked hours, daily limits, a shift set by hand, pins or the timetable, none of which
    /// the schema has a column for (EXCEL_IMPORT_EXPORT § 1.4).
    /// </remarks>
    public class ExcelScheduleDataWorkbookWriter
    {
        // The real workbook opens each sheet with a one-line description in row 1. The importer
        // ignores everything above the header row, so these are for the person editing the file.
        private const string ClassesSheetTitle = "Pentru fiecare clasa: in ce sali apar orele";
        private const string TeachersSheetTitle = "Pentru fiecare profesor: cate ore are la fiecare clasa";

        private const string DefaultFileStem = "Date";

        /// <summary>The whole catalog of <paramref name="data"/> as workbook bytes.</summary>
        public byte[] Build(GetData data)
        {
            // Navigation properties are what the importer and the profile store both set, but a graph
            // assembled by hand may carry ids alone — resolve those from the catalog lists.
            var classesById = data.Classes.ToDictionary(item => item.Id);
            var subjectsById = data.Subjects.ToDictionary(item => item.Id);
            var teachersById = data.Teachers.ToDictionary(item => item.Id);

            var rows = data.ClassSubjects
                .Select(cs => ToRow(
                    cs,
                    cs.Teacher ?? teachersById.GetValueOrDefault(cs.TeacherId),
                    cs.Class ?? classesById.GetValueOrDefault(cs.ClassId),
                    cs.Subject ?? subjectsById.GetValueOrDefault(cs.SubjectId)))
                .ToList();

            return Build(rows);
        }

        /// <summary>
        /// The workbook for a set of assignments alone — the catalog lists are not needed, since the
        /// importer rebuilds them from these rows. Each assignment must carry its navigation
        /// properties.
        /// </summary>
        public byte[] Build(IEnumerable<ClassSubject> assignments)
        {
            return Build(assignments.Select(cs => ToRow(cs, cs.Teacher, cs.Class, cs.Subject)).ToList());
        }

        /// <summary>
        /// A download name from the profile's name: letters, digits, <c>_</c> and <c>-</c> are kept,
        /// any other run of characters becomes one dash, so a profile named after the workbook it was
        /// imported from (<c>Date_Reale_v2</c>) downloads under that same name.
        /// </summary>
        public static string SuggestedFileName(string? profileName)
        {
            var safe = new StringBuilder();
            foreach (char c in (profileName ?? string.Empty).Trim())
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    safe.Append(c);
                }
                else if (safe.Length > 0 && safe[^1] != '-')
                {
                    safe.Append('-');
                }
            }

            string stem = safe.ToString().Trim('-');
            return $"{(stem.Length == 0 ? DefaultFileStem : stem)}.xlsx";
        }

        // ---- Sheets ------------------------------------------------------------------------------

        private static byte[] Build(List<Row> rows)
        {
            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

            // A row the importer would drop anyway (a blank key) is not written; hours are written as
            // they are, and the importer's own rule (positive only) applies on the way back.
            var complete = rows
                .Where(row => row.TeacherName.Length > 0 && row.ClassName.Length > 0 && row.SubjectName.Length > 0)
                .ToList();

            using var package = new ExcelPackage();
            WriteClassesSheet(package.Workbook.Worksheets.Add(ExcelScheduleDataSchema.ClassesSheetName), complete);
            WriteTeachersSheet(package.Workbook.Worksheets.Add(ExcelScheduleDataSchema.TeachersSheetName), complete);
            return package.GetAsByteArray();
        }

        // One row per distinct (class, subject) pair, in the importer's own order (grade, name, code).
        // The rooms are the pair's: a pair whose every assignment has NO room (null) gets no row, so a
        // re-import gives null back and raises the same "taught but missing from the class summary"
        // warning the original import did; a pair with an empty room ("") gets a row with a blank
        // Sali cell, which imports as "" again with no warning. The two states are distinct on the
        // way in, so they are kept distinct on the way out.
        private static void WriteClassesSheet(ExcelWorksheet sheet, List<Row> rows)
        {
            WriteHeader(sheet, ClassesSheetTitle, ExcelScheduleDataSchema.ClassesSheetHeaders);

            var pairs = rows
                .GroupBy(row => (Class: row.ClassName, Subject: row.SubjectName), PairComparer.Instance)
                .Where(pair => pair.Any(row => row.Rooms is not null))
                .OrderBy(pair => GetClassSortKey(pair.Key.Class))
                .ThenBy(pair => pair.Key.Class, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(pair => pair.Key.Subject, StringComparer.CurrentCultureIgnoreCase);

            int excelRow = ExcelScheduleDataSchema.FirstDataRow;
            foreach (var pair in pairs)
            {
                sheet.Cells[excelRow, ExcelScheduleDataSchema.ClassesSheetClassColumn].Value = pair.Key.Class;
                sheet.Cells[excelRow, ExcelScheduleDataSchema.ClassesSheetSubjectColumn].Value = pair.Key.Subject;

                string rooms = JoinRooms(pair.Select(row => row.Rooms));
                if (rooms.Length > 0)
                {
                    sheet.Cells[excelRow, ExcelScheduleDataSchema.ClassesSheetRoomsColumn].Value = rooms;
                }

                excelRow++;
            }

            Finish(sheet);
        }

        // One row per assignment: teacher, then class by grade and name, then subject — how a person
        // reads a teacher's load. Two identical assignments (same teacher, class and subject) stay two
        // rows, as the importer makes two assignments of them.
        private static void WriteTeachersSheet(ExcelWorksheet sheet, List<Row> rows)
        {
            WriteHeader(sheet, TeachersSheetTitle, ExcelScheduleDataSchema.TeachersSheetHeaders);

            var ordered = rows
                .OrderBy(row => row.TeacherName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => GetClassSortKey(row.ClassName))
                .ThenBy(row => row.ClassName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.SubjectName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.HoursPerWeek)
                .ThenBy(row => row.Id);

            int excelRow = ExcelScheduleDataSchema.FirstDataRow;
            foreach (var row in ordered)
            {
                sheet.Cells[excelRow, ExcelScheduleDataSchema.TeachersSheetTeacherColumn].Value = row.TeacherName;
                sheet.Cells[excelRow, ExcelScheduleDataSchema.TeachersSheetClassColumn].Value = row.ClassName;
                sheet.Cells[excelRow, ExcelScheduleDataSchema.TeachersSheetSubjectColumn].Value = row.SubjectName;
                sheet.Cells[excelRow, ExcelScheduleDataSchema.TeachersSheetHoursColumn].Value = row.HoursPerWeek;
                excelRow++;
            }

            Finish(sheet);
        }

        private static void WriteHeader(ExcelWorksheet sheet, string title, IReadOnlyList<string> headers)
        {
            sheet.Cells[1, 1].Value = title;
            for (int index = 0; index < headers.Count; index++)
            {
                var cell = sheet.Cells[ExcelScheduleDataSchema.HeaderRow, index + 1];
                cell.Value = headers[index];
                cell.Style.Font.Bold = true;
            }
        }

        private static void Finish(ExcelWorksheet sheet)
        {
            // The title in row 1 is left out of the fit, or it would set the width of column A.
            int lastRow = sheet.Dimension?.End.Row ?? ExcelScheduleDataSchema.HeaderRow;
            int lastColumn = sheet.Dimension?.End.Column ?? 1;
            sheet.Cells[ExcelScheduleDataSchema.HeaderRow, 1, lastRow, lastColumn].AutoFitColumns();
        }

        // ---- Rooms -------------------------------------------------------------------------------

        // The Sali cell for one (class, subject) pair. The common case — one assignment, or several
        // that agree — writes the room string verbatim, so "14, 16" comes back as "14, 16" and
        // "14,16" as "14,16". Only when the pair's assignments disagree (which the workbook cannot
        // express, rooms being per pair) is the union of their individual rooms written; a re-import
        // then gives every assignment of the pair that union.
        private static string JoinRooms(IEnumerable<string?> roomLists)
        {
            var distinct = roomLists
                .Where(rooms => rooms is not null)
                .Select(rooms => rooms!.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (distinct.Count <= 1)
            {
                return distinct.FirstOrDefault() ?? string.Empty;
            }

            return string.Join(", ", distinct
                .SelectMany(ClassroomHelper.SplitRooms)
                .Distinct(StringComparer.OrdinalIgnoreCase));
        }

        // ---- Rows --------------------------------------------------------------------------------

        private static Row ToRow(ClassSubject cs, Teacher? teacher, Class? classEntity, Subject? subject) =>
            new(
                cs.Id,
                teacher?.Name?.Trim() ?? string.Empty,
                classEntity?.Name?.Trim() ?? string.Empty,
                subject?.Name?.Trim() ?? string.Empty,
                cs.NumberOfHoursPerWeek,
                cs.PreferredClassroom);

        // The importer's class order: the leading digits as the grade, then the name.
        private static int GetClassSortKey(string className)
        {
            string digits = new string(className.TakeWhile(char.IsDigit).ToArray());
            return int.TryParse(digits, out int grade) ? grade : int.MaxValue;
        }

        private readonly record struct Row(
            int Id,
            string TeacherName,
            string ClassName,
            string SubjectName,
            int HoursPerWeek,
            string? Rooms);

        // (class, subject) pairs match the way the importer matches them: ignoring case.
        private sealed class PairComparer : IEqualityComparer<(string Class, string Subject)>
        {
            public static readonly PairComparer Instance = new();

            public bool Equals((string Class, string Subject) x, (string Class, string Subject) y) =>
                string.Equals(x.Class, y.Class, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x.Subject, y.Subject, StringComparison.OrdinalIgnoreCase);

            public int GetHashCode((string Class, string Subject) pair) =>
                HashCode.Combine(
                    StringComparer.OrdinalIgnoreCase.GetHashCode(pair.Class),
                    StringComparer.OrdinalIgnoreCase.GetHashCode(pair.Subject));
        }
    }
}
