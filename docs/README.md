# ScheduleMaker Documentation

> **For LLMs:** Read this index first to find the right document for your task. Only load the files you need.

## Architecture & Domain

| Document | Description |
|----------|-------------|
| [SCHEDULEMAKER_CONTEXT.md](SCHEDULEMAKER_CONTEXT.md) | Complete project context — what the product is, the domain model (**including the load-bearing period-index-vs-clock-hour convention** and the three grouping labels), solution structure, tech stack, global mutable state, settings profiles, the console app and its `--verify-*` modes, known issues and the dead-code inventory, Romanian glossary, quick reference. Start here for broad understanding. |

## Features

| Document | Description |
|----------|-------------|
| [SCHEDULING_ALGORITHMS.md](SCHEDULING_ALGORITHMS.md) | The two engines and how candidates are graded/selected. Legacy = MRV backtracking search, earliest-slot-first, 10 M-state budget — **its no-holes rule is validated but not enforced (commented out), and its randomization is effectively inert** so it yields one schedule. Google = OR-Tools CP-SAT: block-start booleans, occupancy units, exact daily load, floating afternoon start, shared-classroom + teacher clock timelines, objective (teacher gaps + late hard subjects + late afternoon start), no-good cuts, 30 s/solve. Includes the engine-comparison table and the grading gotcha (**hard-subject penalty is dead for imported data** — codes vs names). |
| [FIXED_HOURS.md](FIXED_HOURS.md) | How a human overrides the solver, both ways. **Pinning** a lesson to an exact slot: the OrarFix workbook (`Luni…Vineri` sheets, `Profesor` column, `ClassName[:SUBJECT]` cells), template writer, warn-and-skip reader, the web editor's name-matched manual pins, and the limitation that matters most — **pins are HARD only under the OR-Tools engine**, Legacy ignores them with a warning. **Blocking** an hour so nothing may be scheduled into it (§ 5): `TeacherRestriction` in clock hours vs `ClassBlockedSlot` in periods, each with an optional free-text reason, made by clicking an empty cell in the editor — **enforced by both engines**, because they live in `TeacherRestrictionHelper` rather than as pins, and they are catalog facts that survive a regeneration — and how each export renders one, the Unirea CSV's empty cell included. |
| [EXCEL_IMPORT_EXPORT.md](EXCEL_IMPORT_EXPORT.md) | The `Date_Reale.xlsx` input schema (`Clase - rezumat` = **class → subject → room, no hours**; `Profesori - rezumat` is the single source of weekly hours; headers row 4, data row 5+; the rooms column is found by header so 4-column workbooks still import) and every derivation rule — hours per class via `GetClassWeeklyHours`, shifts by grade, parallel splits (`/`-codes with a second teacher), the FR/GER language-group label sets, coverage warnings. Both Excel formats (Legacy 3-part, room-centric "Orar Unirea") and **how each renders a blocked hour** (spelled out with its reason vs. an `X` plus an `Obs:` line), the **Unirea CSV export** (same `UnireaScheduleLayout` as the workbook, one file per sheet, zipped, **blocked hours as empty cells**), `ScheduleExportBatch`, the **hardcoded output folder**, and EPPlus 5.8.14 noncommercial licensing. |
| [WEB_APP.md](WEB_APP.md) | The Blazor Server UI. SQLite profile store (`%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db`, `EnsureCreated` plus `SchemaUpgrade` for columns added later — **no EF migrations**), run state & snapshots as one JSON blob, portable profile files (v1 bundle format), the drag-and-drop schedule editors (per teacher and per class, including moving a placed lesson and **blocking an hour with a reason** by clicking an empty cell), the Schedule page's **Unirea CSV download** (a plain-GET endpoint — with the `download` attribute that keeps Blazor's click interceptor from tearing the circuit down — and blocked hours as empty cells), the editable shift start times with preset fill-in, the Romanian/English text table and light/dark theme tokens (per browser, via a cookie — never in a profile), and how generation gets its input: **a copy of the active profile's catalog, never a workbook re-read from disk** (an empty profile refuses to generate). |

## Testing

`dotnet test ScheduleMaker.Tests/ScheduleMaker.Tests.csproj` — an xUnit suite over the import, the settings timelines, `Schedule.GetConflicts`, the OrarFix pin reader and the web app's profile store and services. It runs in about ten seconds because **nothing in it solves a timetable**, which is also the rule for adding to it. The console's `--verify-*` modes still exist (see [SCHEDULEMAKER_CONTEXT.md § 7.2](SCHEDULEMAKER_CONTEXT.md#72-cli-modes)) but **do not run the generation ones**: they take far too long and almost always crash, so leave those to the operator. See [SCHEDULEMAKER_CONTEXT.md § 11](SCHEDULEMAKER_CONTEXT.md#11-testing).

## See Also

- [../README.md](../README.md) — repository overview and quick start
- [../CLAUDE.md](../CLAUDE.md) — instructions for Claude Code working in this repo
