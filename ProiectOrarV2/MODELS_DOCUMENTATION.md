# School Schedule Models - Architecture Documentation

## Overview
This document describes the data model architecture for the school scheduling system.

## Core Models

### 1. **Subject** (Catalog/Reference Entity)
Represents a subject in the curriculum (e.g., Mathematics, Physics, English).

**Properties:**
- `Id`: Unique identifier
- `Name`: Subject name
- `MaxHoursPerDay`: Maximum hours of this subject that can be scheduled on the same day
  - Example: Math with 5h/week ? MaxHoursPerDay = 2 (distribute across multiple days)
  - Example: History with 2h/week ? MaxHoursPerDay = 1 (never on same day)
  - Used by backtracking algorithm to prevent over-concentration
- `MinConsecutiveHours`: Minimum hours that must be scheduled consecutively
  - Example: Lab subjects (Physics, Chemistry) ? MinConsecutiveHours = 2
  - Example: Regular subjects ? MinConsecutiveHours = 1 (no requirement)
  - Used by backtracking algorithm for block scheduling
- `PreferDistributedSchedule`: Preference to spread hours across different days

**Purpose:** Acts as a catalog of all subjects taught in the school with scheduling constraints.

**Design Rationale:**
- Integer constraints (vs. boolean flags) provide more flexibility for backtracking algorithms
- `MaxHoursPerDay` prevents cramming all hours of a subject into one day
- `MinConsecutiveHours` supports subjects requiring block periods (labs, workshops)

---

### 2. **Teacher** 
Represents a teacher in the school.

**Properties:**
- `Id`: Unique identifier
- `Name`: Teacher name
- `IsLocked`: If true, teacher has a fixed schedule that cannot be changed
- `UnavailableDays`: Days when teacher cannot teach
- `UnavailableHours`: Specific hours when teacher is unavailable
- `Restrictions`: Granular no-teaching rules for teacher availability
  - By default, every teacher is available on every school day and clock hour
  - `NoTeachingIn(day)` blocks the entire day
  - `NoTeachingIn(day, startClockHour, endClockHourExclusive)` blocks only that clock-hour interval on that day
- `ClassSubjects`: Navigation property - all teaching assignments

**Purpose:** Stores teacher information and constraints for scheduling.

---

### 2.1. **TeacherRestriction**
Represents one blocked teacher availability window.

**Properties:**
- `Day`: Day when teaching is blocked
- `StartClockHour` / `EndClockHourExclusive`: Optional real clock-hour window based on class shift settings
- `Reason`: Optional explanation shown in validation conflicts

**Examples:**
- `NoTeachingIn(Monday)` means the teacher cannot teach on Monday.
- `NoTeachingIn(Monday, 8, 12)` means the teacher cannot teach Monday from 8:00 until before 12:00.
- `NoTeachingIn(Tuesday, 13, 18)` blocks only Tuesday from 13:00 until before 18:00. It does not affect Wednesday or any other day.

**Important:** Teacher no-teaching rules must leave enough real timetable slots for that teacher's weekly assigned hours.

---

### 3. **Class**
Represents a class/grade (e.g., "10A", "11B").

**Properties:**
- `Id`: Unique identifier
- `Name`: Class name
- `IsMorningShift`: Whether class attends morning (8-14) or afternoon (14-20) shift
- `MaxHoursPerDay`: Maximum number of lessons per day
- `ClassSubjects`: Navigation property - subjects taught to this class
- `TimeSlots`: Navigation property - scheduled lessons

**Purpose:** Represents a group of students and their scheduling constraints.

---

### 4. **ClassSubject** (Junction/Assignment Entity)
Represents the assignment of a subject to a class with a specific teacher.
This is the **many-to-many relationship** between Class, Subject, and Teacher.

**Properties:**
- `Id`: Unique identifier
- `ClassId`: Foreign key to Class
- `SubjectId`: Foreign key to Subject
- `TeacherId`: Foreign key to Teacher
- `NumberOfHoursPerWeek`: How many lessons per week
- `ScheduledHours`: How many lessons have been scheduled so far
- `IsFullyScheduled`: Computed property (ScheduledHours >= NumberOfHoursPerWeek)

**Navigation Properties:**
- `Class`: The class entity
- `Subject`: The subject entity
- `Teacher`: The teacher entity

**Purpose:** Represents a specific teaching assignment (e.g., "John Smith teaches Mathematics to class 10A for 5 hours per week").

