using System;
using System.Collections.Generic;
using System.Linq;
using ProiectOrarV2.Algorithm.Import;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;

namespace ProiectOrarV2.Algorithm
{
    public class GetData
    {
        public List<Class> Classes { get; private set; } = new List<Class>();
        public List<Teacher> Teachers { get; private set; } = new List<Teacher>();
        public List<Subject> Subjects { get; private set; } = new List<Subject>();
        public List<ClassSubject> ClassSubjects { get; private set; } = new List<ClassSubject>();
        public ExcelWorkbookSnapshot? SourceWorkbook { get; private set; }
        public List<string> ImportWarnings { get; private set; } = new List<string>();

        private readonly Dictionary<int, int[]> _teacherPoolsBySubject = new Dictionary<int, int[]>();
        private readonly SchoolSettings? _settings;

        /// <param name="settings">
        /// The settings an Excel import should derive its one settings-dependent fact from — which
        /// grades are afternoon classes (<see cref="SchoolSettings.AfternoonGrades"/>). Pass the
        /// profile's own settings from a host that has them; the console leaves it null and the
        /// active ones are used.
        /// </param>
        public GetData(string? GivenData = null, SchoolSettings? settings = null)
        {
            _settings = settings;

            if (!string.IsNullOrEmpty(GivenData))
            {
                if (IsExcelFile(GivenData))
                {
                    ReadFromExcel(GivenData);
                }
                else
                {
                    ReadFromCSV(GivenData);
                }
            }
            else
            {
                // Otherwise load realistic Romanian high-school sample data
                LoadHardcodedData();
            }
        }

        // Placeholder for CSV reading implementation
        private void ReadFromCSV(string filePath)
        {
            throw new NotSupportedException($"CSV import is not implemented yet. Unsupported input: {filePath}");
        }

        private void ReadFromExcel(string filePath)
        {
            SourceWorkbook = new ExcelScheduleDataReader().ReadWorkbook(filePath);
            var importResult = new ExcelScheduleDataImporter(_settings).Import(SourceWorkbook);

            Classes = importResult.Classes;
            Teachers = importResult.Teachers;
            Subjects = importResult.Subjects;
            ClassSubjects = importResult.ClassSubjects;
            ImportWarnings = importResult.Warnings;
        }

        private static bool IsExcelFile(string filePath)
        {
            string extension = Path.GetExtension(filePath);
            return string.Equals(extension, ".xlsx", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".xlsm", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".xls", StringComparison.OrdinalIgnoreCase);
        }

        // Populate the models with realistic sample data for grades 9-12, classes A-F.
        private void LoadHardcodedData()
        {
            LoadSubjects();
            LoadTeachers();
            LoadTeacherPools();
            LoadClasses();
            LoadClassSubjects();
        }

