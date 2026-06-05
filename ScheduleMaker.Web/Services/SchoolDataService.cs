using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ScheduleMaker.Web.Services
{
    /// <summary>
    /// Loads the imported school data (classes, teachers, subjects) once and caches it, so the
    /// browse pages share a single <see cref="GetData"/> instance. The source is the same Excel
    /// workbook the rest of the app uses, resolved with the existing <see cref="DataPathResolver"/>.
    /// </summary>
    public class SchoolDataService
    {
        // Same default workbook the Unirea profile points at and the console app ships with.
        private const string DefaultWorkbook = "Date_Reale.xlsx";

        private readonly object _gate = new();
        private GetData? _data;

        public string? SourcePath { get; private set; }
        public bool UsingExcel { get; private set; }

        // Settings that match the loaded data, used to map period indices to clock hours and to
        // know the morning/afternoon start hours when drawing the timetable grid.
        public SchoolSettings Settings { get; private set; } = new SchoolSettings();

        /// <summary>Human-readable description of where the current data came from.</summary>
        public string SourceDescription { get; private set; } =
            "No data loaded yet — use \"Import from project\" or upload an Excel file.";

        public GetData Data
        {
            get
            {
                if (_data is null)
                {
                    lock (_gate)
                    {
                        // Start empty: the project workbook is only loaded when the user asks for it.
                        _data ??= CreateEmpty();
                    }
                }

                return _data;
            }
        }

        /// <summary>Drop the cache so the next access re-reads the workbook from disk.</summary>
        public void Reload()
        {
            lock (_gate)
            {
                _data = Load();
            }
        }

        // --- Data sources ----------------------------------------------------------------

        /// <summary>(Re)load from the workbook that ships with the project (Date_Reale.xlsx).</summary>
        public void ImportFromProject() => Reload();

        /// <summary>Replace the current data with the contents of an uploaded Excel workbook.</summary>
        public async Task ImportFromExcelAsync(Stream stream, string fileName)
        {
            // GetData reads from a file path, so spool the upload to a temp file first.
            string extension = Path.GetExtension(fileName);
            string tempPath = Path.Combine(Path.GetTempPath(), $"schedulemaker-import-{Guid.NewGuid():N}{extension}");

            try
            {
                await using (var temp = File.Create(tempPath))
                {
                    await stream.CopyToAsync(temp);
                }

                var loaded = new GetData(tempPath);
                lock (_gate)
                {
                    _data = loaded;
                    SourcePath = fileName;
                    UsingExcel = true;
                    Settings = new SchoolSettings();
                    SourceDescription = $"Imported workbook: {fileName}";
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }

        /// <summary>Drop all data and start from an empty model.</summary>
        public void Clean()
        {
            lock (_gate)
            {
                _data = CreateEmpty();
                SourcePath = null;
                UsingExcel = false;
                Settings = new SchoolSettings();
                SourceDescription = "Empty (cleaned)";
            }
        }

        private static GetData CreateEmpty()
        {
            var data = new GetData();
            data.Teachers.Clear();
            data.Classes.Clear();
            data.Subjects.Clear();
            data.ClassSubjects.Clear();
            return data;
        }

        // --- Mutations -------------------------------------------------------------------
        // These edit the in-memory model that the browse pages share. They keep the top-level
        // lists and the navigation collections (Teacher.ClassSubjects / Class.ClassSubjects) in
        // sync so removals cascade to the assignments that reference the deleted entity.

        public Teacher AddTeacher(string name)
        {
            lock (_gate)
            {
                var teacher = new Teacher { Id = NextId(Data.Teachers.Select(t => t.Id)), Name = name.Trim() };
                Data.Teachers.Add(teacher);
                return teacher;
            }
        }

        public void RemoveTeacher(int teacherId)
        {
            lock (_gate)
            {
                var teacher = Data.Teachers.FirstOrDefault(t => t.Id == teacherId);
                if (teacher is null)
                {
                    return;
                }

                RemoveAssignments(cs => cs.TeacherId == teacherId);
                Data.Teachers.Remove(teacher);
            }
        }

        public Class AddClass(string name, string profile, bool isMorningShift, int maxHoursPerDay)
        {
            lock (_gate)
            {
                var classEntity = new Class
                {
                    Id = NextId(Data.Classes.Select(c => c.Id)),
                    Name = name.Trim(),
                    Profile = profile?.Trim() ?? string.Empty,
                    IsMorningShift = isMorningShift,
                    MaxHoursPerDay = maxHoursPerDay,
                };
                Data.Classes.Add(classEntity);
                return classEntity;
            }
        }

        public void RemoveClass(int classId)
        {
            lock (_gate)
            {
                var classEntity = Data.Classes.FirstOrDefault(c => c.Id == classId);
                if (classEntity is null)
                {
                    return;
                }

                RemoveAssignments(cs => cs.ClassId == classId);
                Data.Classes.Remove(classEntity);
            }
        }

        public Subject AddSubject(string name, int maxHoursPerDay, int minConsecutiveHours, bool preferDistributed)
        {
            lock (_gate)
            {
                var subject = new Subject
                {
                    Id = NextId(Data.Subjects.Select(s => s.Id)),
                    Name = name.Trim(),
                    MaxHoursPerDay = maxHoursPerDay,
                    MinConsecutiveHours = minConsecutiveHours,
                    PreferDistributedSchedule = preferDistributed,
                };
                Data.Subjects.Add(subject);
                return subject;
            }
        }

        public void RemoveSubject(int subjectId)
        {
            lock (_gate)
            {
                var subject = Data.Subjects.FirstOrDefault(s => s.Id == subjectId);
                if (subject is null)
                {
                    return;
                }

                RemoveAssignments(cs => cs.SubjectId == subjectId);
                Data.Subjects.Remove(subject);
            }
        }

        /// <summary>
        /// Links a teacher to a class + subject for a number of weekly hours. The new
        /// <see cref="ClassSubject"/> is registered in every navigation collection so the
        /// Classes and Subjects pages immediately reflect it. Returns null if any id is unknown.
        /// </summary>
        public ClassSubject? AddAssignment(int teacherId, int classId, int subjectId, int hoursPerWeek)
        {
            lock (_gate)
            {
                var teacher = Data.Teachers.FirstOrDefault(t => t.Id == teacherId);
                var classEntity = Data.Classes.FirstOrDefault(c => c.Id == classId);
                var subject = Data.Subjects.FirstOrDefault(s => s.Id == subjectId);

                if (teacher is null || classEntity is null || subject is null)
                {
                    return null;
                }

                var assignment = new ClassSubject
                {
                    Id = NextId(Data.ClassSubjects.Select(cs => cs.Id)),
                    TeacherId = teacherId,
                    ClassId = classId,
                    SubjectId = subjectId,
                    Teacher = teacher,
                    Class = classEntity,
                    Subject = subject,
                    NumberOfHoursPerWeek = Math.Max(1, hoursPerWeek),
                };

                Data.ClassSubjects.Add(assignment);
                teacher.ClassSubjects.Add(assignment);
                classEntity.ClassSubjects.Add(assignment);
                return assignment;
            }
        }

        public void RemoveAssignment(int assignmentId)
        {
            lock (_gate)
            {
                RemoveAssignments(cs => cs.Id == assignmentId);
            }
        }

        private void RemoveAssignments(Func<ClassSubject, bool> predicate)
        {
            var doomed = Data.ClassSubjects.Where(predicate).ToList();

            foreach (var assignment in doomed)
            {
                assignment.Class?.ClassSubjects.Remove(assignment);
                assignment.Teacher?.ClassSubjects.Remove(assignment);
                Data.ClassSubjects.Remove(assignment);
            }
        }

        private static int NextId(IEnumerable<int> existingIds)
        {
            int max = 0;
            foreach (int id in existingIds)
            {
                if (id > max)
                {
                    max = id;
                }
            }

            return max + 1;
        }

        private GetData Load()
        {
            string? resolved = DataPathResolver.Resolve(DefaultWorkbook);

            if (!string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved))
            {
                SourcePath = resolved;
                UsingExcel = true;
                // The project workbook is the Unirea dataset, so use the Unirea hour settings.
                Settings = SettingsSelector.Load(SettingsProfile.UnireaSettings);
                SourceDescription = $"Project workbook: {resolved}";
                return new GetData(resolved);
            }

            // Workbook missing: fall back to the built-in sample data rather than crashing.
            SourcePath = null;
            UsingExcel = false;
            Settings = new SchoolSettings();
            SourceDescription = "Built-in sample data (project workbook not found)";
            return new GetData();
        }
    }
}
