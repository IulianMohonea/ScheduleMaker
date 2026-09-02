using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Classrooms;
using ProiectOrarV2.Algorithm.Scheduling;
using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Import;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.OrToolsScheduling;
using ProiectOrarV2.Examples;
using OfficeOpenXml;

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

    // Rooms, because a timetable lives or dies on them. One room holds one class at a time, so the
    // number that matters is how many hours a room MUST hold: the hours of lessons that name it and
    // nothing else. A lesson naming several rooms is taught in one of them — the solver picks — so
    // its hours are only a "may", and cannot over-subscribe anything. See ClassroomHelper.
    var settingsForRooms = RuntimeSchoolSettings.Current;
    int roomCapacity = 5 * settingsForRooms.PeriodsPerDay;
    var baseRooms = ClassroomHelper.ComputeBaseRooms(data.ClassSubjects);

    var roomRows = data.ClassSubjects
        .SelectMany(classSubject => ClassroomHelper.GetOccupiedRooms(classSubject)
            .Select(room => new { Room = room, ClassSubject = classSubject }))
        .GroupBy(entry => entry.Room, StringComparer.OrdinalIgnoreCase)
        .Select(group =>
        {
            // Counted the way the room is booked: lessons that may share it count once — a combined
            // lesson is one lesson however many classes sit in it, and a class's split groups are
            // one hour of the room, not two.
            var units = group
                .GroupBy(entry =>
                {
                    bool isCombined = !string.IsNullOrWhiteSpace(entry.ClassSubject.SharedLessonGroupId);
                    return new
                    {
                        Owner = isCombined
                            ? $"s{entry.ClassSubject.SharedLessonGroupId}"
                            : $"c{entry.ClassSubject.ClassId}",
                        Unit = isCombined
                            ? "combined"
                            : string.IsNullOrWhiteSpace(entry.ClassSubject.ParallelGroupId)
                                ? $"a{entry.ClassSubject.Id}"
                                : $"p{entry.ClassSubject.ParallelGroupId}",
                    };
                })
                .Select(unit => new
                {
                    Hours = unit.Max(entry => entry.ClassSubject.NumberOfHoursPerWeek),
                    OnlyRoom = ClassroomHelper.GetOccupiedRooms(unit.First().ClassSubject).Count == 1,
                    ClassNames = unit.Select(entry => entry.ClassSubject.Class.Name).Distinct(),
                })
                .ToList();

            return new
            {
                Room = group.Key,
                MustHours = units.Where(unit => unit.OnlyRoom).Sum(unit => unit.Hours),
                MayHours = units.Where(unit => !unit.OnlyRoom).Sum(unit => unit.Hours),
                Classes = units.SelectMany(unit => unit.ClassNames).Distinct().OrderBy(name => name).ToList(),
            };
        })
        .OrderByDescending(row => row.MustHours)
        .ThenByDescending(row => row.MayHours)
        .ToList();

    Console.WriteLine();
    Console.WriteLine($"Rooms: {roomRows.Count} (each holds one class at a time, so {roomCapacity} h/week = 5 × {settingsForRooms.PeriodsPerDay})");
    Console.WriteLine("  room | must (only room named) | may (one of several) | classes");
    foreach (var row in roomRows)
    {
        string flag = row.MustHours > roomCapacity
            ? $"  <-- {row.MustHours - roomCapacity}h MORE than the week holds: no timetable exists until some of these hours name another room"
            : string.Empty;

        Console.WriteLine(
            $"  {row.Room} | {row.MustHours} | {row.MayHours} | {row.Classes.Count} class(es){flag}");
    }

    Console.WriteLine();
    Console.WriteLine("Assignments naming more than one room (all of them are booked for the hour):");
    foreach (var multi in data.ClassSubjects
        .Where(classSubject => ClassroomHelper.GetOccupiedRooms(classSubject).Count > 1)
        .OrderBy(classSubject => classSubject.Class.Name)
        .ThenBy(classSubject => classSubject.Subject.Name))
    {
        Console.WriteLine(
            $"  {multi.Class.Name}/{multi.Subject.Name} {multi.NumberOfHoursPerWeek}h -> {multi.PreferredClassroom}");
    }

    // Shifts: which window each class gets, and how much room it has left in it. A class whose
    // busiest day exactly fills its window has no slack at all — every lesson's hour is then forced,
    // so a single teacher clash there is fatal. Widening the shift (AfternoonStartingHour) or the day
    // (LastStartingHour) is the lever if generation cannot place them.
    var shiftWindows = ClassDayWindows.Build(data.Classes, settingsForRooms, Array.Empty<FixedAssignment>());
    var loadPlan = new ClassDailyLoadPlan(data.Classes, data.ClassSubjects, shiftWindows);

    Console.WriteLine();
    Console.WriteLine(
        $"Shifts: afternoon classes (grades {string.Join(", ", settingsForRooms.AfternoonGrades)}) start no earlier " +
        $"than {settingsForRooms.FormatClockHour(settingsForRooms.AfternoonStartingHour)}");
    Console.WriteLine("  class | shift | from | periods/day | busiest day | slack");

    var shiftRows = data.Classes
        .Select(classEntity =>
        {
            var window = shiftWindows.For(classEntity);
            int busiestDay = ClassDailyLoadPlan.SchoolDays
                .Max(day => loadPlan.GetTargetHours(classEntity.Id, day));

            return new
            {
                Class = classEntity,
                Window = window,
                BusiestDay = busiestDay,
                Slack = window.PeriodCount - busiestDay,
            };
        })
        .OrderBy(row => row.Slack)
        .ThenBy(row => row.Class.Name)
        .ToList();

    foreach (var row in shiftRows)
    {
        string flag = row.Slack <= 0 ? "  <-- no spare period: every hour of that day is forced" : string.Empty;
        Console.WriteLine(
            $"  {row.Class.Name} | {(row.Class.IsMorningShift ? "morning" : "afternoon")} | " +
            $"{settingsForRooms.FormatClockHour(settingsForRooms.StartingHour + row.Window.FirstPeriod)} | " +
            $"{row.Window.PeriodCount} | {row.BusiestDay}h | {row.Slack}{flag}");
    }

    // The pre-flight verdict: exactly what generation would refuse to start on, without solving.
    var blockingProblems = ScheduleFeasibilityChecker.FindBlockingProblems(
        data.Classes, data.ClassSubjects, settingsForRooms, shiftWindows);

    Console.WriteLine();
    Console.WriteLine(blockingProblems.Count == 0
        ? "Pre-flight feasibility: nothing is provably over-subscribed."
        : $"Pre-flight feasibility: {blockingProblems.Count} blocking problem(s) — generation would refuse:");

    foreach (string problem in blockingProblems.Take(20))
    {
        Console.WriteLine($"  - {problem}");
    }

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

