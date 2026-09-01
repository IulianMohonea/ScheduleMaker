# CLAUDE.md - Project Instructions for Claude Code

## Product Context
**ScheduleMaker** generates weekly timetables for a Romanian high school (grades 5–12, morning/afternoon shifts, split language groups, pinned "OrarFix" lessons). For comprehensive context see:
- **[docs/README.md](docs/README.md)** - Documentation index (start here to find the right doc)
- **[docs/SCHEDULEMAKER_CONTEXT.md](docs/SCHEDULEMAKER_CONTEXT.md)** - Complete project context: domain model, architecture, settings, console modes, known issues, glossary
- **[docs/SCHEDULING_ALGORITHMS.md](docs/SCHEDULING_ALGORITHMS.md)** - Read before touching either engine. Legacy's no-holes rule is **validated, not enforced** (commented out in `SchedulePlacementContext.CanPlace`) and its randomization is effectively inert; the CP-SAT model encodes everything structurally and is the only engine that honours fixed pins.
- **[docs/FIXED_HOURS.md](docs/FIXED_HOURS.md)** - OrarFix workbooks and the web editor's manual pins; **HARD only under OR-Tools**.
- **[docs/EXCEL_IMPORT_EXPORT.md](docs/EXCEL_IMPORT_EXPORT.md)** - The `Date_Reale.xlsx` schema and derivation rules; both export formats.
- **[docs/WEB_APP.md](docs/WEB_APP.md)** - Read before touching `ScheduleMaker.Web`. **Generation runs on `SchoolDataService.CloneDataForGeneration()` — a copy of the active profile's catalog, never a workbook re-read from disk.** It must stay a copy: the legacy engine writes `ScheduledHours` into the graph it is given, and `Data` is what every editor page is bound to. The UI is bilingual (Romanian default / English): **every string goes in `Services/UiStrings.cs`, is rendered with `Prefs.T("key")`, and its component must `@inherits LocalizedComponentBase`** (Blazor skips re-rendering an unchanged child, so a page won't follow the language switch otherwise) — never a literal in a `.razor` file. Every CSS colour must be a token from `site.css`, or it won't follow the dark/light switch.

Key concepts: **Class / Subject / Teacher / ClassSubject** (the assignment = search unit), **TimeSlot** (one scheduled lesson), **Schedule** (+ `GetConflicts()` = the single validation authority), **ScheduleBlock** (consecutive-period placement unit), **FixedAssignment** (a HARD pin).

## The one convention that must never be violated
**`TimeSlot.Hour` is a class-local, 0-based PERIOD INDEX, not a clock hour.** Clock hour = `SchoolSettings.GetClockHour(class, period)` = shift starting hour + period. Class-level checks compare periods; **teacher-level checks must compare clock hours** (morning and afternoon shifts start at different hours). `Teacher.UnavailableHours` are periods; `Teacher.Restrictions` are clock hours. `StartingMinute*` and the `Format*` helpers are a third, **label-only** timeline (a shift can ring at 07:30) — they feed no constraint, so never derive one from them. See [docs/SCHEDULEMAKER_CONTEXT.md § 2.2](docs/SCHEDULEMAKER_CONTEXT.md#22-the-two-timelines--period-index-vs-clock-hour-critical).

## Project Structure
The solution is `ProiectOrarV2.sln` with two projects: `ProiectOrarV2` (console; everything under `Algorithm/` is effectively the engine library — `Examples/ScheduleExample.cs` is the real console workflow despite the folder name) and `ScheduleMaker.Web` (Blazor Server, references the console project directly). Documentation lives in `docs/`.

## Global state — order matters
`RuntimeSchoolSettings` (settings/algorithm/format) and `ScheduleGradingSettings` are **mutable statics** read by several classes at construction time (`EarlyFirstScheduleAlgorithm`, both exporters, `Schedule.GetConflicts`). Set them before constructing engines/exporters; don't introduce new reads of them without noting it in the docs.

## Coding & behavior constraints
- The week is Monday–Friday, hardcoded in ~6 places — a change to school days must touch all of them (list in [docs/SCHEDULEMAKER_CONTEXT.md § 2](docs/SCHEDULEMAKER_CONTEXT.md#2-domain-model)).
- `ClassSubject.ScheduledHours` is mutated in place by the legacy search — `GetData` graphs are not reentrant across engines/threads.
- `OrToolsSolutionReader` duplicates `EarlyFirstScheduleAlgorithm.GetClassroom` verbatim so exports look identical — change both together.
- EPPlus is pinned at **5.8.14** (last Polyform Noncommercial version); every EPPlus entry point must set `ExcelPackage.LicenseContext = LicenseContext.NonCommercial`.
- Known hardcoded machine paths (export folder ×3) and other standing issues are catalogued in [docs/SCHEDULEMAKER_CONTEXT.md § 12](docs/SCHEDULEMAKER_CONTEXT.md#12-known-issues--dead-code) — don't "fix" them in unrelated PRs, and don't build on the dead code listed in § 12.3 without reviving it deliberately.
- The web DB uses `EnsureCreated()` with **no migrations** — an entity change requires deleting `%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db` (or introducing migrations first).

## Testing
There are no test projects.

**Never run a generation mode — no `--verify-full-generation`, `--verify-best-generation`,
`--verify-ortools-generation`, `--verify-orarfix-selftest`, `--verify-language-groups` or
`--verify-unirea-export`.** They take far too long and almost always crash, so a failure tells you
nothing about your change. Running generation is the operator's call, not an agent's.

What to verify a change with instead (all fast, no solving):
```powershell
dotnet build ProiectOrarV2/ProiectOrarV2.csproj                     # must stay warning-clean
dotnet run --project ProiectOrarV2 -- --analyze-excel-data Date_Reale.xlsx  # import: counts, hours, warnings
dotnet run --project ProiectOrarV2 -- --inspect-excel Date_Reale.xlsx       # raw sheet dump
```
For anything deeper, a throwaway console project outside the repo that references
`ProiectOrarV2.csproj` can dump the imported model (assignments, rooms, group ids) and diff it
against the same dump built from `git show HEAD:<file>` — that pins down exactly what a change
altered without ever invoking an engine.

## Documentation upkeep
When behavior documented in `docs/` changes (constraints, schemas, formats, gotchas), update the affected doc **and** its one-line description in `docs/README.md` in the same change.
