# ScheduleMaker.Web — Blazor Web App

> **Purpose**: Everything about the web front end — hosting, the SQLite profile store, run state & snapshots, portable profile files, the services that bridge to the scheduling engine, and the drag-and-drop schedule editor. For the engine itself see [SCHEDULING_ALGORITHMS.md](SCHEDULING_ALGORITHMS.md).

---

## 1. What it is

`ScheduleMaker.Web` is a **Blazor Server** app (classic `AddServerSideBlazor` model, .NET 8) that wraps the `ProiectOrarV2` scheduling engine in a browser UI. It is deliberately a **local, single-user tool**:

- All services are **singletons** — one active profile, one schedule, one edit board shared by every browser tab. This matches the engine, which keeps its selections in the process-wide static `RuntimeSchoolSettings`.
- No auth, no HTTPS redirection, no custom JavaScript, **zero JS interop** — even the file download works through a plain `<a>` to a minimal-API endpoint.
- The only bridge to the engine is a `ProjectReference` to `ProiectOrarV2.csproj`; the web app consumes `ProiectOrarV2.Algorithm.*` types directly (no DTO layer) and even stores them as JSON inside the DB.

## 2. Hosting & persistence (`Program.cs`)

- **SQLite + EF Core 8**, registered via `AddDbContextFactory<SchoolMakerDbContext>` (a factory, because the consumers are singletons).
- **DB file: `%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db`** — the path is computed in code; there is **no connection string in `appsettings.json`**. Placed outside the repo/output folder on purpose so it survives rebuilds.
- Schema comes from **`EnsureCreated()` — there are no EF migrations**. Any entity change requires deleting the `.db` file (or introducing migrations first).
- Middleware is minimal: static files → routing → one minimal-API endpoint (`GET /api/profile/export`) → `MapBlazorHub()` → `MapFallbackToPage("/_Host")`.
- `Date_Reale.xlsx` and `UnireaSettings.json` are linked into the output directory by the csproj, because the engine resolves them relative to the working directory (see `DataPathResolver`).
- Launch URLs: `https://localhost:62666` / `http://localhost:62667` (`launchSettings.json`).

## 3. Profiles — the storage model

A **profile** is a fully isolated saved dataset: the catalog (teachers, classes, subjects, assignments) plus the run state (settings, schedule, snapshots). Entities live in `Data/Entities.cs`; the context in `Data/SchoolMakerDbContext.cs`.

| Entity | Key | Notes |
|---|---|---|
| `DataProfileEntity` | `Id` (DB-generated) | `Name`, `Description`, timestamps, and **`RunStateJson`** — the whole run state as one JSON blob |
| `TeacherEntity` | composite `(ProfileId, Id)` | Unavailability and restrictions stored as JSON columns (`UnavailableDaysJson`, `UnavailableHoursJson`, `RestrictionsJson`) |
| `ClassEntity` | composite `(ProfileId, Id)` | `Profile` (academic track), `IsMorningShift`, `MaxHoursPerDay` |
| `SubjectEntity` | composite `(ProfileId, Id)` | `MaxHoursPerDay`, `MinConsecutiveHours`, `PreferDistributedSchedule` |
| `ClassSubjectEntity` | composite `(ProfileId, Id)` | The teacher↔class↔subject assignment + `NumberOfHoursPerWeek`; also carries `ParallelGroupId` / `SharedLessonGroupId` / `SynchronizedScheduleGroupId` / `DisplayAlias` / `PreferredClassroom` — **persisted but with no editing UI** (they only arrive via Excel import) |

Load-bearing details:

- **`Id` inside a profile is the app-assigned domain id** (`ValueGeneratedNever`); two profiles legitimately reuse id `1`. Uniqueness is the app's job — `SchoolDataService.NextId()` does `max + 1`.
- **No EF navigation properties** — `ProfileRepository.LoadProfile` rebuilds the object graph by hand into a `GetData` instance (and must first **clear the lists**, because the parameterless `GetData` ctor loads the hardcoded sample data). Dangling references are skipped, not thrown.
- **Saves are whole-profile delete-and-reinsert inside a transaction** (`SaveProfileData`) — no change tracking, fine at school scale.
- `DuplicateProfile` **preserves domain ids** so schedule slots inside the copied run state still resolve.
- Seeding: an empty DB gets one profile named **`"Default"`**. On startup the active profile is `ListProfiles()[0]` — **alphabetically first, not last-used**.