if (args.Contains("--generate-orarfix"))
{
    RuntimeSchoolSettings.Current = SettingsSelector.Load(SettingsProfile.UnireaSettings);

    int outputIndex = Array.IndexOf(args, "--generate-orarfix") + 1;
    string outputPath = outputIndex > 0 && outputIndex < args.Length && !args[outputIndex].StartsWith("--")
        ? args[outputIndex]
        : "OrarFix.xlsx";

    var orarFixData = new GetData(DataPathResolver.Resolve(RuntimeSchoolSettings.Current.DataExcelPath));
    string writtenPath = new OrarFixTemplateWriter().Write(orarFixData.Teachers, RuntimeSchoolSettings.Current, outputPath);

    Console.WriteLine($"Empty OrarFix template written for {orarFixData.Teachers.Count} teachers:");
    Console.WriteLine($"  {writtenPath}");
    Console.WriteLine("Fill in class names (e.g. '9A') in the teacher/clock-hour cells, then point");
    Console.WriteLine("SchoolSettings.OrarFixExcelPath at this file to pin them as HARD lessons.");
    return;
}

if (args.Contains("--generate-orarfix-example"))
{
    RuntimeSchoolSettings.Current = SettingsSelector.Load(SettingsProfile.UnireaSettings);
    var settings = RuntimeSchoolSettings.Current;

    int outputIndex = Array.IndexOf(args, "--generate-orarfix-example") + 1;
    string outputPath = outputIndex > 0 && outputIndex < args.Length && !args[outputIndex].StartsWith("--")
        ? args[outputIndex]
        : "OrarFix_Example.xlsx";

    var data = new GetData(DataPathResolver.Resolve(settings.DataExcelPath));
    string writtenPath = new OrarFixTemplateWriter().Write(data.Teachers, settings, outputPath);

    // Pick a few "plain" lessons (not parallel/language splits), each a distinct teacher AND
    // class, and drop them onto distinct (day, hour) cells so the example is conflict-free.
    var sampleSlots = new[]
    {
        (Day: DayOfWeek.Monday, Period: 0),
        (Day: DayOfWeek.Monday, Period: 1),
        (Day: DayOfWeek.Tuesday, Period: 0),
        (Day: DayOfWeek.Tuesday, Period: 1)
    };

    var usedTeachers = new HashSet<int>();
    var usedClasses = new HashSet<int>();
    var placed = new List<(ClassSubject Cs, DayOfWeek Day, int ClockHour)>();

    foreach (var classSubject in data.ClassSubjects)
    {
        if (placed.Count >= sampleSlots.Length)
        {
            break;
        }

        bool isPlain = string.IsNullOrEmpty(classSubject.ParallelGroupId) &&
            string.IsNullOrEmpty(classSubject.SynchronizedScheduleGroupId);
        if (!isPlain || usedTeachers.Contains(classSubject.TeacherId) || usedClasses.Contains(classSubject.ClassId))
        {
            continue;
        }

        var slot = sampleSlots[placed.Count];
        int clockHour = settings.GetStartingHour(classSubject.Class) + slot.Period;
        placed.Add((classSubject, slot.Day, clockHour));
        usedTeachers.Add(classSubject.TeacherId);
        usedClasses.Add(classSubject.ClassId);
    }

    ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
    using (var package = new ExcelPackage(new FileInfo(writtenPath)))
    {
        foreach (var pin in placed)
        {
            string sheetName = OrarFixLayout.Days.First(entry => entry.Day == pin.Day).SheetName;
            var sheet = package.Workbook.Worksheets[sheetName];
            int teacherRow = OrarFixLayout.HeaderRow + 1 + data.Teachers.FindIndex(teacher => teacher.Id == pin.Cs.TeacherId);
            int hourColumn = OrarFixLayout.FirstHourColumn + (pin.ClockHour - settings.StartingHour);
            sheet.Cells[teacherRow, hourColumn].Value = pin.Cs.Class.Name;
        }

        package.Save();
    }

    Console.WriteLine($"Example OrarFix written with {placed.Count} pinned lesson(s):");
    Console.WriteLine($"  {writtenPath}");
    foreach (var pin in placed)
    {
        Console.WriteLine($"  {pin.Day} {pin.ClockHour}:00  {pin.Cs.Teacher.Name}  ->  {pin.Cs.Class.Name} ({pin.Cs.Subject.Name})");
    }

    return;
}