        private void LoadSubjects()
        {
            Subjects = new List<Subject>
            {
                new Subject { Id = 1, Name = "Limba si literatura romana", MaxHoursPerDay = 2 },
                new Subject { Id = 2, Name = "Matematica", MaxHoursPerDay = 2 },
                new Subject { Id = 3, Name = "Informatica", MaxHoursPerDay = 2, MinConsecutiveHours = 2, PreferDistributedSchedule = false },
                new Subject { Id = 4, Name = "TIC", MaxHoursPerDay = 1 },
                new Subject { Id = 5, Name = "Fizica", MaxHoursPerDay = 2 },
                new Subject { Id = 6, Name = "Chimie", MaxHoursPerDay = 2 },
                new Subject { Id = 7, Name = "Biologie", MaxHoursPerDay = 2 },
                new Subject { Id = 8, Name = "Istorie", MaxHoursPerDay = 1 },
                new Subject { Id = 9, Name = "Geografie", MaxHoursPerDay = 1 },
                new Subject { Id = 10, Name = "Limba engleza", MaxHoursPerDay = 1 },
                new Subject { Id = 11, Name = "Limba franceza", MaxHoursPerDay = 1 },
                new Subject { Id = 12, Name = "Limba germana", MaxHoursPerDay = 1 },
                new Subject { Id = 13, Name = "Limba latina", MaxHoursPerDay = 1 },
                new Subject { Id = 14, Name = "Logica", MaxHoursPerDay = 1 },
                new Subject { Id = 15, Name = "Psihologie", MaxHoursPerDay = 1 },
                new Subject { Id = 16, Name = "Economie", MaxHoursPerDay = 1 },
                new Subject { Id = 17, Name = "Filosofie", MaxHoursPerDay = 1 },
                new Subject { Id = 18, Name = "Sociologie", MaxHoursPerDay = 1 },
                new Subject { Id = 19, Name = "Educatie antreprenoriala", MaxHoursPerDay = 1 },
                new Subject { Id = 20, Name = "Educatie fizica", MaxHoursPerDay = 2, MinConsecutiveHours = 2, PreferDistributedSchedule = false },
                new Subject { Id = 21, Name = "Religie", MaxHoursPerDay = 1 },
                new Subject { Id = 22, Name = "Educatie muzicala", MaxHoursPerDay = 1 },
                new Subject { Id = 23, Name = "Educatie plastica", MaxHoursPerDay = 1 },
                new Subject { Id = 24, Name = "Consiliere si orientare", MaxHoursPerDay = 1 }
            };
        }

