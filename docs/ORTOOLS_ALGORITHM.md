# The scheduling engine — Google OR-Tools CP-SAT

> **Purpose**: how the one engine builds a timetable. It is a CP-SAT model in which every rule
> `Schedule.GetConflicts` validates is a structural constraint, plus an objective the validator has
> no opinion about. Domain-model background is in
> [SCHEDULEMAKER_CONTEXT.md § 2](SCHEDULEMAKER_CONTEXT.md#2-domain-model); the critical
> period-vs-clock-hour convention is § 2.2 there. File-level routing is in
> [CODE_MAP.md](CODE_MAP.md).

**There is only one engine.** The early-first backtracking search (`EarlyFirstScheduleAlgorithm` and
its `ConstraintScheduling/` helpers) was deleted — see [§ 7](#7-what-was-removed-and-where-it-went)
for what went where and why. Nothing chooses an engine any more: no `AlgorithmChoice`, no
`ScheduleAlgorithmFactory`, no picker on the Generate page.

The whole run, in one line:

```
ClassDayWindows → ScheduleFeasibilityChecker → ScheduleBlockFactory → OrToolsModelBuilder
      → CpSolver ⟳ (no-good cuts) → OrToolsSolutionReader → Schedule.GetConflicts
      → ScheduleCandidateSelector
```

---

## 1. Shared building blocks (`Algorithm/Scheduling/`)

### 1.1 `ScheduleBlock` / `ScheduleBlockFactory`

A **block** is the unit of placement: one `ClassSubject`'s run of `Length` consecutive periods on
one day.

- One assignment, one set of blocks; nothing ties two assignments together. (Assignments used to be
  grouped by `SynchronizedScheduleGroupId` into blocks placed as one, while `ParallelGroupId` and
  `SharedLessonGroupId` were occupancy *exemptions* — all three are retired, [§ 3.2](#32-occupancy-units--no-exemptions).)
- Weekly hours are chopped into runs of `blockLength = max(1, MinConsecutiveHours)`, the last run
  taking the remainder — this is how `MinConsecutiveHours` (2 for sport) becomes a double period.
- Each block carries its class's window (`ClassDayWindows.For`, § 1.2) as
  `MinPeriodInclusive`/`MaxPeriodExclusive` — the school day unless the class set its own
  `MaxHoursPerDay`, widened by any pin.
- `ScheduleBlockFactory.Build` still has an `out errors` parameter for its caller's sake; it is
  always empty now, there being no grouping left for a catalog to disagree about.

> This used to be two types — a `ScheduleBlock` the legacy search consumed and an `OrToolsBlock` the
> model builder converted it into. One engine, one block.

### 1.2 `ClassDayWindows` — the shifts, settled first

Each class's **day window** on the shared period axis, worked out before anything else runs:

- `SchoolSettings.GetDayWindow(class)` gives the shift's own window — `[0, PeriodsPerDay)` for a
  morning class, `[AfternoonStartingHour − StartingHour, PeriodsPerDay)` for an afternoon one (4 → 8
  periods, 11:30 to 18:30 with the Unirea numbers). `Class.MaxHoursPerDay` shortens it from that
  floor. Which shift a class is on is `Class.IsMorningShift`, set at import from
  `SchoolSettings.AfternoonGrades` (`[9, 10]`).
- then every window is **widened to hold each pin's period**. "Afternoon classes start at 11:30
  *unless* something is already there earlier for that class" — a pin is that something, and a floor
  that refused it would turn a human instruction into an unsatisfiable model. (Every
  `FixedAssignment` handed to the engine widens a window; which board lessons become one is
  `TimeSlot.HardPinned` plus the *Keep the current timetable* switch — see
  [WEB_APP.md § 6.2](WEB_APP.md#62-schedulegenerationservice--bridge-to-the-engine).)

**Both ends are hard, the start is not fixed.** A morning class's day begins at period 0 or 1 (07:30
or 08:30, `MorningLatestStartingHour`) and never later; an afternoon class's no earlier than period 4
(11:30) and as late as its hours allow. Between those bounds the start is free and merely priced
(§ 3.3 (5)), which is what "11:30, or 13:30 if it has to be" means. Fixing the start with an equality
was tried and reverted: with every class's frame nailed, the teacher assignment had no slack left and
real data came back INFEASIBLE.

A shift is a window and never a second origin: period 4 is 11:30 for everybody, so a teacher, a room
and a pin all stay comparable on one axis. (It *was* an origin once — an afternoon class's period 0
meant 11:00 — which is why every check had to know which axis it was on, and why a teacher who taught
both shifts was mis-scored.) Everything downstream reads these windows: the block domains
(§ 1.1), the daily-load cap (§ 1.3), the occupancy variables, the no-holes rule and the late-start
penalty (§ 3.3), and the pre-flight checks (§ 1.4).

### 1.3 `ClassDailyLoadPlan`

Spreads each class's weekly total evenly over Monday–Friday: `baseHours = weekly / 5`, the first
`weekly % 5` days get +1, each day clamped to `GetScheduleWindowPeriods(class)`. The weekly total
is the plain sum of the class's assignment hours (`CountTimetableHours`). `GetTargetHours(classId, day)` is an **exact** daily
requirement in the model — that is what keeps Friday from being left short — and
`Schedule.GetDailyLoadConflicts` validates the same numbers afterwards.

`GetWeeklyTargetHours(classId)` is what the five targets actually add up to. It is less than the
class's weekly total exactly when a daily limit clamped a day, which is a proof of infeasibility and
is reported as one (§ 1.3).

### 1.4 `ScheduleFeasibilityChecker` — say what ran out, before solving

Seven pigeonhole counts, run before the model is built. None of them looks at interactions, so passing
them all means nothing; failing one means **no timetable exists**, and naming the resource beats 30
seconds of solving followed by `INFEASIBLE`.

| Check | Fails when |
|---|---|
| Teacher | required hours (every hour of every assignment) > `TeacherRestrictionHelper.CountAvailableSchoolSlots` |
| Assignment | `NumberOfHoursPerWeek` > available class slots, **or** > `availableDays × Subject.MaxHoursPerDay` (that second ceiling does not exist when the subject has no limit) |
| Class week | weekly hours > what five day windows can hold — the message names the shift, since a class on the afternoon shift has 8 periods a day rather than 12 |
| Class day | a day's target > the window's periods left after that class's **blocked hours** |
| Classroom (week) | hours confined to a **pool** of rooms > `pool size × 5 × PeriodsPerDay`. With one room that is "this room is over its week"; with two labs offered as alternatives it is "these two together are", which no per-room count sees. Lessons that may share a room count once |
| Classroom (day) | for a room a lesson has no choice about: hours it must hold on one day > `PeriodsPerDay` — sharper than the week, since a class can only move an hour out of the room if it has hours elsewhere at all |
| Pins vs the day | **pinned** cells for one class on one day > that day's `ClassDailyLoadPlan` target. Cells, not pins: a class's split groups share one hour |
| Pins vs the assignment | pinned cells for one assignment > its `NumberOfHoursPerWeek` |

The two pin counts exist because the web editor keeps a timetable by **pinning all of it** (WEB_APP
§ 6.2). The moment the catalog under it loses hours — an assignment cut, a subject deleted — the board
asks for hours the plan no longer has, and a pin cannot be dropped to make room. Without these the
only symptom is `INFEASIBLE`; with them the message names the class and the day and says to generate
without keeping the current timetable. They only see what *counting* can prove: a kept timetable that
merely leaves the solver no room to re-arrange (an hour blocked under it, a teacher restricted) still
reaches the solver, which is why `DescribeFailedSolve` leads with the pin count whenever a refused run
was given pins.

The room checks are the ones that catch real data, because a room is the scarcest thing in a school
and the workbook is imprecise about it. Two findings on `Date_Reale_v2.xlsx`, both fixed in the
workbook rather than the model: every hour of a class named that class's own room, so nine shared
rooms needed 13–14 hours of a 12-period day; and once sport, IT and the science labs were named,
informatics alone asked 100 hours of a single lab — which is why `INF` now names two (`labI1, labI2`,
a 120-hour pool for 100 hours), and why the week check counts pools rather than rooms.

These checks were the legacy engine's "pre-flight" pass. They are the part worth keeping — the
diagnosis does not depend on how a timetable is searched for — so they now live beside the daily-load
plan and are unit-tested in `Tests/ScheduleFeasibilityTests.cs` (no solving involved).

---

## 2. The engine — `OrToolsScheduleAlgorithm`

### 2.1 Pipeline

`GenerateBestMany(classes, allClassSubjects, maximumSchedules, candidatePoolSize)`:

1. Filter `ClassSubjects` to the selected classes. **Nothing is mutated** — unlike the legacy search
   this engine never writes `ClassSubject.ScheduledHours`, so the catalog it is handed comes back
   untouched.
2. `ScheduleFeasibilityChecker.FindBlockingProblems` → any hit returns an invalid `Schedule` whose
   `GenerationErrors` are those messages.
3. `ScheduleBlockFactory.Build` → block errors do the same.
4. `OrToolsModelBuilder.Build` **once** → build errors (an empty placement domain, an unplaceable
   pin) do the same.
5. Solve up to `maximumSchedules` times, adding a **no-good cut** after each solution (a `BoolOr`
   over the negations of the chosen placement literals) so the next solve must differ.
6. Every solution is read back into `TimeSlot`s and re-validated through the shared
   `Schedule.GetConflicts` + `GetDailyLoadConflicts` + `GetClassScheduleHoleConflicts`. A solved
   model should never trip these; the check is the assertion that the model and the validator still
   say the same thing.
7. `ScheduleCandidateSelector.SelectForExport` orders what comes back (§ 4.3).

### 2.2 The time budget

```csharp
public int TimeLimitSeconds      { get; set; } = 30;   // one solve
public int TotalTimeLimitSeconds { get; set; } = 120;  // the whole call
public int SearchWorkers         { get; set; } = 8;
```

Each solve gets `min(TimeLimitSeconds, budget left)`; the first solve always gets its full slice.
Without the total budget, asking for the export's default ten schedules bought ten full-length
solves — five minutes — for solutions that can only tie or lose against the first one (each is the
optimum of a strictly smaller problem). The loop stops early when the budget runs out and returns
what it has.

### 2.3 When no schedule comes back

The solver status is not thrown away, because the two failures need opposite responses:

- **`Infeasible`** — proved: *something rules out every arrangement*. The message points at fixed
  pins, blocked hours and shared rooms. Raising the time limit cannot help.
- anything else (`Unknown`, i.e. the time limit) — *the search ran out of time and proved nothing*.
  The message says to raise the limit or relax the tightest inputs.

`FixedAssignments` (OrarFix pins plus the web editor's hand-placed lessons, see
[FIXED_HOURS.md](FIXED_HOURS.md)) is the most common cause of a genuine `Infeasible`, because pins
are HARD.

---

## 3. The model — `OrToolsModelBuilder`

### 3.1 Variables

One boolean per feasible block start: `s_b{block}_d{day}_p{start}`, created only inside the block's
window — `MinPeriodInclusive ≤ start` and `start + Length ≤ MaxPeriodExclusive`, the intersection of
its member classes' day windows (§ 1.2) — **and** where every covered period is teachable by every
member (`IsPlacementFeasible` → `TeacherRestrictionHelper.CanTeach`). This natively encodes
`MinConsecutiveHours` and the shift.

The feasibility filter is also where **blocked hours** bite: a teacher's `Restrictions` and a class's
`BlockedSlots` remove the covering variables outright, so a blocked cell is not something the
objective weighs against — it shrinks the model. See
[FIXED_HOURS.md § 5](FIXED_HOURS.md#5-blocked-hours--the-inverse-of-a-pin).

A block with **no** feasible start is a build error, and `DescribeEmptyDomain` says which of the two
reasons it was: a day too short for the consecutive run it needs, or the restrictions and blocked
hours that took every cell (quoting up to three of them, in the words
`TeacherRestrictionHelper.GetRestrictionViolation` uses). The old message blamed the teacher for all
of these and sent the reader to the wrong catalog page.

### 3.2 Occupancy units — no exemptions

Every block is its own *unit*. Per class cell and per teacher hour, the covering blocks are counted
(`BindUnitSum`: each unit an indicator, the indicators summed into a `BoolVar` counter), and because
the counter is a boolean, `Σ units == counter` also forces `Σ units ≤ 1` — that equality **is** the
no-double-booking rule. Two lessons in one class cell collide; two classes in one teacher hour
collide; whatever labels they carry.

**What used to be here.** `Schedule.GetConflicts` used to exempt a class cell holding several lessons
of one `ParallelGroupId` (the French and German halves of a split class) and a teacher holding
several classes of one `SharedLessonGroupId` (one combined lesson), and the model merged such blocks
into one unit; a `SynchronizedScheduleGroupId` made `ScheduleBlockFactory` place a grade's language
lessons as one block. All three were retired in one change — model, validator, pre-flight, room
helper and importer — and the labels are now inert (SCHEDULEMAKER_CONTEXT § 2.3). `BindUnitSum`
survives because it is the cell counter, not because anything is merged.

> ⚠️ **Why they went.** The parallel-group exemption let *different* lessons of a group share a cell
> — and, on its own, let the first and second hour of **one** lesson share it too, since both carried
> the group key. The solver did exactly that: the class's cell count still matched its daily plan
> while it was taught an hour less, the validator — asking only "same group?" — agreed, and
> `Date_Reale` came back with eleven such lessons (one 5-hour French in *two* cells). It surfaced when
> the web editor started keeping a board as pins: "exactly one placement of this lesson covers this
> cell" is the honest reading, the second stacked hour had no cell left, and the run was refused —
> the CP-SAT assumption core narrowed it to the 25 pins of one class. Two repairs were tried (a
> per-hour key, then a per-lesson-per-cell constraint) before the exemptions themselves were retired.

### 3.3 Constraints in build order

1. **Exactly once per block**: `Σ starts == 1`.
2. **HARD pins**: `Σ vars covering (classSubject, day, period) == 1`, **enforced by a literal of its
   own that the model then assumes** (`CpModel.AddAssumption`); an unplaceable pin is a build error
   naming the lesson and the slot. Assuming every pin is the same model as forcing it, but an
   infeasible solve can hand back `SufficientAssumptionsForInfeasibility()` — a subset of pins that
   already proves it — which `OrToolsScheduleAlgorithm.DescribeInfeasiblePins` turns back into
   "12E/IST (ATARCICOV ADRIAN) — Wednesday, period 2 (08:30)". That matters because the web editor
   keeps a timetable by pinning **all** of it (WEB_APP § 6.2): with a thousand pins, "no timetable
   satisfies these constraints" is unusable, while a list of four lessons is something to act on.
   The core is a *sufficient* set, not a minimal one — on a fully pinned board CP-SAT routinely
   returns **every** assumption, which says nothing — so `DiagnosePins` does the work itself, on the
   failure path only and inside `DiagnosisTimeLimitSeconds` (60):

   1. **Solve once with the assumptions cleared.** Still infeasible ⇒ the pins are innocent: the
      catalog has no timetable however the board is arranged, and the message says so instead of
      sending someone to delete lessons that were never the problem. Solvable ⇒ the conflict really
      is among the pins. Neither (a timeout) ⇒ say that, and suggest the one-click experiment.
   2. **Halve and keep the impossible half**, repeatedly, restoring `Assumptions` on the proto each
      time. A conflict living in one half falls out in a handful of solves; one that straddles stops
      early, and whatever set is reported is still genuinely impossible. Every solve here is
      `num_search_workers:1` — a parallel search reports a core far less often.
3. **Class occupancy**: per class/day/period, every covering block is a unit, bound to an
   `occupancy` boolean (§ 3.2) — so two lessons of one class in one cell collide.
4. **Exact daily load**: `Σ occupancy over the day == ClassDailyLoadPlan.GetTargetHours(class, day)`.
5. **No holes, one run, inside both ends of the shift**: rising-edge variables over the class's
   **window** with `Σ edges ≤ 1` give one contiguous run; an edge past
   `SchoolSettings.GetLatestStartPeriod(class)` is forced to 0, which is the morning shift's 08:30
   bound; and each late start costs `LateDayStartPenaltyPerPeriod` (10) ×
   `(period − window.FirstPeriod)` so the run sits as early as it can. Measuring from the shift's own
   first period is what makes an afternoon class beginning at 11:30 *on time* rather than four periods
   late; blocked hours at the start of the day are skipped, so "the shift's hour" means the first one
   actually free.
   - The edge chain runs along the class's **available** periods (the day minus that class's blocked
     hours), so a blocked hour is neither a gap the run must not cross nor a cell the run must reach.
     Blocking one hour in the middle of a day used to make that day unschedulable, and blocking the
     last hour made it doubly so. `Schedule.GetClassScheduleHoleConflicts` skips blocked hours the
     same way, so the model and the validator agree.
   - Two things had to be true at once, and getting there took three attempts: a morning class
     must not drift into the afternoon (it did, when a soft room term outbid the day-start price),
     and the day must still be able to begin later when something hard forces it (it could not, when
     the start was an equality). Hard bounds on both ends of the shift plus a light price inside them
     is what satisfies both.
6. **Shared classroom**, in two halves. A lesson claims exactly the rooms
   `ClassroomHelper.GetOccupiedRooms` reports for it — the catalog's `Sali` column, nothing invented,
   nothing at all for a lesson the catalog gives no room. Each claim is one `BoolVar` per (room, cell,
   **owner**), the owner being the class — exactly `ClassroomHelper.MayShareRoom`. Every placement
   implies its owner's claim (`placement ⇒ claim`), so two lessons of one class raise a single term,
   while two classes cannot share. Claims are only forced *up* and
   appear only in `≤ 1` sums, so they can never forbid what the room rule allows. What differs is how
   the claim is then treated:
   - **HARD**: `Σ claims ≤ 1` per (room, clock period). One room, one class — whichever class's
     usual room it is.
   - **The give is in the claim, not the sum**: a lesson whose catalog row names several rooms needs
     only one of them (`placement ⇒ claim(r₁) ∨ claim(r₂) …`), and `OrToolsSolutionReader` stamps
     whichever it got on the slot so the validator and the exports agree. That is the only way a
     class whose usual room is busy still gets its hour — and it works only if the workbook names
     the alternative.

   > **Which room an hour is in is load-bearing data.** The `Sali` column used to name a class's own
   > room on every row it had, the sport and lab hours included — so two classes sharing a room asked
   > for 13–14 hours of a 12-period day and no timetable existed. Softening the rule was tried twice
   > (price the collisions; enforce only two visitors) and both produced timetables with two classes
   > in one room, which is not a timetable. The rule stayed hard and the **data** was fixed instead:
   > in `Date_Reale_v2.xlsx` sport names `sport`, IT names `labI`, and BIO/CHI/FIZ name their lab as
   > an alternative to the class's room, which brought every shared room down to 37–46 hours of its
   > 60. `ScheduleFeasibilityChecker` proves a room over its week or its day, and
   > `DescribeRoomPressure` ranks the near-misses onto an INFEASIBLE message, because that is where
   > the fix lives.
7. **Subject daily maximum**: `Σ (var × Length) ≤ Subject.MaxHoursPerDay` per (classSubject, day) —
   **no constraint at all** when the subject has no limit, which is the default.
8. **Teacher no-double-booking**: `busy` booleans on the shared day timeline (the period index, which
   with one first hour for every class *is* the clock period), bound by the same unit sum as class
   occupancy — one unit per block, no exemptions.
9. **Teacher gaps**: prefix/suffix max variables detect a free period sandwiched between lessons;
   each such period costs 1 in the objective, which is exactly `TeacherScheduleHoleScorer`'s count of
   hole *hours*.

> **Rooms used to be modelled differently, and it hurt.** Each class was assigned a "home room" (the
> most-weighted room across its assignments) and held it for **every hour it was taught**, including
> the hours it was off in a lab. That was stricter than the validator on purpose — a solved timetable
> then always passed the room check — but it books rooms the catalog never said were in use, which is
> the one thing [`ClassroomHelper`](../ProiectOrarV2/Algorithm/Classrooms/ClassroomHelper.cs) says
> not to do, and it made room-heavy data (classes that leave their room a lot) needlessly infeasible.
> The model now books what the catalog declares, which is what the validator checks.

### 3.4 Objective

```
Minimize( teacherGaps × 1
        + hardSubjectLatePenalty                                // mirrors the grader (§ 4.1)
        + lateDayStart × 10 · (period − shift's first period) )
```

Short, because the rules that matter are constraints now rather than prices: one class per room, one
class per teacher-hour, both ends of the shift. What is left to weigh is a day that could start later
and a teacher who could have fewer gaps.

The first two terms are `ScheduleGrade.TotalScore`. The last two are the solver's own — the grade has
no opinion about when a day starts or who shares a room — which is why the objective value and the
reported score differ. The room term is deliberately the heaviest: staggering a pair's days is the
only way to keep them out of one room, so overlapping must cost more than starting late or the solver
would pile every class into the morning.

> **What survives is reported, not hidden.** A valid timetable has no room *conflicts*, but it will
> have hours where a room holds two classes — the paired base rooms are asked for more hours than a
> week holds. `ClassroomHelper.GetSharedRoomHours` lists them (the same scan as `GetRoomClashes`,
> without the visitors-only filter), the web result carries them as `SharedRoomHours`, and the
> Generate page shows them in their own panel with the reason. They are a compromise the operator
> should see, not a defect to be discovered by eye.

### 3.5 Reading a solution

`OrToolsSolutionReader.ReadTimeSlots` emits one `TimeSlot` per member `ClassSubject` per covered
period (`TimeSlot.Id` stays 0) and stamps the room through `ClassroomHelper.ResolveLabel`, the same
call the web editor's `Place` makes, so a generated and a hand-placed lesson export identically.

---

## 4. Grading and selection

### 4.1 The grade (`Algorithm/ScheduleGrading/`)

```
ScheduleGrade.TotalScore = TeacherScheduleHoleCount + HardSubjectLatePenalty   // lower is better
```

- **`TeacherScheduleHoleScorer`** counts hole hours per (teacher, day): `Σ max(0, gap−1)` over sorted
  distinct period indices, with per-day breakdowns (`TeacherDayHoleBreakdown`). It compares raw
  period indices, which is the clock axis now that every class shares a first hour.
- **`HardSubjectLateScorer`**: a slot of a "hard" subject at period ≥ `HardSubjectLateStartHour` (4)
  costs `(period − 4 + 1) × HardSubjectLatePenaltyPerPeriod`. Note that `HardSubjectLateStartHour` is
  a **period index** despite the name.
- "Hard" is decided in one place, `ScheduleGradingSettings.IsHardSubject` — a case-insensitive
  substring match against `HardSubjectNameParts` (`"Matematica"`, `"Romana"`). The scorer and the
  model's objective both call it, so they cannot drift.

> ⚠️ **The hard-subject term is 0 for imported data.** The workbook names subjects by code (`MAT`,
> `ROM`), the default parts are full words. Switching it on means adding the codes — but mind the
> substring match: `"MAT"` also matches `INFORMATICA`. Pinned by a test in
> `Tests/ScheduleFeasibilityTests.cs`.

### 4.2 Two different "scores"

`Schedule.Score` = conflict count (validity, set by the engine). `ScheduleGrade.TotalScore` = quality
(set by the grader). The Excel overview sheet and the Generate page show the grade.

### 4.3 Selection (`ScheduleSelection/ScheduleCandidateSelector`)

`SelectForExport(schedules, maximumSchedules)` orders candidates **valid first, then by
`TotalScore`, then by discovery order**, and takes the first `maximumSchedules`. The engine returns
that, so `schedules.First()` — what both the console and the web app export and display — is the best
*usable* timetable, scored by the number the app then prints. Invalid candidates are kept, last, so a
caller still has something to read conflicts off when nothing is valid.

This class existed for a long time referenced by nothing, while the legacy engine inlined the same
idea and CP-SAT relied on its objective. It is now the one selection authority.

---

## 5. Model ⇄ validator: the correspondence

`Schedule.GetConflicts` is the single validation authority; the model is meant to be its exact
structural twin. Anything you add to one belongs in the other.

| Validator check | Where the model encodes it |
|---|---|
| Teacher double-booked at a clock hour | § 3.3 (8), one unit per block |
| Class double-booked in a period | § 3.3 (3), one unit per block |
| Room held by two classes at one clock hour (`ClassroomHelper.GetRoomClashes`) | § 3.3 (6), one claim per (room, cell, owner), `Σ ≤ 1` — and a multi-room lesson claims exactly the room it was placed in |
| Weekly hours per assignment | § 3.3 (1) — blocks chop the weekly total, each placed exactly once |
| `Subject.MaxHoursPerDay` | § 3.3 (7) |
| `Class.MaxHoursPerDay` | the class's window (`GetScheduleWindowPeriods`) plus the daily-load equality |
| Teacher restrictions and blocked hours (`TeacherRestrictionHelper`) | § 3.1 — the variables never exist |
| `GetDailyLoadConflicts` | § 3.3 (4) |
| `GetClassScheduleHoleConflicts` | § 3.3 (5), both skipping blocked hours |

**The two deliberate differences:**

1. `Class.MaxHoursPerDay` narrows the *window*, not just the count — a class capped at 6 hours is
   confined to periods 0–5 and can never be the late class in a shared room. Imports derive no daily
   limits, so this only bites when someone sets one by hand.
2. A lesson with a **choice of rooms** is the one place the two differ in shape rather than in
   strictness: the model picks a room, the reader stamps it, and the validator reads the stamp. A
   *hand-placed* lesson is stamped with its whole list (`ResolveLabel`), so the validator treats it
   conservatively as occupying all of them.
4. The **shift floor** bounds the model's variables but `Schedule.GetConflicts` does not check it, on
   purpose: a person moving a lesson in the editor is allowed to put it outside its class's shift
   (that is what makes it a pin), and a schedule that says so must not read as invalid.

---

## 6. Source-file map

| File / class | Responsibility |
|---|---|
| `Algorithm/Scheduling/ScheduleBlock.cs` / `ScheduleBlockFactory.cs` | Blocking: run lengths, window bound, the two unit keys |
| `…/ClassDailyLoadPlan.cs` | Even daily spread; canonical `SchoolDays` |
| `…/ScheduleFeasibilityChecker.cs` | The pigeonhole checks that run before the model |
| `Algorithm/OrToolsScheduling/OrToolsScheduleAlgorithm.cs` | Pipeline, time budget, no-good cuts, `FixedAssignments`, re-validation |
| `…/OrToolsModelBuilder.cs` | Every variable, constraint and objective term |
| `…/OrToolsScheduleModel.cs` / `OrToolsSolutionReader.cs` | Model container; solution → `TimeSlot`s |
| `Algorithm/Classrooms/ClassroomHelper.cs` | The room authority (label, occupied rooms, who may share, clash lookup) |
| `Algorithm/TeacherRestrictions/TeacherRestrictionHelper.cs` | The availability authority |
| `Algorithm/ScheduleGrading/*` | `ScheduleGrader`, both scorers, `ScheduleGradingSettings` |
| `Algorithm/ScheduleSelection/ScheduleCandidateSelector.cs` | Candidate ordering |
| `Algorithm/ScheduleGenerator.cs` | Thin facade over the engine (all classes / one class / a set) |

---

## 7. What was removed, and where it went

The legacy early-first engine is gone: `Algorithm/ConstraintScheduling/` (the engine,
`SchedulePlacementContext`, `ScheduleSearch`, `SchedulingGrid`, `SchedulePlacement`,
`ScheduleSearchRandomizer`), `IScheduleAlgorithm`, `ScheduleAlgorithmFactory`, `AlgorithmChoice`,
`AlgorithmSelector`, `RuntimeSchoolSettings.CurrentAlgorithm`, `ProfileRunState.Algorithm`, the
Generate page's engine picker and the `algorithm.legacy` / `gen.warn.manualPinsLegacy` strings.

Why: it ignored fixed pins (they were HARD only under OR-Tools), its no-holes rule was validated but
never enforced (the enforcement was commented out, so it produced holey days that post-hoc
validation then rejected), its randomization was inert (placement scores are unique, so
`ShuffleWithinPriority` had no ties to break and repeated "randomized" attempts returned the same
schedule), and it paid for up to `2 × pool` full searches to hand back one timetable — slower than a
solve, and worse.

What survived, because it was never really the search's:

| Was | Now |
|---|---|
| `Helpers/ScheduleBlock*`, `ClassDailyLoadPlan` (namespace `…ConstraintScheduling.Helpers`) | `Algorithm/Scheduling/` (namespace `…Algorithm.Scheduling`) |
| `EarlyFirstScheduleAlgorithm.Get*CapacityConflicts` | `ScheduleFeasibilityChecker` (§ 1.3), plus two new checks and tests |
| Its inlined best-N selection | `ScheduleCandidateSelector` (§ 4.3) |
| `OrToolsBlock` / `OrToolsBlockBuilder` (the adapter between the two engines' block types) | folded into `ScheduleBlock` / `ScheduleBlockFactory` |

A stored run state written by an older build still carries an `Algorithm` property; nothing reads it
and `System.Text.Json` ignores it, so no profile needs repairing.

## See also

- [SCHEDULEMAKER_CONTEXT.md](SCHEDULEMAKER_CONTEXT.md) — domain model, the period-vs-clock-hour
  convention, global settings state
- [FIXED_HOURS.md](FIXED_HOURS.md) — where pins come from, and the blocked hours the solver honours
- [EXCEL_IMPORT_EXPORT.md](EXCEL_IMPORT_EXPORT.md) — how the input data and grouping labels are
  derived
- [CODE_MAP.md](CODE_MAP.md) — which file to open for which change
