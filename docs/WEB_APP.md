# ScheduleMaker.Web — Blazor Web App

> **Purpose**: Everything about the web front end — hosting, the SQLite profile store, run state & snapshots, portable profile files, the services that bridge to the scheduling engine, and the drag-and-drop schedule editor. For the engine itself see [ORTOOLS_ALGORITHM.md](ORTOOLS_ALGORITHM.md).

---

## 1. What it is

`ScheduleMaker.Web` is a **Blazor Server** app (classic `AddServerSideBlazor` model, .NET 8) that wraps the `ProiectOrarV2` scheduling engine in a browser UI. It is deliberately a **local, single-user tool**:

- All services are **singletons** — one active profile, one schedule, one edit board shared by every browser tab. This matches the engine, which keeps its selections in the process-wide static `RuntimeSchoolSettings`.
- No auth, no HTTPS redirection. **Two small JS files**, both plain `<script>` tags in `_Host.cshtml`: `wwwroot/js/prefs.js` (the app's only interop call — writes the UI-preferences cookie and flips `<html data-theme>`) and `wwwroot/js/dragdrop.js` (the browser-side half of the schedule board's drag-and-drop, § 8 — no interop, no round trips). Everything else, including the file download, is plain HTML (a `<a>` to a minimal-API endpoint).
- The only bridge to the engine is a `ProjectReference` to `ProiectOrarV2.csproj`; the web app consumes `ProiectOrarV2.Algorithm.*` types directly (no DTO layer) and even stores them as JSON inside the DB.

## 2. Hosting & persistence (`Program.cs`)

- **SQLite + EF Core 8**, registered via `AddDbContextFactory<SchoolMakerDbContext>` (a factory, because the consumers are singletons).
- **DB file: `%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db`** — the path is computed in code; there is **no connection string in `appsettings.json`**. Placed outside the repo/output folder on purpose so it survives rebuilds.
- Schema comes from **`EnsureCreated()` — there are no EF migrations**. `EnsureCreated` builds the schema only when the file does not exist; against an older database it does **nothing**, so a property added to an entity would turn every read of that table into `SQLite Error 1: no such column`.
- **`Data/SchemaUpgrade.cs` closes that gap** and runs right after `EnsureCreated()` in `Program.cs`. It holds one row per column added since the first release (`Classes.BlockedSlotsJson` so far) with the definition `EnsureCreated` would have given it plus a default, checks `pragma_table_info`, and issues `ALTER TABLE … ADD COLUMN` for whatever is missing. Idempotent, and a no-op on a fresh database. **Adding an entity property means adding a row there** — existing profiles then keep working untouched. Anything not purely additive (renamed/retyped column, new table, changed key) is out of its scope and still means deleting the `.db` file or introducing real migrations. Covered by `SchemaUpgradeTests`, which drops the column to recreate an old database and reads it back.
- Middleware is minimal: static files → routing → three minimal-API endpoints (`GET /api/profile/export`, `GET /api/schedule/export/unirea-xlsx`, `GET /api/schedule/export/unirea-csv`) → `MapBlazorHub()` → `MapFallbackToPage("/_Host")`. All are plain GETs the browser saves as attachments, which is why their buttons are `<a href download>` links and need no JS interop (**the `download` attribute is required** — see gotcha 13); all send `Cache-Control: no-store`, since the thing being downloaded changes with every edit.
- **`appsettings.json` pins `Microsoft.EntityFrameworkCore.Database.Command` to `Warning`.** At the `Information` default EF prints every statement it runs to the console, which buries the app's own output and is slow in its own right (console I/O per statement). Raise it back only to debug a query.
- `_Host.cshtml` reads the UI-preferences cookie and passes language/theme into the root component, so the page is rendered in the right language from the first byte (§ 6.4).
- `Date_Reale.xlsx` and `UnireaSettings.json` are linked into the output directory by the csproj, because the engine resolves them relative to the working directory (see `DataPathResolver`).
- Launch URLs: `https://localhost:62666` / `http://localhost:62667` (`launchSettings.json`).

## 3. Profiles — the storage model

A **profile** is a fully isolated saved dataset: the catalog (teachers, classes, subjects, assignments) plus the run state (settings, schedule, snapshots). Entities live in `Data/Entities.cs`; the context in `Data/SchoolMakerDbContext.cs`.

| Entity | Key | Notes |
|---|---|---|
| `DataProfileEntity` | `Id` (DB-generated) | `Name`, `Description`, timestamps, and **`RunStateJson`** — the whole run state as one JSON blob |
| `TeacherEntity` | composite `(ProfileId, Id)` | Unavailability and restrictions stored as JSON columns (`UnavailableDaysJson`, `UnavailableHoursJson`, `RestrictionsJson`) |
| `ClassEntity` | composite `(ProfileId, Id)` | `Profile` (academic track), `IsMorningShift` (a grouping label, not a start time), **nullable `MaxHoursPerDay`** (null = no limit), and **`BlockedSlotsJson`** — the periods this class may not be taught in |
| `SubjectEntity` | composite `(ProfileId, Id)` | **nullable `MaxHoursPerDay`** (null = no limit), `MinConsecutiveHours`, `PreferDistributedSchedule` |
| `ClassSubjectEntity` | composite `(ProfileId, Id)` | The teacher↔class↔subject assignment + `NumberOfHoursPerWeek`; also carries `ParallelGroupId` / `SharedLessonGroupId` / `SynchronizedScheduleGroupId` / `DisplayAlias` / `PreferredClassroom` — **persisted but with no editing UI** (they only arrive via Excel import) |

Load-bearing details:

