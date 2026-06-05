using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.ConstraintScheduling;
using ProiectOrarV2.Algorithm.Import;
using ProiectOrarV2.Algorithm.OrToolsScheduling;
using ProiectOrarV2.Examples;

Console.WriteLine("=== SCHOOL SCHEDULE MANAGEMENT SYSTEM ===\n");

if (args.Contains("--inspect-excel"))
{
    int pathIndex = Array.IndexOf(args, "--inspect-excel") + 1;
    if (pathIndex <= 0 || pathIndex >= args.Length)
    {
        Console.WriteLine("Usage: --inspect-excel <path-to-workbook.xlsx>");
        return;
    }

    var workbook = new ExcelScheduleDataReader().ReadWorkbook(args[pathIndex]);
    Console.WriteLine($"Workbook: {workbook.FilePath}");

    foreach (var worksheet in workbook.Worksheets)
    {
        Console.WriteLine();
        Console.WriteLine($"Sheet: {worksheet.Name}");
        Console.WriteLine($"Used range: R{worksheet.StartRow}C{worksheet.StartColumn}:R{worksheet.EndRow}C{worksheet.EndColumn}");

        foreach (var row in worksheet.Cells
            .GroupBy(cell => cell.Row)
            .OrderBy(group => group.Key)
            .Take(8))
        {
            string values = string.Join(" | ", row
                .OrderBy(cell => cell.Column)
                .Take(12)
                .Select(cell => $"{cell.Address}={cell.Text}"));

            Console.WriteLine(values);
        }
    }

    return;
}

if (args.Contains("--analyze-excel-data"))
{
    int pathIndex = Array.IndexOf(args, "--analyze-excel-data") + 1;
    if (pathIndex <= 0 || pathIndex >= args.Length)
    {
        Console.WriteLine("Usage: --analyze-excel-data <path-to-workbook.xlsx>");
        return;
    }

    var data = new GetData(args[pathIndex]);
    Console.WriteLine($"Imported classes: {data.Classes.Count}");
    Console.WriteLine($"Imported subjects: {data.Subjects.Count}");
    Console.WriteLine($"Imported teachers: {data.Teachers.Count}");
    Console.WriteLine($"Imported class-subject assignments: {data.ClassSubjects.Count}");

    Console.WriteLine();
    Console.WriteLine("Classes:");
    foreach (var classEntity in data.Classes.OrderBy(classEntity => classEntity.Name))
    {
        int hours = classEntity.ClassSubjects.Sum(classSubject => classSubject.NumberOfHoursPerWeek);
        Console.WriteLine($"  {classEntity.Name}: {hours}h/week");
    }

    Console.WriteLine();
    Console.WriteLine("Subjects:");
    Console.WriteLine(string.Join(", ", data.Subjects.Select(subject => subject.Name).OrderBy(name => name)));

    if (data.ImportWarnings.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine($"Import warnings: {data.ImportWarnings.Count}");
        foreach (var warning in data.ImportWarnings.Take(30))
        {
            Console.WriteLine($"  {warning}");
        }
    }

    return;
}

if (args.Contains("--verify-language-groups"))
{
    RuntimeSchoolSettings.Current = new SchoolSettings();

    var data = new GetData();
    var algorithm = new EarlyFirstScheduleAlgorithm();
    var gradeNineClasses = data.Classes.Where(classEntity => classEntity.Name.StartsWith("9")).ToList();
    var schedule = algorithm.GenerateMany(gradeNineClasses, data.ClassSubjects, 1).FirstOrDefault();

    Console.WriteLine($"Language group verification: valid={schedule?.IsValid}, slots={schedule?.TimeSlots.Count ?? 0}");

    if (schedule != null)
    {
        foreach (var slot in schedule.TimeSlots
            .Where(slot => slot.Class.Name.StartsWith("9") && (slot.ClassSubject.SubjectId == 11 || slot.ClassSubject.SubjectId == 12))
            .OrderBy(slot => slot.Day)
            .ThenBy(slot => slot.Hour)
            .ThenBy(slot => slot.Class.Name)
            .ThenBy(slot => slot.ClassSubject.SubjectId))
        {
            Console.WriteLine($"{slot.Day} {slot.Hour}: {slot.Class.Name} {slot.ClassSubject.Subject.Name} {slot.ClassSubject.Teacher.Name} {slot.Classroom}");
        }

        foreach (var conflict in schedule.GetConflicts().Take(10))
        {
            Console.WriteLine($"Conflict: {conflict}");
        }
    }

    return;
}

if (args.Contains("--verify-full-generation"))
{
    RuntimeSchoolSettings.Current = new SchoolSettings();

    var startedAt = DateTime.Now;
    var data = new GetData();
    var algorithm = new EarlyFirstScheduleAlgorithm();
    var schedule = algorithm.GenerateMany(data.Classes, data.ClassSubjects, 1).FirstOrDefault();
    var elapsed = DateTime.Now - startedAt;

    Console.WriteLine($"Full generation verification: valid={schedule?.IsValid}, slots={schedule?.TimeSlots.Count ?? 0}, elapsed={elapsed.TotalSeconds:0.0}s");

    if (schedule != null)
    {
        foreach (var conflict in schedule.GetConflicts().Take(10))
        {
            Console.WriteLine($"Conflict: {conflict}");
        }
    }

    return;
}