        private void LoadTeachers()
        {
            Teachers = new List<Teacher>
            {
                new Teacher
                {
                    Id = 1,
                    Name = "Ana Popescu",
                    Restrictions = new List<TeacherRestriction>
                    {
                        // TeacherRestrictionHelper.NoTeachingIn(DayOfWeek.Monday),
                        TeacherRestrictionHelper.NoTeachingIn(DayOfWeek.Tuesday),
                        // TeacherRestrictionHelper.NoTeachingIn(DayOfWeek.Friday),
                    }
                },
                new Teacher
                {
                    Id = 2,
                    Name = "Mihai Ionescu",
                    Restrictions = new List<TeacherRestriction>
                    {
                        TeacherRestrictionHelper.NoTeachingIn(DayOfWeek.Monday, 8, 12),
                        // TeacherRestrictionHelper.NoTeachingIn(DayOfWeek.Tuesday, 13, 18)
                    }
                },
                new Teacher { Id = 3, Name = "Elena Dumitrescu" },
                new Teacher { Id = 4, Name = "Radu Georgescu" },
                new Teacher { Id = 5, Name = "Ioana Stan" },
                new Teacher { Id = 6, Name = "Cristina Marinescu" },
                new Teacher { Id = 7, Name = "Andrei Radu" },
                new Teacher { Id = 8, Name = "Diana Ilie" },
                new Teacher { Id = 9, Name = "Vlad Enache" },
                new Teacher { Id = 10, Name = "Raluca Matei" },
                new Teacher { Id = 11, Name = "Sorin Pavel" },
                new Teacher { Id = 12, Name = "Laura Dobre" },
                new Teacher { Id = 13, Name = "Gabriel Neagu" },
                new Teacher { Id = 14, Name = "Monica Serban" },
                new Teacher { Id = 15, Name = "Alexandru Florea" },
                new Teacher { Id = 16, Name = "Irina Toma" },
                new Teacher { Id = 17, Name = "Carmen Nistor" },
                new Teacher { Id = 18, Name = "Bogdan Voicu" },
                new Teacher { Id = 19, Name = "Adina Barbu" },
                new Teacher { Id = 20, Name = "Florin Preda" },
                new Teacher { Id = 21, Name = "Simona Dragomir" },
                new Teacher { Id = 22, Name = "Daniela Cojocaru" },
                new Teacher { Id = 23, Name = "Catalin Munteanu" },
                new Teacher { Id = 24, Name = "Oana Petrescu" },
                new Teacher { Id = 25, Name = "Adrian Lungu" },
                new Teacher { Id = 26, Name = "Madalina Tudor" },
                new Teacher { Id = 27, Name = "George Matei" },
                new Teacher { Id = 28, Name = "Camelia Dinu" },
                new Teacher { Id = 29, Name = "Victor Barbu" },
                new Teacher { Id = 30, Name = "Nicoleta Sandu" },
                new Teacher { Id = 31, Name = "Dan Voinea" },
                new Teacher { Id = 32, Name = "Alina Oprea" },
                new Teacher { Id = 33, Name = "Lucian Marin" },
                new Teacher { Id = 34, Name = "Roxana Grigore" },
                new Teacher { Id = 35, Name = "Teodor Anghel" },
                new Teacher { Id = 36, Name = "Mihaela Popa" },
                new Teacher { Id = 37, Name = "Stefan Vasile" },
                new Teacher { Id = 38, Name = "Anca Moraru" },
                new Teacher { Id = 39, Name = "Paul Sima" },
                new Teacher { Id = 40, Name = "Lavinia Tudorache" },
                new Teacher { Id = 41, Name = "Iulia Lazar" },
                new Teacher { Id = 42, Name = "Octavian Dima" },
                new Teacher { Id = 43, Name = "Mirela Zaharia" },
                new Teacher { Id = 44, Name = "Claudiu Iordache" },
                new Teacher { Id = 45, Name = "Nadia Florescu" },
                new Teacher { Id = 46, Name = "Tiberiu Badea" },
                new Teacher { Id = 47, Name = "Loredana Manea" },
                new Teacher { Id = 48, Name = "Robert Petcu" },
                new Teacher { Id = 49, Name = "Sorina Avram" },
                new Teacher { Id = 50, Name = "Marius Diaconu" },
                new Teacher { Id = 51, Name = "Bianca Stancu" },
                new Teacher { Id = 52, Name = "Eugen Olaru" },
                new Teacher { Id = 53, Name = "Paula Neacsu" },
                new Teacher { Id = 54, Name = "Cristian Balan" },
                new Teacher { Id = 55, Name = "Andreea Mocanu" },
                new Teacher { Id = 56, Name = "Marian Dumbrava" },
                new Teacher { Id = 57, Name = "Ruxandra Pavel" },
                new Teacher { Id = 58, Name = "Silviu Ene" },
                new Teacher { Id = 59, Name = "Eliza Bucur" },
                new Teacher
                {
                    Id = 60,
                    Name = "Horia Constantinescu",
                    Restrictions = new List<TeacherRestriction>
                    {
                        // TeacherRestrictionHelper.NoTeachingIn(DayOfWeek.Monday, 8, 13),
                        // TeacherRestrictionHelper.NoTeachingIn(DayOfWeek.Tuesday, 13, 18),
                        // TeacherRestrictionHelper.NoTeachingIn(DayOfWeek.Wednesday, 8, 13),
                        // TeacherRestrictionHelper.NoTeachingIn(DayOfWeek.Thursday, 13, 18)
                    }
                }
            };
        }

        private void LoadTeacherPools()
        {
            _teacherPoolsBySubject.Clear();

            _teacherPoolsBySubject[1] = new[] { 1, 2, 3, 4, 5, 6 };
            _teacherPoolsBySubject[2] = new[] { 7, 8, 9, 10, 11, 12 };
            _teacherPoolsBySubject[3] = new[] { 13, 14, 15, 16, 17, 18 };
            _teacherPoolsBySubject[4] = new[] { 13, 14, 15, 16, 17, 18 };
            _teacherPoolsBySubject[5] = new[] { 19, 20, 21, 22 };
            _teacherPoolsBySubject[6] = new[] { 23, 24, 25, 26 };
            _teacherPoolsBySubject[7] = new[] { 27, 28, 29, 30 };
            _teacherPoolsBySubject[8] = new[] { 31, 32, 33, 34 };
            _teacherPoolsBySubject[9] = new[] { 35, 36, 37, 38 };
            _teacherPoolsBySubject[10] = new[] { 39, 40, 41, 42 };
            _teacherPoolsBySubject[11] = new[] { 43, 44, 45 };
            _teacherPoolsBySubject[12] = new[] { 46, 47 };
            _teacherPoolsBySubject[13] = new[] { 48, 49 };
            _teacherPoolsBySubject[14] = new[] { 50, 51 };
            _teacherPoolsBySubject[15] = new[] { 50, 51 };
            _teacherPoolsBySubject[16] = new[] { 52, 53 };
            _teacherPoolsBySubject[17] = new[] { 50, 51 };
            _teacherPoolsBySubject[18] = new[] { 52, 53 };
            _teacherPoolsBySubject[19] = new[] { 52, 53 };
            _teacherPoolsBySubject[20] = new[] { 54, 55, 56, 57 };
            _teacherPoolsBySubject[21] = new[] { 58, 59 };
            _teacherPoolsBySubject[22] = new[] { 60 };
            _teacherPoolsBySubject[23] = new[] { 60 };
            _teacherPoolsBySubject[24] = new[] { 1, 7, 13, 19, 23, 27, 31, 35, 39, 43 };
        }