- **`Id` inside a profile is the app-assigned domain id** (`ValueGeneratedNever`); two profiles legitimately reuse id `1`. Uniqueness is the app's job — `SchoolDataService.NextId()` does `max + 1`.
- **No EF navigation properties** — `ProfileRepository.LoadProfile` rebuilds the object graph by hand into a `GetData` instance (and must first **clear the lists**, because the parameterless `GetData` ctor loads the hardcoded sample data). Dangling references are skipped, not thrown.
- **Saves are whole-profile delete-and-reinsert inside a transaction** (`SaveProfileData`) — no change tracking. Fine for the edits it was written for (adding a teacher/class/subject, one at a time by hand), but it is **not** cheap: a real workbook is ~1,100 SQL statements and ~200 ms per call, and every one of them is logged. Any edit a user repeats quickly needs a targeted writer instead — `SaveTeacherConstraints` and `SaveClassBlocks` (1–2 statements) are the ones that exist, for blocked hours.
- `DuplicateProfile` **preserves domain ids** so schedule slots inside the copied run state still resolve.
- Seeding: an empty DB gets one profile named **`"Default"`**. On startup the active profile is `ListProfiles()[0]` — **alphabetically first, not last-used**.

## 4. Run state, schedule storage & snapshots (`Data/ProfileRunState.cs`)

Everything beyond the editable catalog lives in **one JSON blob** on the profile row, so a profile is one atomic snapshot and new fields need no schema change:

- `ImportWarnings` — what the Excel import that filled the profile found wrong in **that workbook**. A record of the file, shown on the **Data page** next to the source it came from (`data.importWarnings`), and deliberately **not** handed to a generation run — it describes a workbook, and one of the two messages ("listed in the class summary but no teacher summary row assigns it") is about a row the import turns into no assignment at all, so nothing in the catalog could ever clear it. It is therefore **dropped the moment anything in the catalog is edited by hand** (`PersistData(catalogEdited: true)`, which every mutator uses): once a person has changed the catalog, the snapshot describes nothing they can act on, and a user who deletes the subject a warning names must not keep being told about it. Generation warns about the catalog it is given instead (§ 6.2).
- `Settings` (a serialized `SchoolSettings` — the school day's ends, the afternoon shift's hour and `AfternoonGrades` included), plus the last Generate-page selections (`SettingsProfile`, `ExcelFormat`). Because the bundle carries the run state, **saved settings travel in an exported profile file** with no extra mapping. A run state written by an older build deserialises whatever it lacks into the current defaults (07:30–18:30, afternoon from 11:30 for grades 9–10) and drops what nothing reads any more (its `Algorithm` selection).

  > **`ProfileRunState.Repaired()` fixes what an old blob carries, on every load** (`LoadRunState`, `ExportProfile`, and both bundle-import writes). Today that is the **export language**: profiles saved before Romanian became the default hold `"en-US"` in their settings, which is exactly why their Excel came out saying `Monday` and `Room:` long after the default changed. Nothing in the app can pick that value — the Generate page's two presets are the only writers and both are Romanian — so an `en-*` tag in a stored blob is a stale default, not a choice. Snapshots keep their own `SchoolSettings` copy, so they are repaired too. Add the next such fix to that one method rather than to a load site.
- `ImportWarnings` — what the Excel import that filled this profile complained about (`GetData.ImportWarnings`, the class-vs-teacher hour mismatches). Stored here because **generation reads the catalog, never the workbook**, so this is the only place those warnings survive; `CloneDataForGeneration` copies them back onto the graph it hands the run, and the Generate page renders them.
- The active schedule: `ScheduleLabel`, `ScheduleCreatedAt`, `ScheduleScore`, `ScheduleIsValid`, `ScheduleErrors`, and `Slots`.
- `Snapshots` — named checkpoints (`ScheduleSnapshot`), each a deep clone of the schedule state. Restoring overwrites the live run state; snapshots survive "Fresh schedule".

**The schedule is not a table.** Each `SlotState` stores ids only: `ClassId`, `ClassSubjectId`, `Day`, `Hour`, `Classroom`.

> ⚠️ **`SlotState.Hour` is a period index (0-based), not a clock hour.** The clock hour is always derived via `SchoolSettings.GetClockHour(class, period)` = `StartingHour + period`. If the day's first hour changes after a schedule is saved, the same slots render at different clock times.

`SchoolDataService.BuildSlots` rehydrates `SlotState` → `TimeSlot` against the loaded graph; slots referencing missing ids are **silently dropped**. Ids now line up by construction — generation runs on a copy of the profile catalog, which preserves them (§ 6.2) — so this only bites a slot whose assignment was deleted after the schedule was saved.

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