if (args.Contains("--verify-best-generation"))
{
    RuntimeSchoolSettings.Current = SettingsSelector.Load(SettingsProfile.UnireaSettings);

    var startedAt = DateTime.Now;
    var data = new GetData(DataPathResolver.Resolve(RuntimeSchoolSettings.Current.DataExcelPath));
    var algorithm = new EarlyFirstScheduleAlgorithm();
    int scheduleExportCount = RuntimeSchoolSettings.Current.ScheduleExportCount;
    int candidatePoolSize = RuntimeSchoolSettings.Current.ScheduleCandidatePoolSize;
    var schedules = algorithm.GenerateBestMany(data.Classes, data.ClassSubjects, scheduleExportCount, candidatePoolSize);
    var schedule = schedules.FirstOrDefault();
    var elapsed = DateTime.Now - startedAt;

    Console.WriteLine($"Best generation verification: requested={scheduleExportCount}, candidates={candidatePoolSize}, count={schedules.Count}, valid={schedule?.IsValid}, slots={schedule?.TimeSlots.Count ?? 0}, elapsed={elapsed.TotalSeconds:0.0}s");

    if (schedule != null)
    {
        foreach (var conflict in schedule.GetConflicts().Take(10))
        {
            Console.WriteLine($"Conflict: {conflict}");
        }
    }

    return;
}

if (args.Contains("--verify-ortools-generation"))
{
    RuntimeSchoolSettings.Current = SettingsSelector.Load(SettingsProfile.UnireaSettings);
    RuntimeSchoolSettings.CurrentAlgorithm = AlgorithmChoice.Google;

    var startedAt = DateTime.Now;
    var data = new GetData(DataPathResolver.Resolve(RuntimeSchoolSettings.Current.DataExcelPath));
    var algorithm = new OrToolsScheduleAlgorithm();
    // Smoke test: a couple of schedules is enough to exercise the solve + no-good-cut path.
    int requestedIndex = Array.IndexOf(args, "--verify-ortools-generation") + 1;
    int scheduleExportCount = requestedIndex > 0 && requestedIndex < args.Length && int.TryParse(args[requestedIndex], out int requested)
        ? requested
        : 2;
    int candidatePoolSize = RuntimeSchoolSettings.Current.ScheduleCandidatePoolSize;
    var schedules = algorithm.GenerateBestMany(data.Classes, data.ClassSubjects, scheduleExportCount, candidatePoolSize);
    var schedule = schedules.FirstOrDefault();
    var elapsed = DateTime.Now - startedAt;

    int totalRequiredHours = data.ClassSubjects.Sum(classSubject => classSubject.NumberOfHoursPerWeek);

    Console.WriteLine($"OR-Tools generation verification: requested={scheduleExportCount}, candidates={candidatePoolSize}, count={schedules.Count}, valid={schedule?.IsValid}, slots={schedule?.TimeSlots.Count ?? 0}, requiredHours~{totalRequiredHours}, elapsed={elapsed.TotalSeconds:0.0}s");

    if (schedule != null)
    {
        Console.WriteLine($"Best grade (teacher gaps + hard-subject-late): {ProiectOrarV2.Algorithm.ScheduleGrading.ScheduleGradingExtensions.Grade(schedule).TotalScore}");

        foreach (var error in schedule.GenerationErrors.Take(10))
        {
            Console.WriteLine($"Generation error: {error}");
        }

        foreach (var conflict in schedule.GetConflicts().Take(10))
        {
            Console.WriteLine($"Conflict: {conflict}");
        }
    }

    return;
}

if (args.Contains("--verify-unirea-export"))
{
    RuntimeSchoolSettings.Current = SettingsSelector.Load(SettingsProfile.UnireaSettings);
    RuntimeSchoolSettings.CurrentProfile = SettingsProfile.UnireaSettings;
    RuntimeSchoolSettings.CurrentExcelFormat = ExcelFormat.OrarUnirea;

    var verifyData = new GetData(DataPathResolver.Resolve(RuntimeSchoolSettings.Current.DataExcelPath));
    var verifyAlgorithm = new EarlyFirstScheduleAlgorithm();
    var verifySchedule = verifyAlgorithm.GenerateMany(verifyData.Classes, verifyData.ClassSubjects, 1).FirstOrDefault();

    if (verifySchedule == null)
    {
        Console.WriteLine("Unirea export verification: no schedule generated.");
        return;
    }

    string outputDirectory = Path.Combine(Path.GetTempPath(), "UnireaExportVerify");
    Directory.CreateDirectory(outputDirectory);
    string outputPath = Path.Combine(outputDirectory, "Orar_Unirea_Verify.xlsx");

    var unireaExporter = new UnireaScheduleExporter();
    string writtenPath = unireaExporter.ExportToExcel(verifySchedule, verifyData.Classes, outputPath);

    Console.WriteLine($"Unirea export verification: valid={verifySchedule.IsValid}, slots={verifySchedule.TimeSlots.Count}, file={writtenPath}");
    return;
}

RuntimeSchoolSettings.Current = SettingsSelector.SelectFromConsole();
Console.WriteLine();

RuntimeSchoolSettings.CurrentAlgorithm = AlgorithmSelector.SelectFromConsole();
Console.WriteLine();

RuntimeSchoolSettings.CurrentExcelFormat = ExcelFormatSelector.SelectFromConsole();
Console.WriteLine();

string? dataExcelPath = null;
int dataExcelIndex = Array.IndexOf(args, "--data-excel") + 1;
if (dataExcelIndex > 0 && dataExcelIndex < args.Length)
{
    dataExcelPath = args[dataExcelIndex];
}

// Run the example demonstration
bool exported = ScheduleExample.DemonstrateUsage(dataExcelPath);

Console.WriteLine("\n\n" + new string('=', 60));
Console.WriteLine(exported
    ? "The Excel file has been created on your Desktop!"
    : "No Excel file was created because schedule generation or export did not complete.");
if (exported)
{
    Console.WriteLine("Open it to see the formatted timetables.");
}
Console.WriteLine(new string('=', 60));

Console.WriteLine("\n\nPress any key to exit...");
if (!Console.IsInputRedirected)
{
    Console.ReadKey();
}