        private void LoadClasses()
        {
            Classes = new List<Class>();
            int classId = 1;

            for (int grade = 9; grade <= 12; grade++)
            {
                foreach (char section in new[] { 'A', 'B', 'C', 'D', 'E', 'F' })
                {
                    Classes.Add(new Class
                    {
                        Id = classId++,
                        Name = $"{grade}{section}",
                        Profile = GetProfileForSection(section),
                        IsMorningShift = grade == 9 || grade == 12 || section <= 'C',
                        MaxHoursPerDay = 7
                    });
                }
            }
        }

        private void LoadClassSubjects()
        {
            int classSubjectId = 1;
            ClassSubjects = new List<ClassSubject>();

            foreach (var classEntity in Classes)
            {
                var curriculum = GetCurriculumForClass(classEntity);

                foreach (var (subjectId, hours) in curriculum)
                {
                    var classSubject = new ClassSubject
                    {
                        Id = classSubjectId++,
                        ClassId = classEntity.Id,
                        SubjectId = subjectId,
                        TeacherId = GetTeacherForSubject(subjectId, classEntity.Id),
                        NumberOfHoursPerWeek = hours,
                        Class = classEntity,
                        Subject = Subjects.First(subject => subject.Id == subjectId)
                    };

                    classSubject.Teacher = Teachers.First(teacher => teacher.Id == classSubject.TeacherId);
                    ClassSubjects.Add(classSubject);
                }
            }

            foreach (var classSubject in ClassSubjects)
            {
                Classes.First(classEntity => classEntity.Id == classSubject.ClassId).ClassSubjects.Add(classSubject);
                Teachers.First(teacher => teacher.Id == classSubject.TeacherId).ClassSubjects.Add(classSubject);
            }
        }
        private string GetProfileForSection(char section)
        {
            return section switch
            {
                'A' => "Matematica-Informatica intensiv informatica",
                'B' => "Matematica-Informatica",
                'C' => "Stiintele Naturii",
                'D' => "Stiintele Naturii",
                'E' => "Filologie",
                'F' => "Stiinte Sociale",
                _ => "Teoretic"
            };
        }


        private int GetTeacherForSubject(int subjectId, int classId)
        {
            var teachers = _teacherPoolsBySubject[subjectId];
            return teachers[(classId - 1) % teachers.Length];
        }

