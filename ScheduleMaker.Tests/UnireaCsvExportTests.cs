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
/// Blocked hours are the interesting case, and the two writers now agree about them: whether a block
/// is printed is the <b>block's</b> business (<see cref="BlockedHourDisplay"/>), not the format's.
/// </para>
/// </summary>
public class UnireaCsvExportTests
{
    // English so the sheet names and day names in the assertions are readable, and an 08:00-14:00
    // day so the row labels are whole hours (the real settings ring at :30).
    private static readonly SchoolSettings Settings = new()
    {
        StartingHour = 8,
        StartingMinute = 0,
        LastStartingHour = 14,
        Language = "en-US",
    };

    /// <summary>
    /// One morning class and one afternoon class sharing room 15 (so they pair into a single
    /// column), one lesson each on Monday, plus a blocked hour on each of the class and the teacher.
    /// Both classes are on the one 08:00 timeline; the shift flag only decides which half of the
    /// column they head.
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

        // 5A period 0 = 08:00, 9A period 1 = 09:00 — one timeline, so no teacher clash either way.
        var schedule = new Schedule
        {
            TimeSlots = new List<TimeSlot>
            {
                Domain.Slot(1, morningAssignment, DayOfWeek.Monday, 0, "15"),
                Domain.Slot(2, afternoonAssignment, DayOfWeek.Monday, 1, "15"),
            },
            RequiredClassSubjects = new List<ClassSubject> { morningAssignment, afternoonAssignment },
        };

        // 5A period 2 = 10:00, blocked; and the teacher is blocked at 11:00. Both are NoShow (the
        // default), and both sit past their owner's last lesson on purpose: a hidden block must not
        // grow the grid a row to be invisible in.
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

    /// <summary>The teacher-sheet rows' name column, in sheet order (line 0 is the day title, 1 the header).</summary>
    private static string[] TeacherNames(string csv) =>
        Lines(csv).Skip(2).Select(line => line.Split(',')[1]).ToArray();

    // --- The bundle ---------------------------------------------------------------------------

