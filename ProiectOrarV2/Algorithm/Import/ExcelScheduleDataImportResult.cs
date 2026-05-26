using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.Import
{
    public class ExcelScheduleDataImportResult
    {
        public List<Class> Classes { get; set; } = new List<Class>();
        public List<Teacher> Teachers { get; set; } = new List<Teacher>();
        public List<Subject> Subjects { get; set; } = new List<Subject>();
        public List<ClassSubject> ClassSubjects { get; set; } = new List<ClassSubject>();
        public List<string> Warnings { get; set; } = new List<string>();
    }
}