- **Every edit writes straight through** — each mutator (`AddTeacher`, `AddClass`, `AddSubject`, `AddAssignment`, `Remove*`…) sorts and persists immediately via `PersistData()` (the whole-profile rewrite, § 3). There is no Save button.
- **Blocked hours are the exception, deliberately**: `BlockTeacherHour` / `UnblockTeacherHour` / `BlockClassPeriod` / `UnblockClassPeriod` write only the row they changed (`ProfileRepository.SaveTeacherConstraints` / `SaveClassBlocks`) and raise **no** `ActiveProfileChanged`. Blocking is a fast, repeated gesture and it only ever changes one JSON column; going through `PersistData()` cost ~1,100 statements and made a click take seconds. Nothing else needs the event — the page repaints from its own click handler.
- Removals cascade through assignments and then call `PruneScheduleForData()`, dropping orphaned schedule slots.
- Data sources: `ImportFromExcelAsync` (spools the upload to a temp file because `GetData` only reads paths; 20 MB cap), `Clean()` (empty catalog). The upload records the import's warnings on the run state (§ 4) and leaves the hour settings at their defaults.
- **An Excel import is additive: it never overwrites a catalog.** The workbook goes into a **brand-new profile named after the file** (extension dropped, deduped through the same `UniqueName` a profile-file import uses — `Date_Reale` → `Date_Reale (2)`), and that profile becomes active. The profile that was active is left saved exactly as it was, schedule and run state included — nothing is written to it, because every edit was already persisted as it was made, so *switching back to it* is the whole recovery story. The one exception is an **empty** active profile: with nothing to preserve it is filled in place, so a fresh start plus one import stays a single profile rather than leaving a stray empty one behind. `ImportFromExcelAsync` returns an `ExcelImportOutcome` (`CreatedProfile`, `ProfileName`) so the page can say which of the two happened. This matches `ImportProfileFromBundle`, which has always been additive (§ 5); the difference is that the Excel path has no *replace-active* mode at all — use **Clean state** first if replacing in place is really what you want.
- **`CloneDataForGeneration()` is what generation consumes** — a fresh `LoadProfile` of the active profile, sorted, with the stored import warnings put back on it. It must be a copy: a produced `Schedule` holds references to the very `Class`/`ClassSubject` objects it was built from, and `Data` is the graph every editor page is bound to — sharing it would let a later catalog edit rewrite a finished timetable (and it used to let the early-first search's `ScheduledHours` scratch state leak into the UI). Reloading from SQLite is safe precisely because every edit writes through immediately.
- Ordering: `ClassNameComparer` sorts class names naturally (`9A` before `10A`) by splitting leading digits from the section.
- **Hour settings**: `CloneSettings()` hands a page a detached copy to bind to (the `Settings` property returns the live object every grid reads — never edit that in place); `PresetSettings(profile)` loads a preset *without* saving it, so a preset button is only a suggestion; `SaveSettings(settings, basedOn)` writes it to the run state and records which preset it came from.

### 6.2 `ScheduleGenerationService` — bridge to the engine

`Generate(data, settings, profile, algorithm, excelFormat, exportToExcel)` mirrors the console flow: set the static `RuntimeSchoolSettings` → run the engine on the caller's catalog via `ScheduleGenerator.GenerateBestSchedules(ScheduleExportCount, ScheduleCandidatePoolSize)` (defaults 10 / 15) → optionally export.

- **`SharedRoomHours`** lists every hour the produced timetable puts two classes in one room (`ClassroomHelper.GetSharedRoomHours`). Not conflicts — the solver prices them and the paired base rooms are asked for more hours than a week holds — but the one part of a finished timetable that is a compromise, so the page gives them a panel of their own with the reason rather than leaving them to be found by eye.
- **`CatalogWarnings` are recomputed every run** (`FindCatalogWarnings`): an assignment with no weekly hours, an assignment with no classroom (it books no room — see the classroom rule), a class with no assignments. They describe the catalog the run was handed, so they cannot report something already fixed. They replaced an echo of the profile's stored *import* warnings, which did exactly that.

> **Both inputs are the active profile's own, passed in by the page** — `settings` from `CloneSettings()`, `data` from `CloneDataForGeneration()`. Neither is reloaded from a preset or a workbook inside the service. `settings` used to be `SettingsSelector.Load(profile)`, which silently threw away edited shift hours; `data` used to be a fresh `GetData(settings.DataExcelPath)`, which silently threw away the whole edited catalog — under `DefaultSettings`' null path it scheduled **the hardcoded sample dataset** instead. The `profile` argument is now only the label/`RuntimeSchoolSettings.CurrentProfile`. Choosing a preset in the Generate dropdown *applies and saves* it (`OnProfileSelected`); since it no longer decides the data, and the two presets describe the same day and shifts, what it actually moves is the export language, the workbook path and the candidate counts.

> **An empty catalog stops the run**: no classes or no assignments returns `Succeeded = false` carrying the `gen.error.noData` key, instead of quietly scheduling data the user never loaded. `settings.DataExcelPath` is now read by nothing in the web app (the console still uses it); `OrarFixExcelPath` is still a workbook and still read here.

- The result reports what it actually ran on — `SourceClassCount` / `SourceTeacherCount` / `SourceAssignmentCount`, rendered as `generate.dataFromProfile`.
- Fixed hours: reads `OrarFix` pins via `FixedScheduleReader`, and converts everything hand-placed in the schedule editor into **HARD `FixedAssignment` pins matched by class/subject/teacher *name*** (not id). Name matching predates the catalog switch — the two graphs now share ids — but it still covers a schedule saved before its assignments were rebuilt. See [FIXED_HOURS.md](FIXED_HOURS.md).
- **Hand-placed lessons are HARD pins; generated ones are not.** `BuildManualPins` takes only slots with `TimeSlot.Id != 0` — the solution reader leaves a generated slot at 0, while `Place` and `MoveSlot` stamp a real id, so dragging a lesson is what turns it into a pin. Pinning the whole board would make a regeneration reproduce the previous run exactly, and would let a timetable produced before a rule existed (the shifts, say) override that rule. A pin is also the only thing that lets a class's day start outside its shift ([ORTOOLS_ALGORITHM § 1.2](ORTOOLS_ALGORITHM.md#12-classdaywindows--the-shifts-settled-first)).
- Excel export goes through `ScheduleExportBatch`, which writes to a **hardcoded root**: `C:\Users\IulianMohonea\PersonalStuff\Generated Schedules\{timestamp}_{profileName}\Schedule_NN.xlsx`. Export exceptions are caught into `result.ExportError`.
- Runs on `Task.Run` from the Generate page. Because it mutates process-wide statics, **two concurrent generations would race**.

### 6.3 `ScheduleStateService` — the shared viewed/edited schedule

Mirrors `SchoolDataService.ActiveSchedule` on profile change; `Set(...)` persists through `PersistSchedule`. For the editor:

- `EnsureEditable(settings, required, newScheduleLabel)` creates an empty `Schedule` when none exists; **the caller supplies the label** (the Schedule page passes the translated `schedule.manualLabel`) because it is stored with the schedule and later shown verbatim.
- `CanPlace(cs, day, clockHour, settings, ignoreTimeSlotId = null)` — non-mutating check: the **school day** (deliberately not the class's shift — a hand-placed lesson becomes a pin, and a pin is allowed to pull a class's day outside its shift), **blocked hours**, teacher double-booking, class double-booking, **classroom double-booking**. `ignoreTimeSlotId` leaves one slot out of the busy checks, so a lesson being moved never collides with itself. The blocked-hour check runs through `TeacherRestrictionHelper`, the same authority the solver uses, so the editor refuses exactly what the solver would: the class's `BlockedSlots` (`place.err.classBlocked`) and then the teacher's restrictions and unavailable days/hours (`place.err.teacherBlocked`).
- **The classroom is a resource like the teacher.** A lesson is refused when a room it **visits** already holds *another* class at that clock hour (`place.err.classroomBusy`, which names the room and that class) — so putting hours on the teacher board also respects who else is in the lab. Two classes sitting in their own base room at one hour are **not** refused: the workbook names a class's room on the hours it spends in the gym too, so that booking cannot be enforced (see [SCHEDULEMAKER_CONTEXT § 2.5](SCHEDULEMAKER_CONTEXT.md#25-classrooms--a-booked-resource-classroomhelper)) — the solver prices those overlaps instead. `ClassroomHelper` decides both for the editor and the solver alike: rooms come from the catalog (`ClassSubject.PreferredClassroom`, the workbook's `Sali` column, every room in a `"14, 16"` list), a lesson the catalog gives no room occupies nothing, and lessons of the same class or of one combined lesson (`SharedLessonGroupId`) are allowed to share. Rooms are booked on the **clock** timeline, since a room belongs to no class.
- **An assignment's room is set where the assignment is made.** `ClassSubject.PreferredClassroom` used to be written only by the Excel import, so an assignment added by hand booked nothing and printed a synthetic `Room 512` label — no room clash could ever refuse it. The Teachers-page add row now takes an **optional room** in the same shape as the `Sali` column (`14`, or `14, 16` when the subject's groups run at once in two), which `SchoolDataService.AddAssignment` normalises (trimmed; **blank is stored as null**, not `""`) and stores verbatim — `ClassroomHelper.SplitRooms` is what parses the separators. Leaving it blank is still legitimate and still means *the catalog does not say where this is*, which is why both list pages print *no room* rather than the resolved placeholder label. The room field is deliberately **not** cleared between adds: several subjects for one class usually share a home room.
- `Place` re-checks and persists; `RemoveSlot` removes by id.
- `MoveSlot(timeSlotId, day, clockHour, settings)` relocates a lesson already on the board. It is **not** `RemoveSlot` + `Place`: hours left is unchanged by a move, so the hours-left gate never applies, and a refused move leaves the schedule untouched. It re-checks through `CanPlace` with itself excluded, and a drop back onto its own cell is a silent no-op.
- On failure all three return **`Error` as a `UiStrings` key**, not a sentence (`place.err.*`), plus the **`ErrorArgs`** to format into it — the room and the class holding it, for the refusal that has something to point at. See § 6.4.

