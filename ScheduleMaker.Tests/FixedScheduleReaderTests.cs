using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// <see cref="FixedScheduleReader"/> — turning an OrarFix workbook into HARD pins. The reader
/// warns and skips rather than throwing, so the warnings are as much a part of the contract as the
/// pins; both are checked here. Nothing is solved: this is parsing only.
/// </summary>
public class FixedScheduleReaderTests : IDisposable
{
    private readonly string _path = TempWorkbook.NewPath();
    private readonly SchoolSettings _settings = new() { StartingHour = 7, LastStartingHour = 18 };

    public void Dispose()
    {
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }

    /// <summary>POP ANA teaches 9A (morning) MAT, and 10A (afternoon) MAT.</summary>
    private static GetData BuildData()
    {
        var data = new GetData();
        data.Classes.Clear();
        data.Teachers.Clear();
        data.Subjects.Clear();
        data.ClassSubjects.Clear();

        var teacher = Domain.Teacher(1, "POP ANA");
        var mathematics = Domain.Subject(1, "MAT");
        var morning = Domain.Class(1, "9A");
        var afternoon = Domain.Class(2, "10A", morningShift: false);

        data.Teachers.Add(teacher);
        data.Subjects.Add(mathematics);
        data.Classes.Add(morning);
        data.Classes.Add(afternoon);
        data.ClassSubjects.Add(Domain.Assignment(1, morning, mathematics, teacher, hoursPerWeek: 4));
        data.ClassSubjects.Add(Domain.Assignment(2, afternoon, mathematics, teacher, hoursPerWeek: 4));
        return data;
    }

    private FixedScheduleResult Read(GetData? data = null) =>
        new FixedScheduleReader().Read(_path, data ?? BuildData(), _settings);

    [Fact]
    public void ACellPinsTheLessonAtTheClassLocalPeriodForThatClockHour()
    {
        TempWorkbook.WriteOrarFix(_path, "Luni", new[] { 7, 9 }, ("POP ANA", new[] { "9A", null }));

        var pin = Assert.Single(Read().Assignments);

        Assert.Equal(DayOfWeek.Monday, pin.Day);
        Assert.Equal(7, pin.ClockHour);
        Assert.Equal(0, pin.Period);          // 07:00 is period 0 of a 07:00 shift
        Assert.Equal("9A", pin.ClassSubject.Class.Name);
    }

    [Fact]
    public void AClockHourIsTheSamePeriodWhicheverShiftTheClassIsFlaggedAs()
    {
        TempWorkbook.WriteOrarFix(_path, "Marti", new[] { 13 }, ("POP ANA", new[] { "10A" }));

        var pin = Assert.Single(Read().Assignments);

        Assert.Equal(DayOfWeek.Tuesday, pin.Day);
        Assert.Equal(13, pin.ClockHour);
        // 13:00 is period 6 of a 07:00 day, for an afternoon-flagged class as for any other. It used
        // to be period 0, because the afternoon shift started at 13:00 and each shift counted its
        // own periods; there is one day now.
        Assert.Equal(6, pin.Period);
    }

    [Fact]
    public void AnHourOutsideTheSchoolDayIsSkippedWithAWarning()
    {
        // 06:00 is before the day's first hour — no class of either shift can be taught then.
        TempWorkbook.WriteOrarFix(_path, "Luni", new[] { 6 }, ("POP ANA", new[] { "9A" }));

        var result = Read();

        Assert.Empty(result.Assignments);
        Assert.Contains(result.Warnings, warning => warning.Contains("outside the school day"));
    }

    [Fact]
    public void AnHourBeforeAnAfternoonClassShiftIsStillPinned()
    {
        // A pin outranks the shift: 08:00 is early for an afternoon class, but a human saying the
        // lesson is there is exactly what ClassDayWindows widens that class's day for.
        TempWorkbook.WriteOrarFix(_path, "Luni", new[] { 8 }, ("POP ANA", new[] { "9A" }));

        var result = Read();

        var pin = Assert.Single(result.Assignments);
        Assert.Equal(8, pin.ClockHour);
        Assert.Equal(1, pin.Period);
    }

    [Fact]
    public void AnUnknownTeacherIsSkippedWithAWarning()
    {
        TempWorkbook.WriteOrarFix(_path, "Luni", new[] { 7 }, ("NECUNOSCUT", new[] { "9A" }));

        var result = Read();

        Assert.Empty(result.Assignments);
        Assert.Contains(result.Warnings, warning => warning.Contains("teacher 'NECUNOSCUT' is not in the loaded data"));
    }

