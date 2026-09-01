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
| [FIXED_HOURS.md](FIXED_HOURS.md) | Pinning lessons to exact slots. The OrarFix workbook (`Luni…Vineri` sheets, `Profesor` column, `ClassName[:SUBJECT]` cells), template writer, warn-and-skip reader, the web editor's name-matched manual pins, and the limitation that matters most: **pins are HARD only under the OR-Tools engine** — Legacy ignores them with a warning. |
| [EXCEL_IMPORT_EXPORT.md](EXCEL_IMPORT_EXPORT.md) | The `Date_Reale.xlsx` input schema (`Clase - rezumat` / `Profesori - rezumat`, headers row 4, data row 5+) and every derivation rule — shifts by grade, parallel splits (`/`-codes only), the FR/GER language-group label sets, consistency warnings. Both export formats (Legacy 3-part, room-centric "Orar Unirea"), `ScheduleExportBatch`, the **hardcoded output folder**, and EPPlus 5.8.14 noncommercial licensing. |
| [WEB_APP.md](WEB_APP.md) | The Blazor Server UI. SQLite profile store (`%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db`, `EnsureCreated`, no migrations), run state & snapshots as one JSON blob, portable profile files (v1 bundle format), the drag-and-drop schedule editors (per teacher and per class), the editable shift start times with preset fill-in, the Romanian/English text table and light/dark theme tokens (per browser, via a cookie — never in a profile), and how generation gets its input: **a copy of the active profile's catalog, never a workbook re-read from disk** (an empty profile refuses to generate). |

## Testing

There are no test projects yet. The console's `--verify-*` modes are the de-facto self-tests — see [SCHEDULEMAKER_CONTEXT.md § 7.2](SCHEDULEMAKER_CONTEXT.md#72-cli-modes) — but **do not run the generation ones**: they take far too long and almost always crash. Verify with `dotnet build` plus the import-only modes (`--analyze-excel-data`, `--inspect-excel`), and leave generation runs to the operator. See [SCHEDULEMAKER_CONTEXT.md § 11](SCHEDULEMAKER_CONTEXT.md#11-testing).

## See Also

- [../README.md](../README.md) — repository overview and quick start
- [../CLAUDE.md](../CLAUDE.md) — instructions for Claude Code working in this repo