if (args.Contains("--verify-orarfix-selftest"))
{
    // End-to-end proof on the hardcoded sample data: write a template, pin one lesson by
    // editing a cell, read it back, solve grade 9 with OR-Tools, and confirm the pin landed.
    RuntimeSchoolSettings.Current = new SchoolSettings();
    var settings = RuntimeSchoolSettings.Current;
    var data = new GetData();

    var pinned = data.ClassSubjects.First(cs => cs.Class.Name == "9A" && cs.Subject.Name == "Matematica");
    var pinDay = DayOfWeek.Monday;
    int pinPeriod = 2;
    int pinClockHour = settings.GetStartingHour(pinned.Class) + pinPeriod;

    string tempPath = Path.Combine(Path.GetTempPath(), "OrarFix_SelfTest.xlsx");
    new OrarFixTemplateWriter().Write(data.Teachers, settings, tempPath);

    ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
    using (var package = new ExcelPackage(new FileInfo(tempPath)))
    {
        var sheet = package.Workbook.Worksheets["Luni"];
        int teacherRow = 2 + data.Teachers.FindIndex(teacher => teacher.Id == pinned.TeacherId);
        int hourColumn = 2 + (pinClockHour - settings.StartingHour);
        sheet.Cells[teacherRow, hourColumn].Value = pinned.Class.Name;
        package.Save();
    }

    var fixedResult = new FixedScheduleReader().Read(tempPath, data, settings);
    Console.WriteLine($"Reader resolved {fixedResult.Assignments.Count} pin(s); warnings: {fixedResult.Warnings.Count}");
    foreach (var warning in fixedResult.Warnings.Take(10))
    {
        Console.WriteLine($"  warning: {warning}");
    }

    var grade9 = data.Classes.Where(classEntity => classEntity.Name.StartsWith("9")).ToList();
    var algorithm = new OrToolsScheduleAlgorithm { FixedAssignments = fixedResult.Assignments };
    var schedule = algorithm.GenerateMany(grade9, data.ClassSubjects, 1).FirstOrDefault();

    bool pinLanded = schedule?.TimeSlots.Any(slot =>
        slot.ClassSubject?.Id == pinned.Id && slot.Day == pinDay && slot.Hour == pinPeriod) ?? false;
    var pinnedActual = schedule?.TimeSlots.FirstOrDefault(slot => slot.ClassSubject?.Id == pinned.Id);

    Console.WriteLine($"Pin target: {pinned.Class.Name} {pinned.Subject.Name} ({pinned.Teacher.Name}) at {pinDay} {pinClockHour}:00 (period {pinPeriod}).");
    Console.WriteLine($"Schedule valid={schedule?.IsValid}, slots={schedule?.TimeSlots.Count ?? 0}.");
    Console.WriteLine(pinLanded
        ? "RESULT: PASS — pinned lesson placed exactly where requested."
        : $"RESULT: FAIL — pinned lesson landed at {pinnedActual?.Day} period {pinnedActual?.Hour}.");

    foreach (var error in (schedule?.GenerationErrors ?? new List<string>()).Take(5))
    {
        Console.WriteLine($"  generation error: {error}");
    }

    return;
}

if (args.Contains("--verify-language-groups"))
{
    RuntimeSchoolSettings.Current = new SchoolSettings();

    var data = new GetData();
    var algorithm = new OrToolsScheduleAlgorithm();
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
    var algorithm = new OrToolsScheduleAlgorithm();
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
    var algorithm = new OrToolsScheduleAlgorithm();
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
    var verifyAlgorithm = new OrToolsScheduleAlgorithm();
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

RuntimeSchoolSettings.CurrentExcelFormat = ExcelFormatSelector.SelectFromConsole();
Console.WriteLine();

string? dataExcelPath = null;
int dataExcelIndex = Array.IndexOf(args, "--data-excel") + 1;
if (dataExcelIndex > 0 && dataExcelIndex < args.Length)
{
    dataExcelPath = args[dataExcelIndex];
}

string? effectiveDataPath = dataExcelPath ?? DataPathResolver.Resolve(RuntimeSchoolSettings.Current.DataExcelPath);
OrarFixSelector.SelectFromConsole(effectiveDataPath);
Console.WriteLine();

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