        private List<(int subjectId, int hours)> GetCurriculumForClass(Class classEntity)
        {
            int grade = int.Parse(classEntity.Name.Substring(0, classEntity.Name.Length - 1));
            char section = classEntity.Name.Last();

            var curriculum = GetCommonCurriculum(grade, section);

            switch (section)
            {
                case 'A':
                    AddProfileSubjects(curriculum, math: grade >= 11 ? 5 : 4, informatics: grade >= 11 ? 4 : 3, physics: 3, chemistry: 2, biology: 2);
                    break;
                case 'B':
                    AddProfileSubjects(curriculum, math: grade >= 11 ? 5 : 4, informatics: grade >= 11 ? 3 : 2, physics: 3, chemistry: 2, biology: 2);
                    break;
                case 'C':
                case 'D':
                    AddProfileSubjects(curriculum, math: 4, informatics: 1, physics: 3, chemistry: grade >= 11 ? 3 : 2, biology: grade >= 11 ? 3 : 2);
                    break;
                case 'E':
                    AddProfileSubjects(curriculum, math: 2, informatics: 1, physics: 1, chemistry: 1, biology: 1);
                    AddOrIncrease(curriculum, 1, 1); // Romanian
                    AddOrIncrease(curriculum, 10, 1); // English
                    AddOrIncrease(curriculum, 11, 1); // French
                    AddOrIncrease(curriculum, 8, 1); // History
                    AddOrIncrease(curriculum, 9, 1); // Geography
                    AddOrIncrease(curriculum, 13, grade <= 10 ? 1 : 0); // Latin in early high school
                    AddOrIncrease(curriculum, grade >= 11 ? 17 : 14, 1); // Humanities focus
                    break;
                case 'F':
                    AddProfileSubjects(curriculum, math: 3, informatics: 1, physics: 1, chemistry: 1, biology: 1);
                    AddOrIncrease(curriculum, 8, 1); // History
                    AddOrIncrease(curriculum, 9, 1); // Geography
                    AddOrIncrease(curriculum, 16, grade >= 11 ? 1 : 0); // Economics
                    AddOrIncrease(curriculum, 18, grade >= 11 ? 1 : 0); // Sociology
                    AddOrIncrease(curriculum, 19, grade <= 10 ? 1 : 0); // Entrepreneurial education
                    break;
            }

            return curriculum
                .Select(item =>
                {
                    if (grade == 9 && (item.Key == 11 || item.Key == 12))
                    {
                        return new KeyValuePair<int, int>(item.Key, 2);
                    }

                    return item;
                })
                .Where(item => item.Value > 0)
                .Select(item => (item.Key, item.Value))
                .ToList();
        }

        private Dictionary<int, int> GetCommonCurriculum(int grade, char section)
        {
            int secondLanguageId = section == 'D' || section == 'F' ? 12 : 11;

            var curriculum = new Dictionary<int, int>
            {
                [1] = 4, // Romanian
                [8] = 1, // History
                [9] = 1, // Geography
                [10] = 2, // English
                [secondLanguageId] = 2,
                [20] = 2, // PE
                [21] = 1, // Religion
                [24] = 1 // Counseling
            };

            if (grade == 9)
            {
                curriculum[22] = 1; // Music
                curriculum[23] = 1; // Visual arts
                curriculum[14] = 1; // Logic
            }
            else if (grade == 10)
            {
                curriculum[14] = 1; // Logic
                curriculum[19] = 1; // Entrepreneurial education
            }
            else if (grade == 11)
            {
                curriculum[15] = 1; // Psychology
                curriculum[16] = 1; // Economics
            }
            else
            {
                curriculum[17] = 1; // Philosophy
                curriculum[18] = section == 'F' ? 2 : 1; // Sociology
            }

            return curriculum;
        }

        private void AddProfileSubjects(
            Dictionary<int, int> curriculum,
            int math,
            int informatics,
            int physics,
            int chemistry,
            int biology)
        {
            AddOrIncrease(curriculum, 2, math);
            AddOrIncrease(curriculum, 3, informatics);
            AddOrIncrease(curriculum, 4, 1);
            AddOrIncrease(curriculum, 5, physics);
            AddOrIncrease(curriculum, 6, chemistry);
            AddOrIncrease(curriculum, 7, biology);
        }

        private void AddOrIncrease(Dictionary<int, int> curriculum, int subjectId, int hours)
        {
            if (hours <= 0)
            {
                return;
            }

            if (curriculum.ContainsKey(subjectId))
            {
                curriculum[subjectId] += hours;
            }
            else
            {
                curriculum[subjectId] = hours;
            }
        }

    }
}