## 4. Run state, schedule storage & snapshots (`Data/ProfileRunState.cs`)

Everything beyond the editable catalog lives in **one JSON blob** on the profile row, so a profile is one atomic snapshot and new fields need no schema change:

- `Settings` (a serialized `SchoolSettings`), plus the last Generate-page selections (`SettingsProfile`, `Algorithm`, `ExcelFormat`).
- The active schedule: `ScheduleLabel`, `ScheduleCreatedAt`, `ScheduleScore`, `ScheduleIsValid`, `ScheduleErrors`, and `Slots`.
- `Snapshots` — named checkpoints (`ScheduleSnapshot`), each a deep clone of the schedule state. Restoring overwrites the live run state; snapshots survive "Fresh schedule".

**The schedule is not a table.** Each `SlotState` stores ids only: `ClassId`, `ClassSubjectId`, `Day`, `Hour`, `Classroom`.

> ⚠️ **`SlotState.Hour` is a class-local period index (0-based), not a clock hour.** The clock hour is always derived via `SchoolSettings.GetClockHour(class, period)` = shift starting hour + period. If the profile's shift start hours change after a schedule is saved, the same slots render at different clock times.

`SchoolDataService.BuildSlots` rehydrates `SlotState` → `TimeSlot` against the loaded graph; slots referencing missing ids are **silently dropped** (see gotcha § 6.2).

## 5. Portable profile files (`Data/ProfileBundle.cs`)

A whole profile as one indented JSON file, carryable between machines (format `Version = 1`, `App = "ScheduleMaker"`).

- **Export**: `GET /api/profile/export?includeSchedule=true|false` → `SchoolDataService.ExportActiveProfile` → `ProfileRepository.ExportProfile`. `includeSchedule=false` strips the schedule and snapshots but keeps settings and the Generate choices. `ProfileId` is zeroed in the file. Filename shape: `{name}.schedulemaker.json`.
- **Import** (Data Management page): `ProfileBundle.ReadAsync` validates with user-facing errors (not JSON / empty / wrong app marker / newer version), then `Normalize()` null-coalesces every list so hand-edited files can't crash. Two modes:
  - **New profile** — `ImportProfileAsNew`, name deduped (`"Draft"` → `"Draft (2)"`), never merges.
  - **Replace active** — `ImportProfileInto`, transactional row + run-state replace.
- `InsertRows` de-duplicates rows per section (`DistinctById`, first wins) so a hand-edited file can't break the composite key.
- The bundle **mirrors the stored entity rows on purpose** — a new column flows into the file format without a second mapping.

## 6. Services

### 6.1 `SchoolDataService` — the hub

Owns the active profile: the `GetData` catalog + `ProfileRunState`. One `_gate` lock guards every mutation; `event Action? ActiveProfileChanged` notifies the layout and pages (deliberately **not** raised by `PersistSchedule`, to avoid a re-broadcast loop).

- **Every edit writes straight through** — each mutator (`AddTeacher`, `AddClass`, `AddSubject`, `AddAssignment`, `Remove*`…) sorts and persists immediately. There is no Save button.
- Removals cascade through assignments and then call `PruneScheduleForData()`, dropping orphaned schedule slots.
- Data sources: `ImportFromProject()` (resolves `Date_Reale.xlsx`, forces `UnireaSettings`, resets the schedule; falls back to the built-in sample data), `ImportFromExcelAsync` (spools the upload to a temp file because `GetData` only reads paths; 20 MB cap), `Clean()` (empty catalog).
- Ordering: `ClassNameComparer` sorts class names naturally (`9A` before `10A`) by splitting leading digits from the section.

### 6.2 `ScheduleGenerationService` — bridge to the engine

