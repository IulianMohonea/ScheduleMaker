# Scheduling Algorithms

> **Purpose**: How the two engines work — the Legacy early-first backtracking search and the Google OR-Tools CP-SAT model — plus the shared building blocks (blocks, daily load plan) and how candidate schedules are graded and selected. Domain-model background is in [SCHEDULEMAKER_CONTEXT.md § 2](SCHEDULEMAKER_CONTEXT.md#2-domain-model); the critical period-vs-clock-hour convention is § 2.2 there.

---

## 1. Shared building blocks

Both engines consume the same two structures, built from the filtered `ClassSubjects` of the selected classes.

### 1.1 `ScheduleBlock` / `ScheduleBlockFactory`

A **block** is the unit of placement: one or more `ClassSubject`s placed together for `Length` consecutive periods.

- Grouping key: `Synchronized:{SynchronizedScheduleGroupId}` when present, else `ClassSubject:{Id}`. **`ParallelGroupId` and `SharedLessonGroupId` do NOT create blocks** — they are conflict *exemptions* (legacy) / occupancy *units* (OR-Tools), not placement units.
- Weekly hours are chopped into runs of `blockLength = max(1, max(MinConsecutiveHours))` across the group's subjects, the last run being the remainder — this is how `MinConsecutiveHours` (e.g. 2 for sport) becomes consecutive double periods.
- A synchronized group whose members disagree on weekly hours throws `InvalidOperationException("Synchronized group '…' must use the same weekly hours for every assignment.")`.

### 1.2 `ClassDailyLoadPlan`

Spreads each class's weekly total evenly over Monday–Friday: `baseHours = weekly / 5`, the first `weekly % 5` days get +1, each day capped at `SchoolSettings.GetScheduleWindowPeriods(class)` — the class's own daily limit when it set one, the school day otherwise (a target longer than the day has no legal placement). This is why `ClassDailyLoadPlan` takes `SchoolSettings`. The weekly total counts **parallel groups once** (max of the group, not the sum). Both engines treat `GetTargetHours(classId, day)` as an **exact** daily requirement, which is what keeps Friday from being left short.

---

## 2. Legacy engine — `EarlyFirstScheduleAlgorithm` (`ConstraintScheduling/`)

An MRV (most-constrained-variable-first) depth-first search with chronological backtracking, biased toward the earliest slots of the week.

### 2.1 Pipeline (`GenerateMany` / `GenerateBestMany`)

1. Filter `ClassSubjects` to the selected classes; `ResetScheduledHours` (writes on the shared domain objects — see the reentrancy gotcha in the context doc).
2. **Pre-flight capacity checks** (fail fast with structured messages): per teacher, required timetable hours (shared-lesson groups counted once) vs `TeacherRestrictionHelper.CountAvailableSchoolSlots`; per assignment, available class slots and `availableDays × Subject.MaxHoursPerDay` must both cover `NumberOfHoursPerWeek` — with **no** subject limit that second ceiling does not exist, so the check falls back to the available slots and can only fail on real availability.
3. Build the `ClassDailyLoadPlan` and blocks.
4. Search once deterministically (`maximumSchedules == 1`), or run repeated randomized attempts deduped by a schedule fingerprint (`classId:day:hour:classSubjectId:teacherId:classroom | …`). `GenerateBestMany` grades every unique candidate with `ScheduleGrader` and keeps a bounded best-list (evicting the worst by `TotalScore`, then discovery order); attempts are capped at `max(candidatePoolSize × 2, maximumSchedules)`.
5. `BuildSchedule` — sorts slots, runs `GetConflicts` + `GetDailyLoadConflicts` + `GetClassScheduleHoleConflicts`, sets `IsValid` and `Score = conflicts.Count`.
6. Classroom assignment — `ClassroomHelper.ResolveLabel`, the one authority both engines stamp lessons with: `PreferredClassroom` → else `"Room {SharedLessonGroupId}"` → else `"Room {classId*100 + subjectId}"`. The synthetic labels are **display only**; room *occupancy* is read from `PreferredClassroom` alone (see § 2.3).

### 2.2 The grid and the "early-first" bias — `SchedulingGrid`

```csharp
foreach (var day in SchoolDays)                       // Monday..Friday
    for (int hour = 0; hour <= windowPeriods - block.Length; hour++)   // tightest member window
        yield return new SchedulePlacement(block, day, hour);

GetPlacementScore(p) => dayIndex * 100 + p.StartHour; // lower = earlier = preferred
```

> The grid bounds by `SchoolSettings.GetScheduleWindowPeriods` (the **tightest** window across a parallel block's member classes), so both engines see the same day. It used to bound by `Class.MaxHoursPerDay` directly, which meant the legacy engine could not reach the wider afternoon window that only OR-Tools understood; there is one window now. `SchedulingGrid` therefore takes `SchoolSettings`, handed down from the engine rather than read from the statics.

### 2.3 Hard constraints during search — `SchedulePlacementContext.CanPlace`

Rejects a placement when any of: weekly hours would be exceeded (per member assignment); `Subject.MaxHoursPerDay` exceeded that day (**skipped when the subject has no limit** — matched with `is int`, since a direct `>` against the nullable would silently be `false`); the **daily load plan target** would be exceeded (the plan is a hard cap); the teacher can't teach any covered period (`TeacherRestrictionHelper.CanTeach`); the class cell is occupied (per period); the teacher is occupied **at that clock hour** (`BuildTeacherSlotKey` uses `teacherId:day:clockHour`); a **room** the placement needs is occupied at that clock hour (`BuildRoomSlotKey` uses `ROOM:day:clockHour`).

> **Rooms** come from `ClassroomHelper.GetOccupiedRooms` — every room in the assignment's `PreferredClassroom` list, nothing at all when the catalog names none — and are keyed on the clock timeline like teachers, a room belonging to no class. A block's own members are never checked against each other: everything in one block is placed as one lesson, which is exactly the combined-lesson / parallel-group case that is *allowed* to share a room. `Place`/`Undo` add and remove the same deduped key set, and it rides in the search checkpoint alongside the class and teacher sets.

> ⚠️ **Two constraints are commented out** ("Temporarily relaxed for real-data schedulability testing"): `KeepsClassDayCompact` (the no-holes-in-a-class-day rule) and `KeepsSplitLessonAtDayBoundary`. Consequence: the search can produce holey class days that post-hoc `GetClassScheduleHoleConflicts` then flags, flipping the schedule to `IsValid == false` — which the console flow reports as "input restrictions cannot be satisfied". The no-holes rule is currently **validated, never enforced**, in this engine.

`Place`/`Undo` are symmetric and also mutate `ClassSubject.ScheduledHours` (±`Length`).

### 2.4 The search — `ScheduleSearch.TryPlaceRemainingBlocks`

1. `SelectMostConstrainedBlock`: compute valid placements for **every** remaining block; if any block has zero, record the failure reason (`"Could not place {Length} hour(s) for {Class} - {Subject} with {Teacher}."`) and fail immediately. Otherwise order by: fewest valid placements → longer `Length` → more member assignments → higher weekly hours → best first-placement score → stable ids.
2. Try each placement (ordered by `GetPlacementScore`): `Place` → recurse → `Undo` on failure.
3. Search budget: `MaximumVisitedStates = 10_000_000`; on overflow, a clear generation error is added and the search stops.
4. On total failure, `DumpLastPartialSchedule()` prints the largest partial assignment plus up to 80 missing requirements to the console — the main diagnostic when real data is over-constrained.

### 2.5 Randomization — `ScheduleSearchRandomizer` (and why it's inert)

`ShuffleWithinPriority(items, priority)` = `OrderBy(priority).ThenBy(randomInt)` — **random only breaks ties**. On the live path the only randomized call orders placements by `GetPlacementScore`, and every placement of a block has a distinct score (`day*100 + hour`), so there are no ties to break: repeated "randomized" attempts reproduce the same fingerprint and the dedup rejects them.

**Practical consequence**: `GenerateMany(n>1)` / `GenerateBestMany` typically return **one** unique schedule after paying for up to `8n` / `2·pool` full searches. Real schedule diversity currently only comes from the OR-Tools engine's no-good cuts.

### 2.6 Dead code to be aware of

A second, unreachable strategy ("class-by-class, cell-by-cell") contains the interesting soft heuristics (teacher-hole delta × 1000, prioritising restricted teachers and synchronized groups): `TryPlaceClassGroup` / `TryPlaceNextClassCell` / `GetCandidateSubjects` / `CandidatePriority` in `ScheduleSearch`, plus `GetNextClassCell` / `CreateCheckpoint` / `Restore` / `GetTeacherHoleDelta` in the context. See the inventory in [SCHEDULEMAKER_CONTEXT.md § 12.3](SCHEDULEMAKER_CONTEXT.md#123-dead-but-instructive-code-inventory).

---

## 3. Google engine — `OrToolsScheduleAlgorithm` (`OrToolsScheduling/`)

A CP-SAT model where every rule the legacy engine checks procedurally becomes a structural constraint, plus an optimization objective the legacy engine lacks.

### 3.1 Solve loop

```csharp
private const int TimeLimitSeconds = 30;
StringParameters = "max_time_in_seconds:30;num_search_workers:8";
```

`GenerateBestMany` builds blocks (via `OrToolsBlockBuilder`, which reuses the legacy `ScheduleBlockFactory` so blocking is identical) → builds the model once → solves up to `maximumSchedules` times, adding a **no-good cut** after each solution (a `BoolOr` over the negations of the chosen placement literals) so the next solve must differ. Each solution is re-validated through the shared `Schedule.GetConflicts` + daily-load + hole checks.

- `candidatePoolSize` is accepted and **ignored** — the objective already ranks solutions, and cuts only guarantee distinct, monotonically worse-or-equal ones.
- Worst case runtime: `maximumSchedules × 30 s` (5 minutes with the default export count of 10).
- This engine never mutates `ClassSubject.ScheduledHours`.
- Blocks get `MaxPeriodExclusive = min over members of GetScheduleWindowPeriods(class)` — the school day unless a member class set its own daily limit.

### 3.2 Variables

One boolean per feasible block start: `s_b{block}_d{day}_p{start}`, created only where `start + Length ≤ MaxPeriodExclusive` and every covered period is teachable by every member (`IsPlacementFeasible`). This natively encodes `MinConsecutiveHours` and synchronized co-placement.

### 3.3 Constraints (in build order)

1. **Exactly once per block**: `Σ starts == 1`. An empty domain is a build error: `"Teacher X has no available slot to place Subject for class C after restrictions."`
   > The feasibility filter behind that domain (`IsPlacementFeasible` → `TeacherRestrictionHelper.CanTeach`) is also where **blocked hours** bite: a teacher's `Restrictions` and a class's `BlockedSlots` both remove the covering variables outright, so blocks never reach the objective — they shrink the model. Unlike pins, they are HARD under the **Legacy** engine too (`SchedulePlacementContext.CanPlace` calls the same helper). See [FIXED_HOURS.md § 5](FIXED_HOURS.md#5-blocked-hours--the-inverse-of-a-pin).
2. **HARD pins** (`FixedAssignments`, see [FIXED_HOURS.md](FIXED_HOURS.md)): `Σ vars covering (classSubject, day, period) == 1`; an unplaceable pin is a build error naming the lesson and slot.
3. **Class occupancy**: per class/day/period, covering variables are grouped into *units* by `ParallelKeyForClass` (parallel-split members share a unit), each unit ORed into an indicator, and `occupancy == Σ units` with `occupancy` a `BoolVar` — that equality *is* the class no-double-booking rule while a co-taught parallel cell counts as one hour.
4. **Exact daily load**: `Σ occupancy over the day == ClassDailyLoadPlan.GetTargetHours(class, day)`.
5. **No holes** — one flavour for every class: a **floating day start** (rising-edge variables, `Σ edges ≤ 1` = one contiguous run that may begin late), with each late-start period penalised by `AfternoonLateStartPenaltyPerPeriod` (10) in the objective, so a day starts as early as the rooms allow. Morning-flagged classes used to instead get a monotone prefix pinned to period 0; with one shared first hour that would put every class in the building at 07:30 and no two of them could share a room, so the floating start — previously the afternoon-only rule — is what makes room sharing possible at all.
6. **Shared classroom**: `Σ claims per (room, day, period) ≤ 1`, over **two kinds of claim**. (a) Each class's home room — the most-weighted room across its assignments' `PreferredClassroom` — is claimed by the class's occupancy variable for every hour it is taught, so two classes sharing a home room cannot overlap. **This is what decides who is taught late**, now that no shift start does. (b) Every *other* room a lesson declares (the labs and the language rooms a class leaves its home room for, which other classes declare too) is claimed through **one `BoolVar` per (room, cell, room owner)**, where the owner is the combined lesson (`SharedLessonGroupId`) a lesson belongs to or else its class — the same "who may share a room" rule `ClassroomHelper.MayShareRoom` states. Each covering placement implies its owner's claim (`placement ⇒ claim`), so a class's two parallel groups and the classes of one combined lesson raise a single term and can share the room, while two different owners cannot. A lesson's own home room is skipped in (b) because (a) already claims it — claiming it twice would make a class collide with its own lesson. The claim is only forced *up* and appears only in `≤ 1` sums, so it can never forbid what the room rule allows. (The per-class clock offset that used to map a shift's local periods onto the shared timeline is gone: one first hour means the period index already *is* the clock period.)

   > The model is deliberately **stricter than the validator** here: (a) holds a class's home room for every hour it is taught, including the hours it is off in a lab, while `Schedule.GetConflicts` only compares the rooms each lesson declares. Strict-superset is the safe direction — a solved timetable always passes the validator's classroom check — but it is also why room data that sends a class out of its home room a lot makes the model harder. With real data the load-bearing case is **room 41**: ~20 (class, subject) pairs declare it for `GER`, so every German group that is not one combined lesson needs its own hour there.
7. **Subject daily maximum**: `Σ (var × Length) ≤ Subject.MaxHoursPerDay` per (classSubject, day) — **no constraint is added at all** when the subject has no limit, which is the default.
8. **Teacher no-double-booking**: `busy` booleans on the shared day timeline — the period index, which with one first hour for every class *is* the clock period — bound by `Σ terms − busy == 0`. (It used to carry a per-block offset from the teacher's class's shift start, to reconcile two shifts on one timeline.)
9. **Teacher gaps**: prefix/suffix max variables detect a free period sandwiched between lessons; each gap costs 1 in the objective.

### 3.4 Objective

```
Minimize( teacherGaps × 1
        + hardSubjectLatePenalty            // mirrors the grader exactly (see § 4)
        + afternoonLateStart × 10·period )
```

So OR-Tools *optimizes* what the legacy path can only *grade after the fact*.

### 3.5 Solution reading

`OrToolsSolutionReader.ReadTimeSlots` emits one `TimeSlot` per member `ClassSubject` per covered period (`TimeSlot.Id` stays 0) and stamps the room through `ClassroomHelper.ResolveLabel`, the same call the legacy engine and the web editor's `Place` make, so exports look identical whichever produced the timetable. (This used to be a verbatim copy of the legacy `GetClassroom` — a copy-paste coupling that no longer exists.)

---

## 4. Grading and selection (`ScheduleGrading/`, `ScheduleSelection/`)

### 4.1 The grade

```
ScheduleGrade.TotalScore = TeacherScheduleHoleCount + HardSubjectLatePenalty   // lower is better
```

- **`TeacherScheduleHoleScorer`** counts hole hours per (teacher, day): `Σ max(0, gap−1)` over sorted distinct period indices, with per-day breakdowns (`TeacherDayHoleBreakdown`). It compares **raw period indices**, which used to be wrong for a teacher mixing the two shifts; with one first hour for every class the period axis is the clock axis, so the count is now correct.
- **`HardSubjectLateScorer`**: a slot of a "hard" subject at period ≥ `HardSubjectLateStartHour` (4) costs `(period − 4 + 1) × 1`. "Hard" = name *contains* any of `HardSubjectNameParts` (`"Matematica"`, `"Romana"`, case-insensitive). ⚠️ Imported data uses codes (`MAT`, `ROM`) → **this term is always 0 for real data**; fixing it means adding the codes to `ScheduleGradingSettings.HardSubjectNameParts`. Note `HardSubjectLateStartHour` is a **period index** despite the name.

### 4.2 Two different "scores"

`Schedule.Score` = conflict count (validity, set by the engines). `ScheduleGrade.TotalScore` = quality (set by the grader). The Excel overview sheet shows `TotalScore`.

### 4.3 Selection

The legacy engine inlines best-N selection (`CollectBestRandomizedScheduledTimeSlots` / `AddBestCandidate`); OR-Tools relies on its objective plus no-good cuts. `ScheduleCandidateSelector.SelectForExport` implements the same idea as a standalone component but is **referenced nowhere**.

---

## 5. Choosing an engine

| | Legacy (early-first) | Google (OR-Tools CP-SAT) |
|---|---|---|
| Fixed pins (OrarFix / manual) | **Ignored** (console/web print a warning) | **HARD constraints** |
| No-holes rule | Validated post-hoc only (enforcement commented out) | Structural constraint |
| Late day start (room sharing) | Reachable — the grid offers the whole day, but nothing steers a class earlier | Supported + penalised per period, so days start as early as the rooms allow |
| Classroom occupancy | HARD — a room a placement needs must be free at that clock hour | HARD — home rooms plus every other room a lesson declares |
| Teacher gaps / quality | Graded after the fact | In the objective |
| Multiple distinct schedules | Effectively no (inert randomization) | Yes (no-good cuts) |
| Runtime | Fast when feasible; 10 M-state budget | Up to 30 s × requested count |

In practice: **use Google for real data**; Legacy remains useful as the fast deterministic baseline and for the sample dataset.

## 6. Source-file map

| File / class | Responsibility |
|---|---|
| `Algorithm/ConstraintScheduling/EarlyFirstScheduleAlgorithm.cs` | Legacy pipeline, pre-flight checks, candidate collection |
| `…/Helpers/ScheduleBlockFactory.cs` / `ScheduleBlock.cs` | Blocking (shared with OR-Tools) |
| `…/Helpers/ClassDailyLoadPlan.cs` | Even daily spread; canonical `SchoolDays` |
| `…/Helpers/SchedulingGrid.cs` | Placement enumeration + early-first score |
| `…/Helpers/SchedulePlacementContext.cs` | Hard constraints, occupancy state, Place/Undo (+ the commented-out compactness rules) |
| `…/Helpers/ScheduleSearch.cs` | MRV DFS, budget, failure diagnostics (+ the dead alternative strategy) |
| `…/Randomization/ScheduleSearchRandomizer.cs` | Tie-breaking shuffles |
| `Algorithm/OrToolsScheduling/OrToolsScheduleAlgorithm.cs` | Solve loop, time limit, no-good cuts, `FixedAssignments` |
| `…/OrToolsBlockBuilder.cs` / `OrToolsBlock.cs` | Blocks + window bounds + parallel keys |
| `…/OrToolsModelBuilder.cs` | All variables, constraints and the objective |
| `…/OrToolsScheduleModel.cs` / `OrToolsSolutionReader.cs` | Model container; solution → `TimeSlot`s |
| `Algorithm/Classrooms/ClassroomHelper.cs` | The room authority: label, occupied rooms, who may share one, clash lookup (both engines, the validator and the web editor) |
| `Algorithm/ScheduleGrading/*` | `ScheduleGrader`, both scorers, `ScheduleGradingSettings` |
| `Algorithm/ScheduleSelection/ScheduleCandidateSelector.cs` | Unused standalone best-N selector |
| `Algorithm/ScheduleGenerator.cs` / `ScheduleAlgorithmFactory.cs` / `IScheduleAlgorithm.cs` | Orchestration |

## See also

- [SCHEDULEMAKER_CONTEXT.md](SCHEDULEMAKER_CONTEXT.md) — domain model, the period-vs-clock-hour convention, global settings state
- [FIXED_HOURS.md](FIXED_HOURS.md) — where `FixedAssignment` pins come from, and the blocked hours both engines honour
- [EXCEL_IMPORT_EXPORT.md](EXCEL_IMPORT_EXPORT.md) — how the input data and grouping labels are derived