    [Fact]
    public void AnUnknownClassIsSkippedWithAWarning()
    {
        TempWorkbook.WriteOrarFix(_path, "Luni", new[] { 7 }, ("POP ANA", new[] { "12Z" }));

        var result = Read();

        Assert.Empty(result.Assignments);
        Assert.Contains(result.Warnings, warning => warning.Contains("class '12Z' is not in the loaded data"));
    }

    [Fact]
    public void AClassTheTeacherDoesNotTeachIsSkippedWithAWarning()
    {
        var data = BuildData();
        data.Classes.Add(Domain.Class(3, "9B"));
        TempWorkbook.WriteOrarFix(_path, "Luni", new[] { 7 }, ("POP ANA", new[] { "9B" }));

        var result = Read(data);

        Assert.Empty(result.Assignments);
        Assert.Contains(result.Warnings, warning => warning.Contains("does not teach class 9B"));
    }

    [Fact]
    public void SeveralSubjectsForTheSameClassNeedTheSubjectSpelledOut()
    {
        var data = BuildData();
        var biology = Domain.Subject(2, "BIO");
        data.Subjects.Add(biology);
        data.ClassSubjects.Add(Domain.Assignment(
            3, data.Classes.First(item => item.Name == "9A"), biology, data.Teachers[0], hoursPerWeek: 2));

        TempWorkbook.WriteOrarFix(_path, "Luni", new[] { 7 }, ("POP ANA", new[] { "9A" }));
        var ambiguous = Read(data);

        Assert.Empty(ambiguous.Assignments);
        Assert.Contains(ambiguous.Warnings, warning => warning.Contains("Disambiguate with '9A:SUBJECT'"));

        TempWorkbook.WriteOrarFix(_path, "Luni", new[] { 7 }, ("POP ANA", new[] { "9A:BIO" }));
        var resolved = Read(BuildDataWithBiology());

        Assert.Equal("BIO", Assert.Single(resolved.Assignments).ClassSubject.Subject.Name);
    }

    [Fact]
    public void ASheetThatIsNotAWeekdayIsIgnoredWithAWarning()
    {
        TempWorkbook.WriteOrarFix(_path, "Instructiuni", new[] { 7 }, ("POP ANA", new[] { "9A" }));

        var result = Read();

        Assert.Empty(result.Assignments);
        Assert.Contains(result.Warnings, warning => warning.Contains("is not a recognised weekday"));
    }

    [Fact]
    public void OneTeacherPinnedToTwoClassesAtOnceIsFlaggedAsInfeasible()
    {
        // 07:00 for the morning class and 13:00 for the afternoon one are different clock hours, so
        // the clash has to be built on a single hour both classes can reach: 13:00 is period 6 of
        // the morning shift and period 0 of the afternoon one.
        TempWorkbook.WriteOrarFix(_path, "Luni", new[] { 13 }, ("POP ANA", new[] { "9A" }));
        var singlePin = Read();
        Assert.Single(singlePin.Assignments);
        Assert.Empty(singlePin.Warnings);

        TempWorkbook.Write(_path, package =>
        {
            var sheet = package.Workbook.Worksheets.Add("Luni");
            sheet.Cells["A1"].Value = "Profesor";
            sheet.Cells["B1"].Value = "13:00";
            sheet.Cells["A2"].Value = "POP ANA";
            sheet.Cells["B2"].Value = "9A";
            sheet.Cells["A3"].Value = "POP ANA";   // the same teacher on a second row
            sheet.Cells["B3"].Value = "10A";
        });

        var result = Read();

        Assert.Equal(2, result.Assignments.Count);
        Assert.Contains(result.Warnings, warning => warning.Contains("is pinned to multiple classes"));
    }

    [Fact]
    public void NoWorkbookMeansNoPinsAndNoComplaints()
    {
        var result = new FixedScheduleReader().Read(null, BuildData(), _settings);

        Assert.Empty(result.Assignments);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void AMissingWorkbookIsTreatedTheSameAsNone()
    {
        var result = new FixedScheduleReader().Read(TempWorkbook.NewPath(), BuildData(), _settings);

        Assert.Empty(result.Assignments);
        Assert.Empty(result.Warnings);
    }

    private static GetData BuildDataWithBiology()
    {
        var data = BuildData();
        var biology = Domain.Subject(2, "BIO");
        data.Subjects.Add(biology);
        data.ClassSubjects.Add(Domain.Assignment(
            3, data.Classes.First(item => item.Name == "9A"), biology, data.Teachers[0], hoursPerWeek: 2));
        return data;
    }
}