### 6.4 `UiPreferences` — interface language & light/dark theme

The **only scoped service** in the app (one per Blazor circuit); everything else is a singleton. It holds the viewer's two UI choices and the `T(...)` translation call every component uses.

- **Languages: Romanian (default) and English.** All chrome lives in one hand-written table, `Services/UiStrings.cs` — `Dictionary<string, (string Ro, string En)>`, no `.resx`, no satellite assemblies. `Prefs.T("key")` translates, `Prefs.T("key", a, b)` also `string.Format`s `{0}`…, `Prefs.Day(dayOfWeek)` translates a weekday, `Prefs.Culture` is the matching `CultureInfo` for `ToString("g", …)` dates. **An unknown key renders as itself**, so a typo is visible rather than blank.
- **Stored in one cookie**, `schedulemaker.prefs` = `ro|light` / `en|dark`, for a year — never in SQLite, so it is per person/per machine and neither travels in an exported profile bundle nor is touched by importing one.
- **A cookie, not `localStorage`, because the server has to read it**: `_Host.cshtml` parses it (`UiPreferences.ParseCookie`), stamps `lang`/`data-theme` on `<html>`, and passes both tags to `App` as `param-LanguageTag` / `param-ThemeTag`; `App.OnInitialized` calls `Prefs.Adopt(...)` before the first render. So prerendering stays on, the first paint is already correct, and **no JS runs before anything renders** — a blank page is not a possible failure mode.
- **Writing** is the one interop call: `prefs.js`'s `save(...)` sets the cookie and flips `<html data-theme>` (that element is outside the Blazor render tree). It catches everything — a browser refusing cookies still gets the change for the session, just not remembered.
- **The setters are synchronous** (`SetLanguage` / `SetTheme` / `ToggleLanguage` / `ToggleTheme`): they mutate, raise `Changed`, and *then* start the cookie write without awaiting it. This ordering is load-bearing — an earlier version awaited the interop call inside the event handler and the UI only repainted on the next navigation.
- **Re-render — the part that is easy to get wrong.** Blazor **skips re-rendering a child component whose parameters are definitely unchanged** (`ParameterView.DefinitelyEquals`), and a routed page has no parameters at all. So `MainLayout` re-rendering does **not** re-render the page in its `@Body`: an earlier version repainted the header and nav into the new language while the page underneath stayed in the old one until the next navigation. Every component that renders translated text therefore inherits **`Shared/LocalizedComponentBase`**, which injects `Prefs` and subscribes to `Changed` → `InvokeAsync(StateHasChanged)`. It seals `OnInitialized` and implements `IDisposable` explicitly so the subscription can't be lost; override `OnInitializedCore` / `DisposeCore` instead, and **don't add `@implements IDisposable`** to a component that inherits it. `MainLayout` can't inherit it (it needs `LayoutComponentBase`) so it subscribes by hand.

