using System;
using System.Collections.Generic;
using System.Linq;
using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm
{
    public class GetData
    {
        public List<Class> Classes { get; private set; } = new List<Class>();
        public List<Teacher> Teachers { get; private set; } = new List<Teacher>();
        public List<Subject> Subjects { get; private set; } = new List<Subject>();
        public List<ClassSubject> ClassSubjects { get; private set; } = new List<ClassSubject>();

        public GetData(string GivenData = null)
        {
            if (!string.IsNullOrEmpty(GivenData))
            {
                // If data is provided, read from CSV (placeholder)
                ReadFromCSV();
            }
            else
            {
                // Otherwise load hardcoded sample data
                LoadHardcodedData();
            }
        }

        // Placeholder for CSV reading implementation
        private void ReadFromCSV()
        {
            // Intentionally left empty per requirements
        }

        // Populate the models with hardcoded sample data
        private void LoadHardcodedData()
        {
            // 20 Subjects
            Subjects = new List<Subject>
            {
                new Subject { Id = 1, Name = "Mathematics", MaxHoursPerDay = 2, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 2, Name = "Romanian", MaxHoursPerDay = 2, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 3, Name = "English", MaxHoursPerDay = 2, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 4, Name = "Physics", MaxHoursPerDay = 2, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 5, Name = "Chemistry", MaxHoursPerDay = 2, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 6, Name = "Biology", MaxHoursPerDay = 2, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 7, Name = "History", MaxHoursPerDay = 1, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 8, Name = "Geography", MaxHoursPerDay = 1, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 9, Name = "Informatics", MaxHoursPerDay = 2, MinConsecutiveHours = 2, PreferDistributedSchedule = false },
                new Subject { Id = 10, Name = "French", MaxHoursPerDay = 1, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 11, Name = "Physical Education", MaxHoursPerDay = 2, MinConsecutiveHours = 2, PreferDistributedSchedule = false },
                new Subject { Id = 12, Name = "Music", MaxHoursPerDay = 1, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 13, Name = "Art", MaxHoursPerDay = 1, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 14, Name = "Religion", MaxHoursPerDay = 1, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 15, Name = "Civic Education", MaxHoursPerDay = 1, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 16, Name = "Logic", MaxHoursPerDay = 1, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 17, Name = "Economics", MaxHoursPerDay = 1, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 18, Name = "Psychology", MaxHoursPerDay = 1, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 19, Name = "Philosophy", MaxHoursPerDay = 1, MinConsecutiveHours = 1, PreferDistributedSchedule = true },
                new Subject { Id = 20, Name = "Latin", MaxHoursPerDay = 1, MinConsecutiveHours = 1, PreferDistributedSchedule = true }
            };

            // 20 Teachers
            Teachers = new List<Teacher>
            {
                new Teacher { Id = 1, Name = "Ion Popescu", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 2, Name = "Maria Ionescu", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 3, Name = "Elena Dumitrescu", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 4, Name = "Andrei Georgescu", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 5, Name = "Ana Popa", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 6, Name = "Cristian Radu", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 7, Name = "Mihai Stanescu", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 8, Name = "Laura Marin", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 9, Name = "Alexandru Florea", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 10, Name = "Sophie Martin", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 11, Name = "Dan Voicu", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 12, Name = "Ioana Moldovan", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 13, Name = "Victor Barbu", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 14, Name = "Nicolae Dinu", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 15, Name = "Carmen Nistor", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 16, Name = "Adrian Lungu", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 17, Name = "Daniela Cojocaru", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 18, Name = "George Matei", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 19, Name = "Raluca Enache", IsLocked = false, UnavailableDays = new List<DayOfWeek>() },
                new Teacher { Id = 20, Name = "John Williams", IsLocked = false, UnavailableDays = new List<DayOfWeek>() }
            };

            // 8 Classes (grades 9-12, A and B sections)
            Classes = new List<Class>
            {
                new Class { Id = 1, Name = "9A", IsMorningShift = true, MaxHoursPerDay = 7 },
                new Class { Id = 2, Name = "9B", IsMorningShift = true, MaxHoursPerDay = 7 },
                new Class { Id = 3, Name = "10A", IsMorningShift = true, MaxHoursPerDay = 7 },
                new Class { Id = 4, Name = "10B", IsMorningShift = false, MaxHoursPerDay = 7 },
                new Class { Id = 5, Name = "11A", IsMorningShift = false, MaxHoursPerDay = 7 },
                new Class { Id = 6, Name = "11B", IsMorningShift = false, MaxHoursPerDay = 7 },
                new Class { Id = 7, Name = "12A", IsMorningShift = true, MaxHoursPerDay = 6 },
                new Class { Id = 8, Name = "12B", IsMorningShift = true, MaxHoursPerDay = 6 }
            };

            // Create ClassSubjects with full curriculum
            int csId = 1;
            ClassSubjects = new List<ClassSubject>();

            foreach (var cls in Classes)
            {
                var curriculum = GetCurriculumForClass(cls.Name);
                foreach (var (subjectId, teacherId, hours) in curriculum)
                {
                    ClassSubjects.Add(new ClassSubject
                    {
                        Id = csId++,
                        ClassId = cls.Id,
                        SubjectId = subjectId,
                        TeacherId = teacherId,
                        NumberOfHoursPerWeek = hours,
                        Class = cls,
                        Subject = Subjects.First(s => s.Id == subjectId),
                        Teacher = Teachers.First(t => t.Id == teacherId)
                    });
                }
            }

            // Link ClassSubjects to Classes and Teachers
            foreach (var cs in ClassSubjects)
            {
                Classes.First(c => c.Id == cs.ClassId).ClassSubjects.Add(cs);
                Teachers.First(t => t.Id == cs.TeacherId).ClassSubjects.Add(cs);
            }
        }

        private List<(int subjectId, int teacherId, int hours)> GetCurriculumForClass(string className)
        {
            bool isA = className.EndsWith("A");
            
            // Teachers: 1=Math, 2=Romanian, 3=English, 4=Physics, 5=Chemistry, 6=Biology
            // 7=History, 8=Geography, 9=Informatics, 10=French, 11=PE, 12=Music
            // 13=Art, 14=Religion, 15=Civic/Logic/Econ, 16=Psych/Phil, 17=Latin
            // 18=Math2, 19=Romanian2, 20=English2

            if (className.StartsWith("9"))
            {
                // 9th grade: 35 hours/week (7 hours × 5 days)
                return new List<(int, int, int)>
                {
                    (1, isA ? 1 : 18, 4),   // Math - 4h
                    (2, isA ? 2 : 19, 4),   // Romanian - 4h
                    (3, isA ? 3 : 20, 3),   // English - 3h
                    (4, 4, 3),               // Physics - 3h
                    (5, 5, 2),               // Chemistry - 2h
                    (6, 6, 2),               // Biology - 2h
                    (7, 7, 2),               // History - 2h
                    (8, 8, 2),               // Geography - 2h
                    (9, 9, 2),               // Informatics - 2h
                    (10, 10, 2),             // French - 2h
                    (11, 11, 2),             // PE - 2h
                    (12, 12, 1),             // Music - 1h
                    (13, 13, 1),             // Art - 1h
                    (14, 14, 1),             // Religion - 1h
                    (15, 15, 2),             // Civic - 2h
                    (20, 17, 2)              // Latin - 2h
                }; // Total = 35h
            }
            else if (className.StartsWith("10"))
            {
                // 10th grade: 35 hours/week
                return new List<(int, int, int)>
                {
                    (1, isA ? 1 : 18, 4),   // Math - 4h
                    (2, isA ? 2 : 19, 4),   // Romanian - 4h
                    (3, isA ? 3 : 20, 3),   // English - 3h
                    (4, 4, 3),               // Physics - 3h
                    (5, 5, 3),               // Chemistry - 3h
                    (6, 6, 2),               // Biology - 2h
                    (7, 7, 2),               // History - 2h
                    (8, 8, 2),               // Geography - 2h
                    (9, 9, 2),               // Informatics - 2h
                    (10, 10, 2),             // French - 2h
                    (11, 11, 2),             // PE - 2h
                    (12, 12, 1),             // Music - 1h
                    (14, 14, 1),             // Religion - 1h
                    (16, 15, 2),             // Logic - 2h
                    (20, 17, 2)              // Latin - 2h
                }; // Total = 35h
            }
            else if (className.StartsWith("11"))
            {
                // 11th grade: 35 hours/week
                return new List<(int, int, int)>
                {
                    (1, isA ? 1 : 18, 5),   // Math - 5h
                    (2, isA ? 2 : 19, 4),   // Romanian - 4h
                    (3, isA ? 3 : 20, 3),   // English - 3h
                    (4, 4, 3),               // Physics - 3h
                    (5, 5, 3),               // Chemistry - 3h
                    (6, 6, 2),               // Biology - 2h
                    (7, 7, 2),               // History - 2h
                    (8, 8, 1),               // Geography - 1h
                    (9, 9, 3),               // Informatics - 3h
                    (10, 10, 2),             // French - 2h
                    (11, 11, 2),             // PE - 2h
                    (14, 14, 1),             // Religion - 1h
                    (18, 16, 1),             // Psychology - 1h
                    (17, 15, 2),             // Economics - 2h
                    (20, 17, 1)              // Latin - 1h
                }; // Total = 35h
            }
            else // 12th grade
            {
                // 12th grade: 30 hours/week (6 hours × 5 days)
                return new List<(int, int, int)>
                {
                    (1, isA ? 1 : 18, 5),   // Math - 5h
                    (2, isA ? 2 : 19, 4),   // Romanian - 4h
                    (3, isA ? 3 : 20, 3),   // English - 3h
                    (4, 4, 3),               // Physics - 3h
                    (5, 5, 2),               // Chemistry - 2h
                    (6, 6, 2),               // Biology - 2h
                    (7, 7, 2),               // History - 2h
                    (9, 9, 3),               // Informatics - 3h
                    (10, 10, 1),             // French - 1h
                    (11, 11, 2),             // PE - 2h
                    (19, 16, 2),             // Philosophy - 2h
                    (14, 14, 1)              // Religion - 1h
                }; // Total = 30h
            }
        }
    }
}