`Generate(profile, algorithm, excelFormat, exportToExcel)` mirrors the console flow: load `SettingsProfile` → set the static `RuntimeSchoolSettings` → build the input → run the engine via `ScheduleGenerator.GenerateBestSchedules(ScheduleExportCount, ScheduleCandidatePoolSize)` (defaults 10 / 15) → optionally export.

> ⚠️ **The biggest gotcha in the app: generation does NOT use the profile catalog the user edited.** It builds a *fresh* `GetData` from `settings.DataExcelPath` — `UnireaSettings` re-reads `Date_Reale.xlsx`, and `DefaultSettings` has a null path, which means **the hardcoded sample dataset**. Ids in the generated schedule therefore come from that separate `GetData`, so a persisted schedule can rehydrate empty/partial against the profile graph (dangling ids are silently dropped).

- Fixed hours: reads `OrarFix` pins via `FixedScheduleReader`, and converts everything hand-placed in the schedule editor into **HARD `FixedAssignment` pins matched by class/subject/teacher *name*** (not id — deliberately, to survive the two-`GetData` id mismatch). See [FIXED_HOURS.md](FIXED_HOURS.md).
- **Manual pins are HARD only under the Google (OR-Tools) algorithm** — the Legacy engine ignores them, and the result carries an explicit warning saying so.
- Excel export goes through `ScheduleExportBatch`, which writes to a **hardcoded root**: `C:\Users\IulianMohonea\PersonalStuff\Generated Schedules\{timestamp}_{profileName}\Schedule_NN.xlsx`. Export exceptions are caught into `result.ExportError`.
- Runs on `Task.Run` from the Generate page. Because it mutates process-wide statics, **two concurrent generations would race**.

### 6.3 `ScheduleStateService` — the shared viewed/edited schedule

Mirrors `SchoolDataService.ActiveSchedule` on profile change; `Set(...)` persists through `PersistSchedule`. For the editor:

- `EnsureEditable` creates an empty `Schedule` labelled `"Manual schedule"` when none exists.
- `CanPlace(cs, day, clockHour, settings)` — non-mutating check: shift window, teacher double-booking, class double-booking. **It does not check teacher unavailability/restrictions** — those are only honoured by the solver.
- `Place` re-checks and persists; `RemoveSlot` removes by id.

## 7. Pages & user workflow

| Route | Page | Purpose |
|---|---|---|
| `/` | `Index.razor` | Menu: data-source line + cards to Data Management and Generate |
| `/profiles` | `Profiles.razor` | Profile CRUD: create-and-switch, switch, duplicate, rename, delete (no confirm) |
| `/data` | `DataManagement.razor` | Counts summary; import from project workbook / upload Excel / clean state; **export & import profile files** |
| `/teachers` | `Teachers.razor` | Add/remove teachers; the **only place assignments are created** (inline per-teacher add row) |
| `/classes` | `Classes.razor` | Add/remove classes (name, track, shift, max hours/day); assignment lists are read-only here |
| `/subjects` | `Subjects.razor` | Add/remove subjects (max hours/day, min consecutive, prefer-distributed) |
| `/generate` | `Generate.razor` | Pick settings profile / algorithm / Excel format, run generation on `Task.Run`, show results (summary grid, conflicts, warnings, flat best-schedule table); selections are remembered per profile |
| `/schedule` | `ScheduleView.razor` | Timetable grids by Teacher / Class / Classroom, grid zoom, snapshots, and the drag-and-drop teacher edit board |

The data pages share a sub-nav (`Shared/DataSubNav.razor`); `Shared/MainLayout.razor` carries the profile switcher, page zoom, and top nav, re-rendering on `ActiveProfileChanged`.

## 8. The schedule editor (`ScheduleView.razor`)

Selecting a specific teacher in "Edit teacher (drag & drop)" opens the edit board:

