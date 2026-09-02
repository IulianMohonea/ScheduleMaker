# CLAUDE.md - Project Instructions for Claude Code

## Product Context
**ScheduleMaker** generates weekly timetables for a Romanian high school (grades 5–12, one 07:30–18:30 school day shared by every class, split language groups, pinned "OrarFix" lessons). For comprehensive context see:
- **[docs/README.md](docs/README.md)** - Documentation index (start here to find the right doc)
- **[docs/SCHEDULEMAKER_CONTEXT.md](docs/SCHEDULEMAKER_CONTEXT.md)** - Complete project context: domain model, architecture, settings, console modes, known issues, glossary
- **[docs/SCHEDULING_ALGORITHMS.md](docs/SCHEDULING_ALGORITHMS.md)** - Read before touching either engine. Legacy's no-holes rule is **validated, not enforced** (commented out in `SchedulePlacementContext.CanPlace`) and its randomization is effectively inert; the CP-SAT model encodes everything structurally and is the only engine that honours fixed pins.
- **[docs/FIXED_HOURS.md](docs/FIXED_HOURS.md)** - OrarFix workbooks and the web editor's manual pins (**HARD only under OR-Tools**), plus **blocked hours** — an hour nothing may be scheduled into, with an optional reason, which unlike pins is **HARD under both engines** and is a catalog fact that outlives the schedule. A block's `BlockedHourDisplay` decides only whether an export *prints* it (`Show` → its reason becomes the cell's name; `NoShow`, the default → the hour reads as absent); **both kinds block equally**.
- **[docs/EXCEL_IMPORT_EXPORT.md](docs/EXCEL_IMPORT_EXPORT.md)** - The `Date_Reale.xlsx` schema and derivation rules; both Excel export formats and the Unirea CSV export.
- **[docs/WEB_APP.md](docs/WEB_APP.md)** - Read before touching `ScheduleMaker.Web`. **Generation runs on `SchoolDataService.CloneDataForGeneration()` — a copy of the active profile's catalog, never a workbook re-read from disk.** It must stay a copy: the legacy engine writes `ScheduledHours` into the graph it is given, and `Data` is what every editor page is bound to. The UI is bilingual (Romanian default / English): **every string goes in `Services/UiStrings.cs`, is rendered with `Prefs.T("key")`, and its component must `@inherits LocalizedComponentBase`** (Blazor skips re-rendering an unchanged child, so a page won't follow the language switch otherwise) — never a literal in a `.razor` file. Every CSS colour must be a token from `site.css`, or it won't follow the dark/light switch.

Key concepts: **Class / Subject / Teacher / ClassSubject** (the assignment = search unit), **TimeSlot** (one scheduled lesson), **Schedule** (+ `GetConflicts()` = the single validation authority), **ScheduleBlock** (consecutive-period placement unit), **FixedAssignment** (a HARD pin), **TeacherRestriction / ClassBlockedSlot** (a blocked hour — the inverse of a pin, `Show`n in exports or not), **ClassroomHelper** (the room a lesson occupies; a booked resource like the teacher).

## The school day — one timeline, fixed ends
**`TimeSlot.Hour` is a 0-based PERIOD INDEX**, and clock hour = `SchoolSettings.GetClockHour(class, period)` = `StartingHour + period`. **Every class shares one first hour**, so a period index and a clock hour differ only by that constant and comparing either is equivalent — which was *not* true before: a morning and an afternoon shift used to start at different hours, so class-level checks compared periods while teacher-level checks had to compare clock hours. Both axes are still spelled out where they are meaningful (`Teacher.Restrictions` are clock hours because a restriction belongs to no class; `Class.BlockedSlots` are periods), and `GetClockHour` remains the only way to convert.

- **The day is hardcoded in `UnireaSettings.json`**: `StartingHour` 7 + `StartingMinute` 30 → 07:30, `LastStartingHour` 18 → nothing may start after 18:30. `PeriodsPerDay` (12) is derived from those two and is the hard bound on every class's day. Nothing in the app shows or edits them — the read-only School-day page that used to is gone; the Generate page still states the day it is building against.
- **`Class.IsMorningShift` is a label, not a time.** It groups the printed Unirea sheets (morning classes head a room column, afternoon ones foot it) and comes off the grade rule at import, but it decides nothing about when a class is taught — an "afternoon" class may legitimately start at 09:30, which is exactly why the fixed shift start was removed. Under OR-Tools every class gets the floating day start that used to be the afternoon-only rule, and which classes end up late is decided by the shared rooms.
- **`Class.MaxHoursPerDay` and `Subject.MaxHoursPerDay` are `int?`, null by default = no limit.** Null means "the school day is the only bound"; a number narrows both the cap and the scheduling window (`GetScheduleWindowPeriods`, clamped to the day). Every enforcement site must handle null — and beware that `x > someNullableLimit` **compiles** and is silently `false`, so an unset limit must be matched with `is int limit` rather than compared.
- `StartingMinute` and the `Format*` helpers are a **label-only** timeline (the day can ring at :30) — they feed no constraint, so never derive one from them.