    [Fact]
    public void ExportsOneFilePerUnireaSheetInWorkbookOrder()
    {
        var (schedule, classes) = BuildFixture();

        var files = new UnireaCsvExporter(Settings).BuildFiles(schedule, classes);

        Assert.Equal(
            new[]
            {
                "1_Elevi_Luni.csv", "2_Elevi_Marti.csv", "3_Elevi_Miercuri.csv",
                "4_Elevi_Joi.csv", "5_Elevi_Vineri.csv",
                "1_Profesori_Luni.csv", "2_Profesori_Marti.csv", "3_Profesori_Miercuri.csv",
                "4_Profesori_Joi.csv", "5_Profesori_Vineri.csv",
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

        var entry = zip.GetEntry("1_Elevi_Luni.csv");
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
            .Single(file => file.FileName == "1_Elevi_Luni.csv")
            .Content;

        var lines = Lines(csv);

        Assert.Equal("MONDAY,", lines[0]);       // title, padded to the sheet width
        Assert.Equal("ROOM,15", lines[1]);       // the shared home room
        Assert.Equal(",5A", lines[2]);           // morning class heads the column
        Assert.Equal("08:00,MAT", lines[3]);     // 5A's only lesson

        Assert.Equal(",", lines[4]);             // the gap between the two shifts' blocks

        // The afternoon block sits below, over the hours its own classes use — 09:00 here, because
        // that is where 9A's lesson actually is. Its class name sits under the block, with the
        // mirrored ROOM row below that.
        Assert.Equal("09:00,ROM", lines[5]);
        Assert.Equal(",9A", lines[6]);
        Assert.Equal("ROOM,15", lines[7]);
        Assert.Equal(2, lines.Count(line => line == "ROOM,15"));
    }

    [Fact]
    public void AnAfternoonClassMayBeTaughtInTheMorning()
    {
        var (schedule, classes) = BuildFixture();
        // The case the fixed shift start made impossible: 9A has to begin at 08:00 on a Tuesday.
        var afternoonAssignment = classes[1].ClassSubjects[0];
        schedule.TimeSlots.Add(Domain.Slot(9, afternoonAssignment, DayOfWeek.Tuesday, 0, "15"));

        string csv = new UnireaCsvExporter(Settings)
            .BuildFiles(schedule, classes)
            .Single(file => file.FileName == "2_Elevi_Marti.csv")
            .Content;

        var lines = Lines(csv);

        // The afternoon block reaches back to 08:00 and says so, rather than being labelled from a
        // shift start hour the lesson does not honour. (The block spans the week's afternoon hours,
        // so Monday's 09:00 lesson leaves an empty row under Tuesday's 08:00 one.)
        Assert.Equal("08:00,ROM", lines[5]);
        Assert.Equal("09:00,", lines[6]);
        Assert.Equal(",9A", lines[7]);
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
            .Single(file => file.FileName == "1_Elevi_Luni.csv")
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
            .Single(file => file.FileName == "1_Elevi_Luni.csv")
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
            .Single(file => file.FileName == "1_Elevi_Luni.csv")
            .Content;

        Assert.Equal("ROOM,15", Lines(csv)[1]);
    }

    // --- Blocked hours: hidden unless the block asks to be shown -------------------------------

    [Fact]
    public void ABlockedClassHourExportsAsAnEmptyCellWithNoNote()
    {
        var (schedule, classes) = BuildFixture();

        string csv = new UnireaCsvExporter(Settings)
            .BuildFiles(schedule, classes)
            .Single(file => file.FileName == "1_Elevi_Luni.csv")
            .Content;

        // 5A's block is past its last lesson, and a blocked hour is not a lesson — so the grid does
        // not grow a row for it, and nothing anywhere hints that the hour is special.
        Assert.DoesNotContain("10:00", csv);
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
            .Single(file => file.FileName == "1_Profesori_Luni.csv")
            .Content;

        var lines = Lines(csv);
        // The columns are the whole school day, 08:00 to 14:00, whatever the schedule uses.
        Assert.Equal("Id,Teacher,08:00,09:00,10:00,11:00,12:00,13:00,14:00", lines[1]);
        // 5A at 08:00, 9A at 09:00, and the 11:00 block left as empty as any free hour. The row
        // leads with the teacher's own id, which this fixture never sets — so the cell is blank.
        Assert.Equal(",POP ANA,5A,9A,,,,,", lines[2]);
    }

    [Fact]
    public void TeacherRowsAreOrderedByExternalIdThenByName()
    {
        var (schedule, classes) = BuildFixture();
        var morning = classes[0];
        var history = Domain.Subject(3, "IST");

        // Three more teachers with a lesson each, so all four appear on Monday's teacher sheet.
        var ionescu = Domain.Teacher(2, "IONESCU DAN");
        var avram = Domain.Teacher(3, "AVRAM ION");
        var barbu = Domain.Teacher(4, "BARBU ELENA");
        schedule.TimeSlots.Add(Domain.Slot(3, Domain.Assignment(3, morning, history, ionescu), DayOfWeek.Monday, 3));
        schedule.TimeSlots.Add(Domain.Slot(4, Domain.Assignment(4, morning, history, avram), DayOfWeek.Monday, 4));
        schedule.TimeSlots.Add(Domain.Slot(5, Domain.Assignment(5, morning, history, barbu), DayOfWeek.Monday, 5));

        // POP ANA and BARBU ELENA share an id, IONESCU DAN has none, AVRAM ION is last by value
        // — so neither the name, nor the domain id, nor plain text order ("10" before "2") can
        // produce the expected order on its own.
        morning.ClassSubjects[0].Teacher.ExternalId = "2";
        barbu.ExternalId = "02";
        avram.ExternalId = "10";

        string csv = new UnireaCsvExporter(Settings)
            .BuildFiles(schedule, classes)
            .Single(file => file.FileName == "1_Profesori_Luni.csv")
            .Content;

        Assert.Equal(
            new[] { "IONESCU DAN", "BARBU ELENA", "POP ANA", "AVRAM ION" },
            TeacherNames(csv));

        // And the leading column is that id itself, verbatim — Id then name, as on the schedule
        // page. "02" is printed as it was typed; only the sorting reads it as a number.
        Assert.Equal("Id,Teacher,08:00,09:00,10:00,11:00,12:00,13:00,14:00", Lines(csv)[1]);
        Assert.Equal(
            new[] { "", "02", "2", "10" },
            Lines(csv).Skip(2).Select(line => line.Split(',')[0]).ToArray());
    }

    [Fact]
    public void AShownBlockIsPrintedWithItsReasonAsTheName()
    {
        var (schedule, classes) = BuildFixture();
        // Same block, flipped to Show: the hour is still unschedulable, but now it is printed.
        classes[0].BlockedSlots.Single().Display = BlockedHourDisplay.Show;
        classes[0].ClassSubjects[0].Teacher.Restrictions.Single().Display = BlockedHourDisplay.Show;

        var files = new UnireaCsvExporter(Settings).BuildFiles(schedule, classes);

        // The grid grew a 10:00 row for it, and the cell reads the reason rather than a marker.
        var classLines = Lines(files.Single(file => file.FileName == "1_Elevi_Luni.csv").Content);
        Assert.Equal("10:00,Consiliu profesoral", classLines[5]);

        // The teacher's own 11:00 block prints in their row too. It carries no reason, so it falls
        // back to the localized BLOCKED label — an empty cell would read as a free hour.
        var teacherLines = Lines(files.Single(file => file.FileName == "1_Profesori_Luni.csv").Content);
        Assert.Equal(",POP ANA,5A,9A,,BLOCKED,,,", teacherLines[2]);
    }

    [Fact]
    public void TheWorkbookAndTheCsvAgreeAboutBlockedHours()
    {
        var (schedule, classes) = BuildFixture();
        classes[0].BlockedSlots.Single().Display = BlockedHourDisplay.Show;

        // One layout, one answer: the format no longer has a say in whether a block is printed.
        var sheets = new UnireaScheduleLayout(Settings).Build(schedule, classes);
        var classMonday = sheets.First(sheet => sheet.Name == "Elevi_Luni");

        var blockedRow = classMonday.Rows.Single(
            row => row.Kind == UnireaRowKind.Lesson && row.Cells[0] == "10:00");
        Assert.Equal("Consiliu profesoral", blockedRow.Cells[1]);

        // And nothing restates it under the grid any more — the cell says it.
        Assert.DoesNotContain(classMonday.Rows, row => row.Kind == UnireaRowKind.Note);
    }

    // --- A lesson taught outside its class's own room -----------------------------------------
    // The grid is keyed by class, one column per room, so an hour held somewhere else used to be
    // indistinguishable from one held in the column's room. It now carries the room on the subject.

    /// <summary>
    /// Pins 5A's column to room 15 before an away-room lesson is added. The home room is the room
    /// most of a class's *scheduled* hours are in, and the fixture gives 5A a single hour — so one
    /// two-room lesson would otherwise outvote it and the column would move to the very room the
    /// test is calling "away".
    /// </summary>
    private static void PinHomeRoomTo15(Schedule schedule, List<Class> classes)
    {
        var mathematics = classes[0].ClassSubjects[0];
        schedule.TimeSlots.Add(Domain.Slot(20, mathematics, DayOfWeek.Tuesday, 0, "15"));
        schedule.TimeSlots.Add(Domain.Slot(21, mathematics, DayOfWeek.Wednesday, 0, "15"));
    }

    /// <summary>The morning block's row for one ringing time, in the class's only column.</summary>
    private static string MorningCell(Schedule schedule, List<Class> classes, string clockLabel)
    {
        var monday = new UnireaScheduleLayout(Settings)
            .Build(schedule, classes)
            .First(sheet => sheet.Name == "Elevi_Luni");

        // First match: the morning block is written above the afternoon one, and both can cover the
        // same clock hour.
        return monday.Rows
            .First(row => row.Kind == UnireaRowKind.Lesson && row.Cells[0] == clockLabel)
            .Cells[1];
    }

    [Fact]
    public void ALessonOutsideTheColumnsRoomCarriesThatRoomOnItsSubject()
    {
        var (schedule, classes) = BuildFixture();
        PinHomeRoomTo15(schedule, classes);
        // 5A's column is room 15; sport is held in the gym, whose id is a name rather than a number
        // — a room is a string everywhere, so "sport" is as good an id as "15".
        var sport = Domain.Assignment(
            4, classes[0], Domain.Subject(4, "IST"), Domain.Teacher(3, "MARIN ANA"),
            preferredClassroom: "sport");
        schedule.TimeSlots.Add(Domain.Slot(10, sport, DayOfWeek.Monday, 1, "sport"));

        Assert.Equal("ISTsport", MorningCell(schedule, classes, "09:00"));
    }

    [Fact]
    public void ALessonInTheColumnsOwnRoomIsJustItsSubject()
    {
        var (schedule, classes) = BuildFixture();
        // Said out loud this time — the fixture's assignment carries no room at all, and this is the
        // case where it names exactly the room its column stands for.
        classes[0].ClassSubjects[0].PreferredClassroom = "15";

        Assert.Equal("MAT", MorningCell(schedule, classes, "08:00"));
    }

    [Fact]
    public void AnAssignmentTheWorkbookGivesNoRoomIsNotMarked()
    {
        // The synthetic "Room 905" label a placed lesson is stamped with is not a room anyone named,
        // so it must not end up glued to a subject code.
        var (schedule, classes) = BuildFixture();

        Assert.Equal("MAT", MorningCell(schedule, classes, "08:00"));
    }

    [Fact]
    public void ATwoRoomAssignmentIsMarkedWithTheRoomItsHourIsActuallyIn()
    {
        var (schedule, classes) = BuildFixture();
        PinHomeRoomTo15(schedule, classes);
        // Chemistry is taught sometimes in 5A's own room and sometimes in the lab, so the catalog
        // names both — but one HOUR is in one of them, and the solver stamped this one with room 15.
        // Reading the Sali list instead of the stamp marked every hour of this assignment "CHIlabC",
        // the ones held in the class's own room included, which made the suffix noise rather than the
        // signal it exists for: "this hour is somewhere else".
        var chemistry = Domain.Assignment(
            5, classes[0], Domain.Subject(5, "CHI"), Domain.Teacher(4, "DUMITRU ION"),
            preferredClassroom: "15, labC");
        schedule.TimeSlots.Add(Domain.Slot(11, chemistry, DayOfWeek.Monday, 1, "15"));

        Assert.Equal("CHI", MorningCell(schedule, classes, "09:00"));
    }

    [Fact]
    public void TheSameTwoRoomAssignmentSaysSoWhenItsHourIsInTheLab()
    {
        var (schedule, classes) = BuildFixture();
        PinHomeRoomTo15(schedule, classes);
        // Same catalog row, same cell, the other stamp — this is the hour the suffix exists for.
        var chemistry = Domain.Assignment(
            5, classes[0], Domain.Subject(5, "CHI"), Domain.Teacher(4, "DUMITRU ION"),
            preferredClassroom: "15, labC");
        schedule.TimeSlots.Add(Domain.Slot(11, chemistry, DayOfWeek.Monday, 1, "labC"));

        Assert.Equal("CHIlabC", MorningCell(schedule, classes, "09:00"));
    }

    [Fact]
    public void AnHourWhoseStampNamesNoSingleRoomStillListsEveryRoomItCouldBeIn()
    {
        var (schedule, classes) = BuildFixture();
        PinHomeRoomTo15(schedule, classes);
        // A schedule saved before the solver stamped one concrete room carries the whole Sali list,
        // so which of the two this hour took is unknowable. ClassroomHelper.GetOccupiedRooms falls
        // back to every declared room for exactly this case, and the cell names both rather than
        // picking one and being wrong half the time.
        var french = Domain.Assignment(
            5, classes[0], Domain.Subject(5, "FR"), Domain.Teacher(4, "DUMITRU ION"),
            preferredClassroom: "14, 16");
        schedule.TimeSlots.Add(Domain.Slot(11, french, DayOfWeek.Monday, 1, "14, 16"));

        Assert.Equal("FR14 / FR16", MorningCell(schedule, classes, "09:00"));
    }

    [Fact]
    public void ATeacherEarnsARowOnlyWhenTheyHaveSomethingToPrint()
    {
        var (schedule, classes) = BuildFixture();
        var blockedOnly = Domain.Teacher(2, "IONESCU DAN");
        Domain.Assignment(3, classes[0], Domain.Subject(3, "IST"), blockedOnly);
        var restriction = new TeacherRestriction { Day = DayOfWeek.Monday, Reason = "Concediu" };
        blockedOnly.Restrictions.Add(restriction);

        // Hidden block, no lessons: an all-empty row, so the teacher is left off the sheet.
        string hidden = new UnireaCsvExporter(Settings)
            .BuildFiles(schedule, classes)
            .Single(file => file.FileName == "1_Profesori_Luni.csv")
            .Content;
        Assert.DoesNotContain("IONESCU DAN", hidden);

        // Shown block: now there is something to print, so the row appears — all day, since the
        // restriction names no hours.
        restriction.Display = BlockedHourDisplay.Show;
        string shown = new UnireaCsvExporter(Settings)
            .BuildFiles(schedule, classes)
            .Single(file => file.FileName == "1_Profesori_Luni.csv")
            .Content;
        // Neither teacher has an id, so the sheet falls back to the name and IONESCU DAN leads —
        // and the first column prints that (blank) id, not the row's position.
        Assert.Contains(",IONESCU DAN,Concediu,Concediu", shown);
    }
}
