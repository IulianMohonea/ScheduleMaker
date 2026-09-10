namespace ProiectOrarV2.Algorithm.Localization
{
    public class Translations
    {
        public string OverviewSheetName { get; set; } = "Overview";
        public string OverviewTitle { get; set; } = "SCHOOL SCHEDULE OVERVIEW";
        public string GeneratedOn { get; set; } = "Generated on:";
        public string Status { get; set; } = "Status:";
        public string Valid { get; set; } = "VALID";
        public string Invalid { get; set; } = "INVALID";
        public string StatisticsHeader { get; set; } = "STATISTICS";
        public string TotalClasses { get; set; } = "Total Classes:";
        public string TotalScheduledLessons { get; set; } = "Total Scheduled Lessons:";
        public string TotalScore { get; set; } = "Total Score:";
        public string HardSubjectLatePenalty { get; set; } = "Hard Subject Late Penalty:";
        public string ActiveTeachers { get; set; } = "Active Teachers:";
        public string ConflictsHeader { get; set; } = "CONFLICTS";
        public string NoConflictsFound { get; set; } = "No conflicts found!";
        public string ClassSheetPrefix { get; set; } = "Class";
        public string ScheduleForClass { get; set; } = "Schedule for Class";
        public string ProfileLabel { get; set; } = "Profile";
        public string ShiftLabel { get; set; } = "Shift";
        public string Morning { get; set; } = "Morning";
        public string Afternoon { get; set; } = "Afternoon";
        public string HourLabel { get; set; } = "Hour";
        public string RoomLabel { get; set; } = "Room:";
        public string TeachersSheetName { get; set; } = "Teachers";
        public string TeachersTitle { get; set; } = "TEACHER SCHEDULES";
        public string TeacherLabel { get; set; } = "Teacher:";
        public string DayLabel { get; set; } = "Day";
        public string ClassLabel { get; set; } = "Class";
        public string SubjectLabel { get; set; } = "Subject";

        // Labels used by the "Orar Unirea" day-grid export.
        public string ClassesGridSheetPrefix { get; set; } = "Classes";
        public string TeachersGridSheetPrefix { get; set; } = "Teachers";
        public string RoomHeader { get; set; } = "ROOM";
        /// <summary>
        /// Head of the teacher sheets' first column — the school's own number for the teacher
        /// (<c>Teacher.ExternalId</c>), which is also what those sheets are ordered by. It used to
        /// head a plain row counter, hence the old "Nr."/"No."; "Id" is the same word either way.
        /// </summary>
        public string TeacherExternalIdHeader { get; set; } = "Id";
        public string TeacherNameHeader { get; set; } = "Teacher";
        public string ObservationsLabel { get; set; } = "Notes:";
        public string GermanGroupsNote { get; set; } = "German groups in room";

        // Blocked hours (teacher restrictions / class blocked periods) as they appear in the sheets.
        public string BlockedLabel { get; set; } = "BLOCKED";
        public string BlockedMark { get; set; } = "X";
        public string BlockedAllDay { get; set; } = "all day";
        public string BlockedNotesLabel { get; set; } = "Blocked:";
    }
}