> The same skip-the-unchanged-child rule means **switching the dataset from the header switcher doesn't refresh the page either** — `Profiles.razor` only works because it subscribes to `ActiveProfileChanged` itself. Pre-existing, and unrelated to localization.

**Singletons must not hold translated text.** `SchoolDataService`, `ScheduleStateService`, `ScheduleGenerationService` and `ProfileBundle` are shared by every tab, so they hand the UI a key and let the page resolve it:

| Producer | Carries | Rendered by |
|---|---|---|
| `SchoolDataService.Source` | `DataSourceInfo(TextKey, Args)` — `source.*` | `Prefs.T(Source.TextKey, Source.Args)` |
| `ScheduleStateService.CanPlace` / `Place` / `MoveSlot` | `Error` = a `place.err.*` key + `ErrorArgs` | `Prefs.TOrSelf(error, errorArgs)` |
| `ScheduleGenerationService` warnings and conflicts | `gen.warn.*` / `gen.error.*` key mixed with engine English | `Prefs.TOrSelf(warning)` |
| `ProfileBundle.ReadAsync` | `ProfileBundleException(TextKey, Args)` | `Prefs.T(ex.TextKey, ex.Args)` |

`Prefs.TOrSelf(s)` translates `s` when it is a known key and returns it unchanged otherwise — the bridge for lists that mix web-authored keys with engine text. `Prefs.TOrSelf(s, args)` also fills the key's `{0}`… placeholders, so a singleton can name what it refused without choosing the language.

> **Text from the scheduling engine is not translated.** Generation conflicts and `FixedScheduleReader` warnings come from the shared `ProiectOrarV2` project and stay in English in both languages; only web-authored messages carry a key. The conflict list mixes the two — the web's own `gen.error.*` entries sit among engine sentences — so it renders through `TOrSelf`, not `T`.

**Theming.** `wwwroot/css/site.css` defines the whole palette as custom properties on `:root` and redefines every one of them under `[data-theme="dark"]`. A new rule must use a token — **a hardcoded hex survives the theme switch unchanged**. Lesson tiles are the exception: their background is an inline style from `ScheduleView`'s subject palette, which has a light and a dark set of the same eight hues (`LightSubjectPalette` / `DarkSubjectPalette`, indexed by `subjectId % 8`), with the ink supplied by the `--ink-on-lesson` token.

**Adding UI text**: add one entry to `UiStrings.Table` with both languages, then `@Prefs.T("your.key")` — and make the component `@inherits LocalizedComponentBase`, or its text will not follow the language switch. Never put a literal sentence in a `.razor` file.

## 7. Pages & user workflow

| Route | Page | Purpose |
|---|---|---|
| `/` | `Index.razor` | Menu: data-source line + cards to Data Management and Generate |
| `/profiles` | `Profiles.razor` | Profile CRUD: create-and-switch, switch, duplicate, rename, delete (no confirm) |
| `/data` | `DataManagement.razor` | Counts summary; import an Excel workbook (one **Import** button — the file input is hidden inside its label — which lands in a **new profile** unless the active one is empty, leaving the old one saved) / clean state; **export & import profile files** |
| `/teachers` | `Teachers.razor` | Add/remove teachers; the **only place assignments are created** (inline per-teacher add row: class, subject, **optional room**, hours/week). The assignment table shows each one's room, or *no room* when the catalog does not say |
| `/classes` | `Classes.razor` | Add/remove classes (name, track, **shift** — which decides the earliest hour the class may be taught at, so it is not just a printing label, **optional** max hours/day — blank means no limit); assignment lists are read-only here, and show each assignment's room |
| `/subjects` | `Subjects.razor` | Add/remove subjects (max hours/day, min consecutive, prefer-distributed) |
| `/generate` | `Generate.razor` | Pick settings profile / algorithm / Excel format, run generation on `Task.Run`, show results (summary grid, conflicts, warnings, flat best-schedule table); selections are remembered per profile |
| `/schedule` | `ScheduleView.razor` | Timetable grids by Teacher / Class / Classroom, grid zoom, snapshots, and the drag-and-drop edit boards (per teacher **and** per class) |

The data pages share a sub-nav (`Shared/DataSubNav.razor`); `Shared/MainLayout.razor` carries the profile switcher, page zoom, and top nav, re-rendering on `ActiveProfileChanged`.

> **Tab order is the order the work is done in: Menu → Data Management → Schedule → Profiles → Generate.** Generate used to sit second, ahead of the pages that prepare what it runs on; it is the last step, so it is the last tab. The order lives only in `MainLayout`'s `<nav class="top-nav">` markup — no route, no list, and nothing else depends on it.

> **`/schedule` runs full-width.** `MainLayout` stamps a `wide` class on `.page` for the routes in its `WideRoutes` list (currently just `schedule`), and `.page.wide` drops the 1100px `max-width` and trims the chrome around the grid — smaller title, tighter nav/panels, and `.scroll` capped at `calc(100vh - 220px)` instead of a flat `480px`, so the timetable grows with the window. 1100px is a *reading* measure and the timetable is ~40 columns wide, which is the whole reason for the split; every other page keeps the narrow column. The control cluster is held back to 1100px (`.page.wide .panel-row`) because only the grid benefits from more width. Timetable `thead` cells are `position: sticky` against `.scroll` — the master grid's head is two rows, so the day row carries a fixed `height: 24px` purely so the hour row below it has a known `top` offset, and the rowspan corner cell is sticky in both directions with a higher `z-index` than either. Adding a route to `WideRoutes` is the whole opt-in.

