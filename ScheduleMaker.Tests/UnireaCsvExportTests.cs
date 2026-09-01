using System.IO.Compression;
using System.Text;
using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// The "Orar Unirea" CSV export and the layout it shares with the workbook exporter
/// (<see cref="UnireaScheduleLayout"/>). Schedules are built by hand — no engine runs — and the
/// settings are passed in explicitly, so these tests touch none of the process-wide statics.
/// <para>
/// The load-bearing difference between the two writers is blocked hours: the workbook marks them
/// with an <c>X</c> and explains each under the grid, the CSV treats them exactly like free hours.
/// </para>
/// </summary>
public class UnireaCsvExportTests
{
    // English so the sheet names and day names in the assertions are readable, and both shifts on
    // the hour so the row labels are bare clock hours (the default rings at :30).
    private static readonly SchoolSettings Settings = new()
    {
        StartingHourMorning = 8,
        StartingHourAfternoon = 13,
        StartingMinuteMorning = 0,
        StartingMinuteAfternoon = 0,
        Language = "en-US",
    };

    /// <summary>
    /// One morning class and one afternoon class sharing room 15 (so they pair into a single
    /// column), one lesson each on Monday, plus a blocked hour on each of the class and the teacher.
    /// </summary>
    private static (Schedule Schedule, List<Class> Classes) BuildFixture()
    {
        var teacher = Domain.Teacher(1, "POP ANA");
        var math = Domain.Subject(1, "MAT");
        var romanian = Domain.Subject(2, "ROM");

        var morning = Domain.Class(1, "5A");
        var afternoon = Domain.Class(2, "9A", morningShift: false);

        var morningAssignment = Domain.Assignment(1, morning, math, teacher);
        var afternoonAssignment = Domain.Assignment(2, afternoon, romanian, teacher);

        // 5A period 0 = 08:00, 9A period 1 = 14:00 — no teacher clash.
        var schedule = new Schedule
        {
            TimeSlots = new List<TimeSlot>
            {
                Domain.Slot(1, morningAssignment, DayOfWeek.Monday, 0, "15"),
                Domain.Slot(2, afternoonAssignment, DayOfWeek.Monday, 1, "15"),
            },
            RequiredClassSubjects = new List<ClassSubject> { morningAssignment, afternoonAssignment },
        };

        // 5A period 2 = 10:00, blocked; and the teacher is blocked at 11:00.
        morning.BlockedSlots.Add(new ClassBlockedSlot
        {
            Day = DayOfWeek.Monday,
            Period = 2,
            Reason = "Consiliu profesoral",
        });
        teacher.Restrictions.Add(new TeacherRestriction
        {
            Day = DayOfWeek.Monday,
            StartClockHour = 11,
            EndClockHourExclusive = 12,
        });

        return (schedule, new List<Class> { morning, afternoon });
    }

    private static IReadOnlyList<string> Lines(string csv) =>
        csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    // --- The bundle ---------------------------------------------------------------------------

    [Fact]
    public void ExportsOneFilePerUnireaSheetInWorkbookOrder()
    {
        var (schedule, classes) = BuildFixture();

        var files = new UnireaCsvExporter(Settings).BuildFiles(schedule, classes);

        Assert.Equal(
            new[]
            {
                "Classes MONDAY.csv", "Classes TUESDAY.csv", "Classes WEDNESDAY.csv",
                "Classes THURSDAY.csv", "Classes FRIDAY.csv",
                "Teachers MONDAY.csv", "Teachers TUESDAY.csv", "Teachers WEDNESDAY.csv",
                "Teachers THURSDAY.csv", "Teachers FRIDAY.csv",
            },
            files.Select(file => file.FileName));
    }

