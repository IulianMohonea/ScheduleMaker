# ScheduleMaker

ScheduleMaker generates weekly timetables ("orar") for a Romanian high school: given classes, teachers, subjects, weekly-hour requirements and teacher restrictions, it produces a Monday–Friday schedule with no double-bookings, exact weekly hours, balanced daily loads and no holes in a class's day — then grades the candidates and exports the best ones to Excel.

Two .NET 8 applications share one scheduling engine:

| Project | What it is |
|---|---|
| **`ProiectOrarV2`** | The scheduling engine + an interactive console app. One engine: a Google **OR-Tools CP-SAT** model of the whole timetable, which honours the fixed "OrarFix" pins. Input comes from `Date_Reale.xlsx` or a built-in sample dataset; output is Excel (EPPlus). |
| **`ScheduleMaker.Web`** | A Blazor Server UI over the same engine: profile-based data management in SQLite, a drag-and-drop schedule editor with snapshots, generation, and portable profile files. |

## Documentation

**Start at [docs/README.md](docs/README.md)** — the documentation index. The main documents:

- [docs/CODE_MAP.md](docs/CODE_MAP.md) — file-by-file code map with task → files routes and call chains (start here to change code)
- [docs/SCHEDULEMAKER_CONTEXT.md](docs/SCHEDULEMAKER_CONTEXT.md) — complete project context (domain model, architecture, settings, glossary)
- [docs/ORTOOLS_ALGORITHM.md](docs/ORTOOLS_ALGORITHM.md) — the engine, grading and selection
- [docs/FIXED_HOURS.md](docs/FIXED_HOURS.md) — OrarFix workbooks and manual pins
- [docs/EXCEL_IMPORT_EXPORT.md](docs/EXCEL_IMPORT_EXPORT.md) — input schema and export formats
- [docs/WEB_APP.md](docs/WEB_APP.md) — the web app, profiles, snapshots, editor

## Quick start

```powershell
# Interactive console: pick settings profile, algorithm, Excel format, fixed schedule
dotnet run --project ProiectOrarV2

# Web UI (https://localhost:62666)
dotnet run --project ScheduleMaker.Web

# Self-tests / utilities (full list in docs/SCHEDULEMAKER_CONTEXT.md § 7.2)
dotnet run --project ProiectOrarV2 -- --verify-full-generation
dotnet run --project ProiectOrarV2 -- --verify-orarfix-selftest
dotnet run --project ProiectOrarV2 -- --analyze-excel-data Date_Reale.xlsx
```

> ⚠️ Generated Excel files go to a **hardcoded folder** (`C:\Users\IulianMohonea\PersonalStuff\Generated Schedules`) — see the known issues in [docs/SCHEDULEMAKER_CONTEXT.md § 12](docs/SCHEDULEMAKER_CONTEXT.md#12-known-issues--dead-code) before running on another machine. The web app's database lives at `%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db`.

## Repository layout

```
ScheduleMaker/
├── docs/                  # Documentation (start at docs/README.md)
├── ProiectOrarV2/         # Engine + console app (Algorithm/ is the library)
├── ScheduleMaker.Web/     # Blazor Server UI
├── Date_Reale.xlsx        # Real input workbook (two summary sheets)
├── OrarFix.xlsx           # Fixed-hours workbook (pinned lessons)
└── ProiectOrarV2.sln
```