> **At 100% zoom the whole week always fits — that is a contract, not a happy accident.** The master table is `table-layout: fixed; width: 100%`, and its per-column preference (`--col-min`, 26px) is wrapped in `min-width: min(100%, calc(var(--row-head-w) + var(--cols) * var(--col-min)))`. `--cols` is set inline by `ScheduleView` as `Days.Length * hours.Count`. Making it a bare `calc(...)` floor instead is the trap: real data is `--cols: 60` (five days over the twelve hours of the school day, 07:30–18:30), which floors the table at 1720px and pushes Thursday and Friday off a 1366px screen. Wrapped in `min()` the preference applies only when the window can afford it, and columns share what there is when it can't — so a full week reads as ~19px columns at 1366px rather than as three and a half days. **Zooming in is how you read a cramped grid**: `zoom` scales the block past the viewport and the page scrolls sideways, so seeing fewer days is expected above 100%. The guarantee is about 100% only. On the wide page the master grid's inherited `0.3rem` cell padding also drops to 1px — at these column widths it was taking two thirds of a column.

> The **Snapshots panel starts folded** (`_snapshotsOpen`, a field so it survives re-render) — it was the biggest block of chrome between the page top and the grid, and it is an occasional action. Its heading is the toggle and the fold badge shows the snapshot count while closed, so nothing is hidden without a trace.

> The **Data Management** tab is a plain `<a>` with a hand-computed `active` class, not a `NavLink`: its section is several *flat* routes (`data`, `teachers`, `classes`, `subjects` — listed in `DataSectionRoutes`), and a `NavLink href="data"` matches only the first, so the tab went dark the moment you opened Teachers/Classes/Subjects. Adding a page to the sub-nav means adding its route there too. `MainLayout` subscribes to `LocationChanged` because no `NavLink` is watching the URL on that tab's behalf. Its top-right corner (`.corner-prefs`) holds the two per-viewer toggles — **language (🌐 Română / English) and theme (☀️ Luminos / 🌙 Întunecat)**, each a single pill showing the setting in force with the action in its tooltip (§ 6.4).

## 8. The schedule editor (`ScheduleView.razor`)