---

### 5. **TimeSlot** (Schedule/Lesson Entity)
Represents a scheduled lesson at a specific time.

**Properties:**
- `Id`: Unique identifier
- `ClassId`: Foreign key to Class
- `ClassSubjectId`: Foreign key to ClassSubject
- `Day`: Day of the week (Monday-Friday)
- `Hour`: Hour number (1-7 typically, representing 8:00-9:00, 9:00-10:00, etc.)
- `Classroom`: Optional classroom assignment

**Navigation Properties:**
- `Class`: The class entity
- `ClassSubject`: The teaching assignment

**Methods:**
- `ConflictsWith(TimeSlot other)`: Checks if two timeslots overlap

**Purpose:** Represents an actual scheduled lesson in the timetable.

---

### 6. **Schedule**
Represents a complete schedule for the school.

**Properties:**
- `Id`: Unique identifier
- `TimeSlots`: All scheduled lessons
- `CreatedAt`: When the schedule was created
- `IsValid`: Whether the schedule is conflict-free
- `Score`: Quality score (lower is better)

**Methods:**
- `GetConflicts()`: Validates the schedule and returns a list of conflicts

**Validation Checks:**
- Teacher conflicts (same teacher, same time)
- Class conflicts (same class, same time)
- Incomplete assignments (not all required hours scheduled)

---

## Relationships Diagram

```
Teacher (1) ???????? (*) ClassSubject (*) ???????? (1) Subject
                            ?
                            |
                            | (*)
                            |
                        Class (1)
                            |
                            | (*)
                            ?
                        TimeSlot
                            |
                            | (*)
                            ?
                        Schedule
```

## Data Flow Example

### Creating a Teaching Assignment:
1. Create a **Subject** (e.g., "Mathematics")
2. Create a **Teacher** (e.g., "John Smith")
3. Create a **Class** (e.g., "10A")
4. Create a **ClassSubject** linking them (e.g., "John Smith teaches Mathematics to 10A for 5h/week")

### Scheduling Lessons:
5. Create **TimeSlot** entries for each lesson (e.g., Monday Hour 1, Tuesday Hour 2, etc.)
6. Link each TimeSlot to the ClassSubject
7. Add all TimeSlots to a **Schedule**
8. Validate the Schedule to check for conflicts

## Key Design Decisions

### Why ClassSubject?
- **Problem:** We need to connect Classes, Subjects, and Teachers in a many-to-many relationship
- **Solution:** ClassSubject acts as a junction table with additional data (NumberOfHoursPerWeek)
- **Benefit:** Clear separation between "what needs to be taught" (ClassSubject) and "when it's taught" (TimeSlot)

### Why separate Subject from ClassSubject?
- **Subject** is a catalog/reference (Mathematics exists independently)
- **ClassSubject** is an assignment (John teaches Math to 10A)
- **Benefit:** Same subject can be taught by different teachers to different classes with different hour requirements

### Why TimeSlot instead of embedding in ClassSubject?
- **Flexibility:** One ClassSubject can have multiple TimeSlots throughout the week
- **Validation:** Easy to check for scheduling conflicts
- **Algorithms:** Scheduling algorithms can work with TimeSlot entities

## Usage Pattern

```csharp
// 1. Load data
var data = new GetData();

// 2. Access relationships
foreach (var teacher in data.Teachers)
{
    foreach (var assignment in teacher.ClassSubjects)
    {
        Console.WriteLine($"{teacher.Name} teaches {assignment.Subject.Name} " +
                         $"to {assignment.Class.Name} for {assignment.NumberOfHoursPerWeek}h/week");
    }
}

// 3. Create a schedule
var schedule = new Schedule();
var timeslot = new TimeSlot
{
    ClassId = classEntity.Id,
    ClassSubjectId = classSubject.Id,
    Day = DayOfWeek.Monday,
    Hour = 1
};
schedule.TimeSlots.Add(timeslot);

// 4. Validate
var conflicts = schedule.GetConflicts();
```

## Future Enhancements

Consider adding:
- **Classroom** model (with capacity, equipment)
- **Constraint** model (for more complex rules)
- **ScheduleHistory** (for versioning schedules)
- **Student** model (if individual student tracking is needed)
- **Break** model (for recess/lunch periods)
- **SchedulingPreferences** (soft constraints vs hard constraints)