- A **palette of post-its**, one per `ClassSubject` of that teacher, showing class, remaining hours (`NumberOfHoursPerWeek − PlacedHours`), and subject; colour comes from an 8-colour pastel palette indexed by `subjectId % 8` so a subject keeps its colour. Exhausted post-its are disabled.
- Two gestures both funnel into `Place(...)`: click post-it → click cell, or native HTML5 drag-and-drop.
- While a post-it is selected, **cells that can't take it shade red** (driven by `CanPlace`); errors render inline in the exact cell. Placed lessons get a `×` remove button.
- The **Snapshots** panel saves/restores/deletes named checkpoints; **"Fresh schedule"** clears the live schedule but keeps snapshots.
- The read-only master grid shows one row per teacher/class/classroom with sticky row headers; hour range derives from each class's shift start + `MaxHoursPerDay`, widened by the schedule's own hours. Days are hardcoded **Monday–Friday**.

## 9. Known gotchas

1. **Generation ignores the edited profile catalog** (§ 6.2) — it re-reads the workbook named by the settings profile, or the sample data under `DefaultSettings`.
2. **Manual placements are HARD only under OR-Tools**; Legacy drops them (with a warning).
3. **No migrations** — schema changes require deleting `%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db`.
4. **Excel export path is hardcoded** in `ProiectOrarV2/Algorithm/ScheduleExportBatch.cs`.
5. **Process-wide static `RuntimeSchoolSettings`** + singleton services → not safe for concurrent users/tabs.
6. **`SlotState.Hour` is a period index**, converted to clock time through the *current* settings (§ 4).
7. **No confirmation prompts** on Clean state, Delete profile, Delete snapshot, or Remove teacher/class/subject (removals cascade and prune schedule slots).
8. `Index.razor`'s data-source line is misleading — `UsingExcel` resets to `false` on every profile load, so it always reports built-in sample data.
9. The grouping fields on assignments (`ParallelGroupId`, `SharedLessonGroupId`, `SynchronizedScheduleGroupId`, `DisplayAlias`, `PreferredClassroom`) round-trip through the DB and bundle files but are only populated by Excel import.
10. `DataPathResolver` searches the current directory and `AppContext.BaseDirectory` and walks **upwards through parents** — a stray `Date_Reale.xlsx` higher in the tree can win.

## 10. Source-file map

| File / class | Responsibility |
|---|---|
| `Program.cs` | Hosting, SQLite path + `EnsureCreated`, singleton DI, `GET /api/profile/export` |
| `Data/Entities.cs` | Profile + catalog row types (JSON columns for lists) |
| `Data/SchoolMakerDbContext.cs` | DbSets, composite `(ProfileId, Id)` keys |
| `Data/ProfileRepository.cs` | Row ↔ `GetData` mapping, profile CRUD, delete-and-reinsert saves, bundle export/import |
| `Data/ProfileRunState.cs` | The run-state blob: settings, schedule (`SlotState`), snapshots |
| `Data/ProfileBundle.cs` | Portable profile file format (v1), validation ladder, filename/describe helpers |
| `Services/SchoolDataService.cs` | Active profile hub: catalog mutations, data sources, snapshots, persistence |
| `Services/ScheduleGenerationService.cs` | Web bridge to the engine: settings statics, pins, generate, export |
| `Services/ScheduleGenerationResult.cs` | Generation result DTO + `ScheduleSlotRow` |
| `Services/ScheduleStateService.cs` | Shared viewed/edited schedule; `CanPlace` / `Place` / `RemoveSlot` |
| `Pages/*.razor` | See § 7 |
| `Shared/MainLayout.razor` | Profile switcher, page zoom, top nav |
| `wwwroot/css/site.css` | The app's entire styling (hand-written, no frameworks, no JS) |

## See also

- [SCHEDULEMAKER_CONTEXT.md](SCHEDULEMAKER_CONTEXT.md) — complete project context
- [SCHEDULING_ALGORITHMS.md](SCHEDULING_ALGORITHMS.md) — the two engines and how candidates are graded/selected
- [FIXED_HOURS.md](FIXED_HOURS.md) — OrarFix pins and manual HARD pins
- [EXCEL_IMPORT_EXPORT.md](EXCEL_IMPORT_EXPORT.md) — workbook input format and export formats