See [docs/SCHEDULEMAKER_CONTEXT.md § 2.2](docs/SCHEDULEMAKER_CONTEXT.md#22-the-school-day--one-timeline-with-fixed-ends).

## Project Structure
The solution is `ProiectOrarV2.sln` with three projects: `ProiectOrarV2` (console; everything under `Algorithm/` is effectively the engine library — `Examples/ScheduleExample.cs` is the real console workflow despite the folder name), `ScheduleMaker.Web` (Blazor Server, references the console project directly) and `ScheduleMaker.Tests` (xUnit, references both). Documentation lives in `docs/`.

## Global state — order matters
`RuntimeSchoolSettings` (settings/algorithm/format) and `ScheduleGradingSettings` are **mutable statics** read by several classes at construction time (`EarlyFirstScheduleAlgorithm`, both exporters, `Schedule.GetConflicts`). Set them before constructing engines/exporters; don't introduce new reads of them without noting it in the docs.

## Coding & behavior constraints
- The week is Monday–Friday, hardcoded in ~6 places — a change to school days must touch all of them (list in [docs/SCHEDULEMAKER_CONTEXT.md § 2](docs/SCHEDULEMAKER_CONTEXT.md#2-domain-model)).
- `ClassSubject.ScheduledHours` is mutated in place by the legacy search — `GetData` graphs are not reentrant across engines/threads.
- **`ClassroomHelper` is the single classroom authority** — the room label a lesson is stamped with (both engines and the web editor's `Place`), which rooms it *occupies* (its `PreferredClassroom` list only; the synthetic `"Room …"` labels are display and claim nothing), and who may share one (same class, or one combined `SharedLessonGroupId` lesson). A room is booked on the **clock** timeline, like a teacher. Both engines, `Schedule.GetConflicts` and the editor's `CanPlace` enforce it through this helper — add a rule there, not a second hook.
- **`TeacherRestrictionHelper` is the single availability authority** — both engines, `Schedule.GetConflicts` and the web editor's `CanPlace` all ask it "may this lesson go here?". Enforce a new slot-level rule there and every one of them honours it; add a second hook and they will disagree.
- EPPlus is pinned at **5.8.14** (last Polyform Noncommercial version); every EPPlus entry point must set `ExcelPackage.LicenseContext = LicenseContext.NonCommercial`.
- Known hardcoded machine paths (export folder ×3) and other standing issues are catalogued in [docs/SCHEDULEMAKER_CONTEXT.md § 12](docs/SCHEDULEMAKER_CONTEXT.md#12-known-issues--dead-code) — don't "fix" them in unrelated PRs, and don't build on the dead code listed in § 12.3 without reviving it deliberately.
- The web DB uses `EnsureCreated()` with **no migrations**, so it does nothing to a database that already exists. **A new entity property must be listed in `Data/SchemaUpgrade.cs`** (`AddedColumns`) — startup adds the missing column and saved profiles survive. That file also holds `NullableColumns`, which rebuilds a column that used to be `NOT NULL` (add nullable twin → drop → rename; **the old values are not carried over**). Anything beyond those two — a renamed column, a changed stored type, a new table, a changed key — is still outside it and means deleting `%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db` or introducing real migrations.

## Testing
**`ScheduleMaker.Tests` (xUnit) is the way to verify a change. Run it, and only it:**
```powershell
dotnet test ScheduleMaker.Tests/ScheduleMaker.Tests.csproj    # ~10 s, no solving
```
It covers the Excel import and its derivation rules, the school-day settings, the
`Schedule.GetConflicts` validator, the OrarFix pin reader, and the web app's profile store,
`SchoolDataService` and profile bundles. **No test runs a scheduling engine**, deliberately — see
the scope note at the top of `ScheduleMaker.Tests/TestSetup.cs`, and keep it that way when adding
tests. The assembly runs sequentially because `RuntimeSchoolSettings` is process-wide.

**Never run a generation mode — no `--verify-full-generation`, `--verify-best-generation`,
`--verify-ortools-generation`, `--verify-orarfix-selftest`, `--verify-language-groups` or
`--verify-unirea-export`.** They take far too long and almost always crash, so a failure tells you
nothing about your change. Running generation is the operator's call, not an agent's.

Also fast, and useful when a change is about the workbook itself:
```powershell
dotnet build ProiectOrarV2/ProiectOrarV2.csproj                     # must stay warning-clean
dotnet run --project ProiectOrarV2 -- --analyze-excel-data Date_Reale.xlsx  # import: counts, hours, warnings
dotnet run --project ProiectOrarV2 -- --inspect-excel Date_Reale.xlsx       # raw sheet dump
```

## Documentation upkeep
When behavior documented in `docs/` changes (constraints, schemas, formats, gotchas), update the affected doc **and** its one-line description in `docs/README.md` in the same change.