    [Fact]
    public void ZipHoldsEveryFileAsUtf8WithABom()
    {
        var (schedule, classes) = BuildFixture();

        byte[] archive = new UnireaCsvExporter(Settings).BuildZip(schedule, classes);

        using var stream = new MemoryStream(archive);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.Equal(10, zip.Entries.Count);

        var entry = zip.GetEntry("Classes MONDAY.csv");
        Assert.NotNull(entry);
        using var entryStream = entry!.Open();
        using var buffer = new MemoryStream();
        entryStream.CopyTo(buffer);
        byte[] bytes = buffer.ToArray();

        // Without the BOM Excel opens the file in the system codepage and mangles the diacritics.
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes.Take(3));
    }

    // --- The class day grid -------------------------------------------------------------------

    [Fact]
    public void ClassDayGridIsRoomCentricWithBothShiftsInOneColumn()
    {
        var (schedule, classes) = BuildFixture();

        string csv = new UnireaCsvExporter(Settings)
            .BuildFiles(schedule, classes)
            .Single(file => file.FileName == "Classes MONDAY.csv")
            .Content;

        var lines = Lines(csv);

        Assert.Equal("MONDAY,", lines[0]);       // title, padded to the sheet width
        Assert.Equal("ROOM,15", lines[1]);       // the shared home room
        Assert.Equal(",5A", lines[2]);           // morning class heads the column
        Assert.Equal("08:00,MAT", lines[3]);     // first morning period
        Assert.Equal("09:00,", lines[4]);        // free

        // The afternoon block is labelled with its own shift's start, and its class name sits under
        // the block, with the mirrored ROOM row below that.
        Assert.Contains("13:00,", lines);
        Assert.Contains("14:00,ROM", lines);
        Assert.Contains(",9A", lines);
        Assert.Equal(2, lines.Count(line => line == "ROOM,15"));
    }

    [Fact]
    public void EveryLineHasTheSameFieldCount()
    {
        var (schedule, classes) = BuildFixture();

        foreach (var file in new UnireaCsvExporter(Settings).BuildFiles(schedule, classes))
        {
            var counts = Lines(file.Content).Select(line => line.Split(',').Length).Distinct();
            Assert.Single(counts);
        }
    }

    [Fact]
    public void FieldsHoldingACommaAreQuoted()
    {
        var (schedule, classes) = BuildFixture();

        // The German-groups observation is the line that carries a comma: it lists every room a GER
        // group is taught in that is not the class's home room.
        var teacher = classes[0].ClassSubjects[0].Teacher;
        var german = Domain.Assignment(4, classes[0], Domain.Subject(4, "GER"), teacher, hoursPerWeek: 2);
        schedule.TimeSlots.Add(Domain.Slot(3, german, DayOfWeek.Monday, 3, "41"));
        schedule.TimeSlots.Add(Domain.Slot(4, german, DayOfWeek.Monday, 4, "27"));

        string csv = new UnireaCsvExporter(Settings)
            .BuildFiles(schedule, classes)
            .Single(file => file.FileName == "Classes MONDAY.csv")
            .Content;

        Assert.Contains("\"German groups in room 27, 41\"", csv);
    }

    // --- Home rooms: the schedule first, the catalog for a class with no hours yet -------------

    [Fact]
    public void AClassWithNoScheduledHoursTakesItsHomeRoomFromTheCatalog()
    {
        var teacher = Domain.Teacher(1, "POP ANA");
        var mat = Domain.Subject(1, "MAT");
        var morning = Domain.Class(1, "6B");
        var afternoon = Domain.Class(2, "10C", morningShift: false);

        var morningAssignment = Domain.Assignment(1, morning, mat, teacher, 2);
        var afternoonAssignment = Domain.Assignment(2, afternoon, mat, teacher, 2);
        morningAssignment.PreferredClassroom = "21";
        afternoonAssignment.PreferredClassroom = "21";

        // Nothing placed yet — the only room information there is comes from the assignments.
        var schedule = new Schedule
        {
            RequiredClassSubjects = new List<ClassSubject> { morningAssignment, afternoonAssignment },
        };

        string csv = new UnireaCsvExporter(Settings)
            .BuildFiles(schedule, new List<Class> { morning, afternoon })
            .Single(file => file.FileName == "Classes MONDAY.csv")
            .Content;

        var lines = Lines(csv);

        // One room-21 column, the two shifts stacked in it — not two blank-room columns.
        Assert.Equal("ROOM,21", lines[1]);
        Assert.Equal(",6B", lines[2]);
        Assert.Contains(",10C", lines);
        Assert.Equal(2, lines.Count(line => line == "ROOM,21"));
    }

    [Fact]
    public void AScheduledRoomBeatsTheCatalogRoom()
    {
        var (schedule, classes) = BuildFixture();
        // The catalog says 99, the timetable says 15. What is actually happening wins.
        foreach (var assignment in classes.SelectMany(classEntity => classEntity.ClassSubjects))
        {
            assignment.PreferredClassroom = "99";
        }

        string csv = new UnireaCsvExporter(Settings)
            .BuildFiles(schedule, classes)
            .Single(file => file.FileName == "Classes MONDAY.csv")
            .Content;

        Assert.Equal("ROOM,15", Lines(csv)[1]);
    }

    // --- Blocked hours: empty in the CSV, marked in the workbook ------------------------------

    [Fact]
    public void ABlockedClassHourExportsAsAnEmptyCellWithNoNote()
    {
        var (schedule, classes) = BuildFixture();

        string csv = new UnireaCsvExporter(Settings)
            .BuildFiles(schedule, classes)
            .Single(file => file.FileName == "Classes MONDAY.csv")
            .Content;

        // 5A's blocked period 2 is the 10:00 row: empty, exactly like the free 09:00 row above it.
        Assert.Contains("10:00,", Lines(csv));
        Assert.DoesNotContain("X", csv);
        Assert.DoesNotContain("Consiliu profesoral", csv);
        Assert.DoesNotContain("Blocked:", csv);
    }

    [Fact]
    public void ABlockedTeacherHourExportsAsAnEmptyCell()
    {
        var (schedule, classes) = BuildFixture();

        string csv = new UnireaCsvExporter(Settings)
            .BuildFiles(schedule, classes)
            .Single(file => file.FileName == "Teachers MONDAY.csv")
            .Content;

        var lines = Lines(csv);
        // Nr. | Teacher | 08:00 … 14:00 — the teacher's 11:00 block is the fifth hour column.
        Assert.Equal("No.,Teacher,08:00,09:00,10:00,11:00,12:00,13:00,14:00", lines[1]);
        Assert.Equal("1,POP ANA,5A,,,,,,9A", lines[2]);
    }

    [Fact]
    public void TheWorkbookLayoutStillMarksAndExplainsBlockedHours()
    {
        var (schedule, classes) = BuildFixture();

        // Same layout, the workbook's setting: this is the one behaviour the CSV deliberately drops.
        var sheets = new UnireaScheduleLayout(Settings, markBlockedHours: true).Build(schedule, classes);
        var classMonday = sheets.First(sheet => sheet.Name == "Classes MONDAY");

        var blockedRow = classMonday.Rows.Single(
            row => row.Kind == UnireaRowKind.Lesson && row.Cells[0] == "10:00");
        Assert.Equal("X", blockedRow.Cells[1]);

        var note = Assert.Single(classMonday.Rows, row => row.Kind == UnireaRowKind.Note);
        Assert.Equal("Blocked: 5A 10:00 (Consiliu profesoral)", note.Cells[0]);

        var teacherMonday = sheets.First(sheet => sheet.Name == "Teachers MONDAY");
        var teacherRow = Assert.Single(
            teacherMonday.Rows, row => row.Kind == UnireaRowKind.TeacherRow);
        Assert.Equal("X", teacherRow.Cells[5]); // the 11:00 column
    }

    [Fact]
    public void ATeacherWhoseOnlyEntryIsABlockedHourIsLeftOutOfTheCsv()
    {
        var (schedule, classes) = BuildFixture();
        var blockedOnly = Domain.Teacher(2, "IONESCU DAN");
        Domain.Assignment(3, classes[0], Domain.Subject(3, "IST"), blockedOnly);
        blockedOnly.Restrictions.Add(new TeacherRestriction { Day = DayOfWeek.Monday });

        string csv = new UnireaCsvExporter(Settings)
            .BuildFiles(schedule, classes)
            .Single(file => file.FileName == "Teachers MONDAY.csv")
            .Content;

        // With blocks printed as empty cells their row would carry nothing at all; the workbook
        // keeps it, because there its X marks need somewhere to appear.
        Assert.DoesNotContain("IONESCU DAN", csv);

        var sheets = new UnireaScheduleLayout(Settings, markBlockedHours: true).Build(schedule, classes);
        var teacherMonday = sheets.First(sheet => sheet.Name == "Teachers MONDAY");
        Assert.Contains(
            teacherMonday.Rows,
            row => row.Kind == UnireaRowKind.TeacherRow && row.Cells[1] == "IONESCU DAN");
    }
}
