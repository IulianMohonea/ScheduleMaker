using ProiectOrarV2.Algorithm.Import;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// The workbook schema and every derivation rule in <see cref="ExcelScheduleDataImporter"/> — the
/// single place that turns a school's spreadsheet into the model the solver consumes.
/// </summary>
public class ExcelImportTests
{
    private static ExcelScheduleDataImportResult Import(ExcelWorkbookSnapshot workbook) =>
        new ExcelScheduleDataImporter().Import(workbook);

    // --- Required sheets -----------------------------------------------------------------

    [Fact]
    public void Import_WithoutClassesSheet_Throws()
    {
        var workbook = Workbooks.Of(Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4)));

        var error = Assert.Throws<InvalidOperationException>(() => Import(workbook));
        Assert.Contains(Workbooks.ClassesSheetName, error.Message);
    }

    [Fact]
    public void Import_WithoutTeachersSheet_Throws()
    {
        var workbook = Workbooks.Of(Workbooks.ClassesSheet(("9A", "MAT", "12")));

        var error = Assert.Throws<InvalidOperationException>(() => Import(workbook));
        Assert.Contains(Workbooks.TeachersSheetName, error.Message);
    }

    [Fact]
    public void Import_SheetNameMatchIsCaseInsensitive()
    {
        var classes = Workbooks.ClassesSheet(("9A", "MAT", "12"));
        classes.Name = "CLASE - REZUMAT";
        var teachers = Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4));
        teachers.Name = "profesori - rezumat";

        var result = Import(Workbooks.Of(classes, teachers));

        Assert.Single(result.ClassSubjects);
    }

    // --- Row / column layout -------------------------------------------------------------

    [Fact]
    public void Import_ReadsDataFromRowFive_TreatingRowFourAsHeaders()
    {
        // The header row is spelled like data on purpose: only the row number keeps it out.
        var classes = Workbooks.Sheet(
            Workbooks.ClassesSheetName,
            new[] { "note" },
            null,
            null,
            new[] { "Clasa", "Materie", "Sali" },
            new[] { "9A", "MAT", "12" });
        var teachers = Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4));

        var result = Import(Workbooks.Of(classes, teachers));

        Assert.Equal(new[] { "9A" }, result.Classes.Select(item => item.Name));
        Assert.Equal(new[] { "MAT" }, result.Subjects.Select(item => item.Name));
        Assert.DoesNotContain(result.Subjects, subject => subject.Name == "Materie");
    }

    [Fact]
    public void Import_FindsRoomsColumnByHeader_SoLegacyFourColumnSheetsStillImport()
    {
        var teachers = Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4));

        var current = Import(Workbooks.Of(Workbooks.ClassesSheet(("9A", "MAT", "12")), teachers));
        var legacy = Import(Workbooks.Of(Workbooks.LegacyClassesSheet(("9A", "MAT", 4, "12")), teachers));

        // The hours column must not be mistaken for the rooms column.
        Assert.Equal("12", Assert.Single(current.ClassSubjects).PreferredClassroom);
        Assert.Equal("12", Assert.Single(legacy.ClassSubjects).PreferredClassroom);
    }

    [Fact]
    public void Import_DropsRowsWithBlankKeysOrNonPositiveHours()
    {
        var classes = Workbooks.ClassesSheet(("9A", "MAT", "12"), ("", "ROM", "13"));
        var teachers = Workbooks.TeachersSheet(
            ("POP ANA", "9A", "MAT", 4),
            ("POP ANA", "9A", "ROM", 0),
            ("", "9A", "BIO", 2),
            ("ION DAN", "9A", "", 2));

        var result = Import(Workbooks.Of(classes, teachers));

        var assignment = Assert.Single(result.ClassSubjects);
        Assert.Equal("MAT", assignment.Subject.Name);
    }

    // --- Classes, subjects, teachers ------------------------------------------------------

    [Fact]
    public void Import_TakesClassesFromBothSheets_OrderedByGradeThenName()
    {
        var classes = Workbooks.ClassesSheet(("10A", "MAT", "1"), ("5A", "MAT", "2"));
        var teachers = Workbooks.TeachersSheet(
            ("POP ANA", "9B", "MAT", 4),
            ("POP ANA", "5A", "MAT", 4),
            ("POP ANA", "10A", "MAT", 4));

        var result = Import(Workbooks.Of(classes, teachers));

        Assert.Equal(new[] { "5A", "9B", "10A" }, result.Classes.Select(item => item.Name));
    }

    [Theory]
    [InlineData("5A", true)]
    [InlineData("8B", true)]
    [InlineData("9A", false)]
    [InlineData("10G", false)]
    [InlineData("11C", true)]
    [InlineData("12F", true)]
    public void Import_SetsShiftFromGrade(string className, bool expectedMorning)
    {
        var result = Import(Workbooks.Of(
            Workbooks.ClassesSheet((className, "MAT", "1")),
            Workbooks.TeachersSheet(("POP ANA", className, "MAT", 4))));

        var classEntity = Assert.Single(result.Classes);
        Assert.Equal(expectedMorning, classEntity.IsMorningShift);
        Assert.Equal("Import Excel", classEntity.Profile);
        // No per-class daily limit is invented: the school day is the only bound.
        Assert.Null(classEntity.MaxHoursPerDay);
    }

    [Fact]
    public void Import_OneAssignmentPerTeacherRow_WithThatRowsHours()
    {
        // Two teachers on a single-code subject: two separate assignments, not one shared lesson.
        var result = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "MAT", "12")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4), ("ION DAN", "9A", "MAT", 2))));

        Assert.Equal(2, result.ClassSubjects.Count);
        Assert.Equal(new[] { 2, 4 }, result.ClassSubjects.Select(cs => cs.NumberOfHoursPerWeek).OrderBy(hours => hours));
        Assert.All(result.ClassSubjects, cs => Assert.Null(cs.ParallelGroupId));
    }

    [Fact]
    public void Import_PreferredClassroom_JoinsTheDistinctRoomsDeclaredForThatClassSubject()
    {
        var result = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "FR", "14, 16"), ("9A", "GER", "41")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "FR", 2), ("ION DAN", "9A", "GER", 2))));

        Assert.Equal("14, 16", result.ClassSubjects.Single(cs => cs.Subject.Name == "FR").PreferredClassroom);
        Assert.Equal("41", result.ClassSubjects.Single(cs => cs.Subject.Name == "GER").PreferredClassroom);
    }

    [Fact]
    public void Import_TaughtSubjectWithNoClassSummaryRow_GetsNoRoom()
    {
        var result = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "MAT", "12")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4), ("ION DAN", "9A", "BIO", 2))));

        var biology = result.ClassSubjects.Single(cs => cs.Subject.Name == "BIO");
        Assert.True(string.IsNullOrEmpty(biology.PreferredClassroom));
    }

    // --- Subject defaults ------------------------------------------------------------------

    [Theory]
    [InlineData(4)]
    [InlineData(11)]
    public void Import_DerivesNoDailyLimitForASubject(int weeklyHours)
    {
        // A subject's weekly load used to be spread over five days into a per-day cap
        // (ceil(hours / 5)). Import states what is taught and how much, not how it must be spread:
        // the cap is optional now and nothing invents one.
        var result = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "MAT", "12")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", weeklyHours))));

        Assert.Null(Assert.Single(result.Subjects).MaxHoursPerDay);
    }

    [Fact]
    public void Import_SportIsTheOnlyBlockSubject()
    {
        var result = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "EDF", "sala sport"), ("9A", "MAT", "12")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "EDF", 2), ("ION DAN", "9A", "MAT", 4))));

        // EDF still asks for its double hour — MinConsecutiveHours is a shape, not a limit, and is
        // untouched by dropping the daily caps.
        var sport = result.Subjects.Single(subject => subject.Name == "EDF");
        Assert.Equal(2, sport.MinConsecutiveHours);
        Assert.Null(sport.MaxHoursPerDay);
        Assert.False(sport.PreferDistributedSchedule);

        var mathematics = result.Subjects.Single(subject => subject.Name == "MAT");
        Assert.Equal(1, mathematics.MinConsecutiveHours);
        Assert.True(mathematics.PreferDistributedSchedule);
    }

    [Fact]
    public void Import_TwoTeachersOnACombinedCode_AreTwoOrdinaryAssignments()
    {
        // Two teachers each holding a 3h group used to be labelled one parallel split sharing a
        // cell. The grouping exemptions are retired: they are two plain 3h assignments, each in a
        // cell of its own, and no label is written.
        var result = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "FR/GER", "14")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "FR/GER", 3), ("ION DAN", "9A", "FR/GER", 3))));

        Assert.Equal(2, result.ClassSubjects.Count);
        Assert.All(result.ClassSubjects, cs => Assert.Equal(3, cs.NumberOfHoursPerWeek));
        Assert.All(result.ClassSubjects, cs => Assert.Null(cs.ParallelGroupId));
    }

    // --- No grouping labels ---------------------------------------------------------------------
    // The import used to derive ParallelGroupId for "/" codes taught by two teachers and the full
    // synchronized / combined / parallel label set for the second-language rows of grades 9–12. The
    // engine no longer honours any of them, so none is written: every teacher row is one ordinary
    // lesson, whatever its code, grade or teacher count.

    [Theory]
    [InlineData("9A", "MUZ/DES", "26")]
    [InlineData("9A", "FR", "14")]
    [InlineData("9C", "FR/GER", "14")]
    [InlineData("11E", "GER", "41")]
    [InlineData("8A", "FR", "14")]
    [InlineData("9A", "MAT", "12")]
    public void Import_WritesNoGroupingLabel(string className, string subjectCode, string room)
    {
        var result = Import(Workbooks.Of(
            Workbooks.ClassesSheet((className, subjectCode, room)),
            Workbooks.TeachersSheet(("POP ANA", className, subjectCode, 2), ("ION DAN", className, subjectCode, 2))));

        Assert.Equal(2, result.ClassSubjects.Count);
        Assert.All(result.ClassSubjects, cs =>
        {
            Assert.Null(cs.ParallelGroupId);
            Assert.Null(cs.SharedLessonGroupId);
            Assert.Null(cs.SynchronizedScheduleGroupId);
            Assert.Null(cs.DisplayAlias);
        });
    }

    // --- Coverage warnings ---------------------------------------------------------------------

    [Fact]
    public void Import_WarnsAboutASubjectDeclaredForAClassButTaughtByNobody()
    {
        var result = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "MAT", "12"), ("9A", "DES", "26")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4))));

        Assert.Equal(
            "9A - DES: listed in the class summary but no teacher summary row assigns it.",
            Assert.Single(result.Warnings));
    }

    [Fact]
    public void Import_WarnsAboutATaughtSubjectThatTheClassSummaryNeverGivesARoom()
    {
        var result = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "MAT", "12")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4), ("ION DAN", "9A", "MUZ/DES", 1))));

        Assert.Equal(
            "9A - MUZ/DES: taught but missing from the class summary, so it has no room.",
            Assert.Single(result.Warnings));
    }

    [Fact]
    public void Import_SheetsThatCoverEachOther_RaiseNoWarnings()
    {
        var result = Import(Workbooks.Of(
            Workbooks.ClassesSheet(("9A", "MAT", "12"), ("9A", "ROM", "12")),
            Workbooks.TeachersSheet(("POP ANA", "9A", "MAT", 4), ("ION DAN", "9A", "ROM", 4))));

        Assert.Empty(result.Warnings);
    }
}