There are **two edit boards — one per teacher, one per class** — and three ways into them: the "Edit teacher (drag & drop)" / "Edit class (drag & drop)" dropdown, or **clicking a name in the first column of the overview grid** (`OpenBoard`), which is the same click for either perspective. `BackToOverview` (and the dropdown's "— overview —" option) leaves. Only one board is open at a time; the Classroom perspective stays read-only, because a classroom is derived from the assignment (`ClassroomHelper.ResolveLabel`), not assigned — though it is still *booked*: a room already holding another class refuses a placement made from either board (§ 6.3).

A board is a **palette of post-its** plus a drop grid:

| | Teacher board | Class board |
|---|---|---|
| Palette | one post-it per `ClassSubject` of that teacher | one per `ClassSubject` of that class |
| Post-it top line (`pi-main`) | class name | subject |
| Post-it bottom line (`pi-alt`) | subject | **teacher who takes it** |
| Grid rows | the *global* hour range (`GetHourRange`) | that class's whole legal day: `GetScheduleWindowPeriods` from the day's first hour, widened by already-placed slots and blocks (`ClassBoardHours`) |

- `pi-main` / `pi-alt` are **layout roles, not fields** — which value goes where depends on the board. The `.for-class` modifier widens the tile, since subject and teacher names are longer than a class code.
- Post-its show remaining hours (`NumberOfHoursPerWeek − PlacedHours`) and are disabled when exhausted; colour comes from an 8-colour palette indexed by `subjectId % 8` (a light and a dark set, § 6.4) so a subject keeps its colour.
- Two gestures both funnel into one `Place(...)`, which resolves the dragged/selected post-it through `BoardClassSubjects()` — whichever board is open. Placement itself is unchanged: `ScheduleState.CanPlace` / `Place` is still the single authority, so both boards enforce the same rules — including the classroom one, which is why a cell can be refused by a class that is on neither board.
- **Placed lessons are draggable too**, and a drop on another cell is a *move* (`OnSlotDragStart` → `MoveSlot`), not a delete-and-re-place. `_dragSlotId` marks it as a move; `_dragClassSubjectId` marks a new placement from the palette. `OnDragEnd` clears both, so a cancelled drag leaves nothing behind.
- ⚠️ **The drag only works because of `wwwroot/js/dragdrop.js`.** `@ondragover:preventDefault="true"` on the drop cell is *not* enough on its own and was silently doing nothing: Blazor's `EventDelegator.setPreventDefault` only records a flag on the element, and the `document.addEventListener` that reads that flag is registered **only for event names that have a real `@on…` handler somewhere on the page**. With no `@ondragover` handler, no `dragover` listener exists, the default "not a drop target" action stands, and `drop` never fires — the board looked click-to-place-only. Adding a handler would fix it and send a SignalR round trip on every pointer move of every drag, so the `preventDefault` (plus the `dataTransfer.setData` Firefox demands before it will start a drag at all, which a serialized `DragEventArgs` cannot do) lives in that one script instead. `@ondragstart` / `@ondrop` / `@ondragend` stay on the server; the JS knows nothing about the rules.
- **Cells that can't take the post-it shade red** — `PendingPlacement()` picks what the shading is answering for: the post-it under the cursor while a drag is in flight, otherwise the selected one. A lesson being moved is checked with itself excluded (`CanPlace`'s `ignoreTimeSlotId`), so the cell it came from doesn't read as occupied by it. Errors render inline in the exact cell that refused the drop, for a move as for a placement.
- The `×` remove button on a placed lesson **must keep its `z-index`**: `pi-main` / `pi-alt` are absolutely positioned and come later in the markup, so without it the lesson's own name paints over the button and swallows the click.
- `ClassBoardHours` uses `GetScheduleWindowPeriods`, so the board offers exactly the cells a drop is allowed into — the school day (12 rows, 07:30–18:30) unless the class set its own daily limit. It used to use `MaxHoursPerDay` instead, to avoid drawing the rows an afternoon class could reach only through the old wider window; with one day for everyone that gap is gone, and hiding legal cells would now just hide the 09:30 start the school actually needs.
- **Clicking an empty cell with no post-it selected blocks that hour** (it used to do nothing at all). A small form opens in the cell for an optional reason **and a Show/No-show choice** (`BlockedHourDisplay`, [FIXED_HOURS.md § 5.4](FIXED_HOURS.md#54-two-kinds-of-block-shown-and-hidden)) — both kinds block the hour, the choice only decides whether an exported timetable prints it, with the reason standing in for a lesson name. The dropdown's value is **sticky across cells** on purpose: marking a morning of meetings should not mean re-picking *Show* for every hour. *Block* writes it through `SchoolDataService.BlockTeacherHour` / `BlockClassPeriod`, both of which take the kind. **Which board you are on decides the owner** — teacher board blocks the teacher (a `TeacherRestriction`, in clock hours), class board blocks the class (a `ClassBlockedSlot`, in periods). Blocks are **catalog facts, not schedule annotations**: they survive "Fresh schedule" and regeneration, travel in an exported profile, and are HARD under *both* engines — see [FIXED_HOURS.md § 5](FIXED_HOURS.md#5-blocked-hours--the-inverse-of-a-pin).
- A blocked cell shows a grey `BLOCKED` tile with the reason **and which kind it is** (`BlockTileText`, e.g. *Consiliu · în orar*) and a `×` that lifts it — the kind decides what an export does with the hour, so it belongs where the block is, not only in the form that made it. The read-only overview's tooltip says the same. The `×` removes the **whole** restriction covering that hour (a multi-hour imported one goes as a unit), which its tooltip names first. A cell holding a lesson, or already blocked, does not offer the form. `ClassBoardHours` and `GetHourRange` are **widened by blocked hours**, so setting a daily limit after blocking can't strand a block off-grid with no `×` to reach it. The read-only overview marks blocked cells with the reason as a tooltip; the Classroom perspective marks none, a classroom being derived rather than an entity.
- The **Snapshots** panel saves/restores/deletes named checkpoints; **"Fresh schedule"** clears the live schedule but keeps snapshots — and keeps blocked hours too, which are not part of the schedule.
- **"Export Excel"** — the page's one export button — downloads the schedule on screen as the real workbook: `GET /api/schedule/export/unirea-xlsx` → `UnireaScheduleExporter.BuildWorkbook` → the ten styled worksheets as bytes, streamed without a temporary file. **CSV carries no styling at all**, so the centred cells, merges and grid borders exist only here. Like the CSV endpoint it takes `Settings ?? DataService.Settings` explicitly rather than through `RuntimeSchoolSettings` (that is what the settings-taking constructor is for), so a download can never be laid out against another page's statics.
- **The CSV download is unlisted, not removed.** Its button is gone from the page while its endpoint keeps answering and its `schedule.exportUnirea*` strings stay in the table, so putting it back is one `<a>`. What it downloads: `GET /api/schedule/export/unirea-csv` → `UnireaCsvExporter.BuildZip` → a zip of ten CSVs (five class days, then five teacher days). The endpoint reads the singleton `ScheduleStateService.Current` with `Settings ?? DataService.Settings` — the same settings the page renders by, so the export's clock hours and the grid's agree — and the live catalog's classes. **Blocked hours export as empty cells** (the workbook's `X` and `Blocat:` lines are deliberately dropped; see [EXCEL_IMPORT_EXPORT.md § 2.4](EXCEL_IMPORT_EXPORT.md#24-orar-unirea-as-csv--unireacsvexporter)). With no schedule the link goes flat and stops taking clicks (`a.button-primary.is-disabled`, an `<a>` taking no `disabled` attribute) and the endpoint answers `404`. Sheet/day names inside the files follow the **profile's export language**, not the UI language — which is why the button's tooltip does not name the files.
- The read-only master grid shows one row per teacher/class/classroom with sticky row headers; the hour range spans the school day (each class's window from the day's first hour), widened by the schedule's own hours, blocked hours and teacher restrictions. Days are hardcoded **Monday–Friday**.
- **Hour labels are ringing times, never bare hours**, and there is now exactly one label per row: every class shares the day's `StartingMinute`, so `AxisHourLabels` is a one-line call to `SchoolSettings.FormatClockHour`. It used to stack **two** times on the rows where a morning and an afternoon shift overlapped, and needed a `ShiftCovers` probe to work out which shift reached a given row; both are gone with the second shift.

## 9. Known gotchas

1. **Generation runs on the profile catalog** (§ 6.2) — the imported-and-edited data, not a workbook. An empty profile refuses to generate rather than falling back to sample data. The catalog reaches the engine as a **copy**, so a run never writes `ScheduledHours` into the graph the UI is bound to; hand generation `Data` directly and it would.
2. **Hand-placed lessons are HARD pins** — anything you dropped or dragged, so a regeneration keeps it where it is (and says so as a build error if a pin cannot be kept); what the last run generated is not pinned, so it is free to move. **Blocked hours** are honoured too, but differently: they are enforced in `TeacherRestrictionHelper` rather than as pins, so they also refuse a drop in the editor and survive a regeneration as catalog facts.
3. **No migrations** — schema changes require deleting `%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db`.
4. **Excel export path is hardcoded** in `ProiectOrarV2/Algorithm/ScheduleExportBatch.cs`.
5. **Process-wide static `RuntimeSchoolSettings`** + singleton services → not safe for concurrent users/tabs.
6. **`SlotState.Hour` is a period index**, converted to clock time through the *current* settings (§ 4).
7. **No confirmation prompts** on Clean state, Delete profile, Delete snapshot, or Remove teacher/class/subject (removals cascade and prune schedule slots).
8. `Index.razor`'s data-source line is misleading — `UsingExcel` resets to `false` on every profile load, so it always reports built-in sample data.
9. The grouping fields on assignments (`ParallelGroupId`, `SharedLessonGroupId`, `SynchronizedScheduleGroupId`, `DisplayAlias`) round-trip through the DB and bundle files but are only populated by Excel import. **`PreferredClassroom` is the exception** — the Teachers-page add row sets it too (§ 6.3).
10. `DataPathResolver` searches the current directory and `AppContext.BaseDirectory` and walks **upwards through parents** — a stray `Date_Reale.xlsx` higher in the tree can win.
11. **A Blazor `@on{event}:preventDefault` with no matching `@on{event}` handler is a no-op** — it sets a flag nothing reads, because the document listener is only registered for events that have a real handler. This is why the board's drag-and-drop needs `dragdrop.js` (§ 8); the same trap applies to any new drop zone.
12. **A download link needs the `download` attribute or it kills the circuit.** Blazor's client-side click interceptor bails out of an anchor only when it has one (`(!target || target === '_self') && hasAttribute('href') && !hasAttribute('download')`). Without it the click is `preventDefault`-ed and routed through the server's `RemoteNavigationManager`, which has no component for `/api/…`, so it forces a full page load over JS interop — the browser navigates away mid-call, the circuit is disposed, and the log fills with `TaskCanceledException: A task was canceled` from `RemoteNavigationManager` followed by `Unhandled exception in circuit`. The page is dead until it is reloaded, even though the file usually downloads. Both download links now carry it; the `Content-Disposition` filename still wins over the empty attribute, so timestamped names survive. Same family of trap as gotcha 11: Blazor's JS decides what your markup means.
13. **UI language and theme are per browser, not per profile** (a cookie, § 6.4) — they are not in the DB and not in a profile bundle. Engine-produced text stays English in both languages, and a new CSS rule with a hardcoded colour will not follow the theme switch.

## 10. Source-file map

| File / class | Responsibility |
|---|---|
| `Program.cs` | Hosting, SQLite path + `EnsureCreated`, singleton DI, `GET /api/profile/export`, `GET /api/schedule/export/unirea-xlsx`, `GET /api/schedule/export/unirea-csv` |
| `Data/Entities.cs` | Profile + catalog row types (JSON columns for lists) |
| `Data/SchoolMakerDbContext.cs` | DbSets, composite `(ProfileId, Id)` keys |
| `Data/SchemaUpgrade.cs` | Adds columns that appeared after a database was created, so an older `.db` keeps working (§ 2) |
| `Data/ProfileRepository.cs` | Row ↔ `GetData` mapping, profile CRUD, delete-and-reinsert saves, bundle export/import |
| `Data/ProfileRunState.cs` | The run-state blob: settings, schedule (`SlotState`), snapshots |
| `Data/ProfileBundle.cs` | Portable profile file format (v1), validation ladder, filename helper, `Counts()` for the summary line |
| `Data/ProfileBundleException.cs` | An unreadable bundle, as a translation key + args |
| `Services/UiPreferences.cs` | Scoped: the viewer's language/theme, `T(...)`, cookie write via interop |
| `Services/UiStrings.cs` | The whole UI text table, Romanian + English, and `UiLanguage` |
| `Services/DataSourceInfo.cs` | "Where the data came from", as a key + args instead of a sentence |
| `wwwroot/js/prefs.js` | The one interop call: write the preferences cookie, flip `<html data-theme>` |
| `wwwroot/js/dragdrop.js` | Browser-side half of the board's drag-and-drop: `dragover` preventDefault + `dataTransfer.setData`. No interop; the rules stay on the server |
| `Services/SchoolDataService.cs` | Active profile hub: catalog mutations, data sources, snapshots, persistence |
| `Services/ScheduleGenerationService.cs` | Web bridge to the engine: settings statics, pins, generate, export |
| `Services/ScheduleGenerationResult.cs` | Generation result DTO + `ScheduleSlotRow` |
| `Services/ScheduleStateService.cs` | Shared viewed/edited schedule; `CanPlace` / `Place` / `MoveSlot` / `RemoveSlot` |
| `Pages/*.razor` | See § 7 |
| `Shared/MainLayout.razor` | Profile switcher, page zoom, top nav, the corner language/theme toggles |
| `Shared/LocalizedComponentBase.cs` | Base for every component with translated text: injects `Prefs`, repaints on `Changed` |
| `wwwroot/css/site.css` | The app's entire styling (hand-written, no frameworks, no JS), including the `.page.wide` full-window layout the timetable uses |

## See also

- [SCHEDULEMAKER_CONTEXT.md](SCHEDULEMAKER_CONTEXT.md) — complete project context
- [ORTOOLS_ALGORITHM.md](ORTOOLS_ALGORITHM.md) — the engine, and how candidates are graded and selected
- [FIXED_HOURS.md](FIXED_HOURS.md) — OrarFix pins and manual HARD pins
- [EXCEL_IMPORT_EXPORT.md](EXCEL_IMPORT_EXPORT.md) — workbook input format and export formats
