# ScheduleMaker.Web — Blazor Web App

> **Purpose**: Everything about the web front end — hosting, the SQLite profile store, run state & snapshots, portable profile files, the services that bridge to the scheduling engine, and the drag-and-drop schedule editor. For the engine itself see [SCHEDULING_ALGORITHMS.md](SCHEDULING_ALGORITHMS.md).

---

## 1. What it is

`ScheduleMaker.Web` is a **Blazor Server** app (classic `AddServerSideBlazor` model, .NET 8) that wraps the `ProiectOrarV2` scheduling engine in a browser UI. It is deliberately a **local, single-user tool**:

- All services are **singletons** — one active profile, one schedule, one edit board shared by every browser tab. This matches the engine, which keeps its selections in the process-wide static `RuntimeSchoolSettings`.
- No auth, no HTTPS redirection. **One 20-line JS file** (`wwwroot/js/prefs.js`) and one interop call, used solely to write the UI-preferences cookie and flip `<html data-theme>`; everything else, including the file download, is plain HTML (a `<a>` to a minimal-API endpoint).
- The only bridge to the engine is a `ProjectReference` to `ProiectOrarV2.csproj`; the web app consumes `ProiectOrarV2.Algorithm.*` types directly (no DTO layer) and even stores them as JSON inside the DB.

## 2. Hosting & persistence (`Program.cs`)

- **SQLite + EF Core 8**, registered via `AddDbContextFactory<SchoolMakerDbContext>` (a factory, because the consumers are singletons).
- **DB file: `%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db`** — the path is computed in code; there is **no connection string in `appsettings.json`**. Placed outside the repo/output folder on purpose so it survives rebuilds.
- Schema comes from **`EnsureCreated()` — there are no EF migrations**. Any entity change requires deleting the `.db` file (or introducing migrations first).
- Middleware is minimal: static files → routing → one minimal-API endpoint (`GET /api/profile/export`) → `MapBlazorHub()` → `MapFallbackToPage("/_Host")`.
- `_Host.cshtml` reads the UI-preferences cookie and passes language/theme into the root component, so the page is rendered in the right language from the first byte (§ 6.4).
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

- `Settings` (a serialized `SchoolSettings`, including the shift start times the Shift hours page edits), plus the last Generate-page selections (`SettingsProfile`, `Algorithm`, `ExcelFormat`). Because the bundle carries the run state, **edited settings travel in an exported profile file** with no extra mapping.
- `ImportWarnings` — what the Excel import that filled this profile complained about (`GetData.ImportWarnings`, the class-vs-teacher hour mismatches). Stored here because **generation reads the catalog, never the workbook**, so this is the only place those warnings survive; `CloneDataForGeneration` copies them back onto the graph it hands the run, and the Generate page renders them.
- The active schedule: `ScheduleLabel`, `ScheduleCreatedAt`, `ScheduleScore`, `ScheduleIsValid`, `ScheduleErrors`, and `Slots`.
- `Snapshots` — named checkpoints (`ScheduleSnapshot`), each a deep clone of the schedule state. Restoring overwrites the live run state; snapshots survive "Fresh schedule".

**The schedule is not a table.** Each `SlotState` stores ids only: `ClassId`, `ClassSubjectId`, `Day`, `Hour`, `Classroom`.

> ⚠️ **`SlotState.Hour` is a class-local period index (0-based), not a clock hour.** The clock hour is always derived via `SchoolSettings.GetClockHour(class, period)` = shift starting hour + period. If the profile's shift start hours change after a schedule is saved, the same slots render at different clock times.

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

- **Every edit writes straight through** — each mutator (`AddTeacher`, `AddClass`, `AddSubject`, `AddAssignment`, `Remove*`…) sorts and persists immediately. There is no Save button.
- Removals cascade through assignments and then call `PruneScheduleForData()`, dropping orphaned schedule slots.
- Data sources: `ImportFromProject()` (resolves `Date_Reale.xlsx`, forces `UnireaSettings`, resets the schedule; falls back to the built-in sample data), `ImportFromExcelAsync` (spools the upload to a temp file because `GetData` only reads paths; 20 MB cap), `Clean()` (empty catalog). Each records the import's warnings on the run state (§ 4) and, apart from the project workbook, leaves the hour settings at their defaults.
- **`CloneDataForGeneration()` is what generation consumes** — a fresh `LoadProfile` of the active profile, sorted, with the stored import warnings put back on it. It must be a copy: the legacy engine writes `ClassSubject.ScheduledHours` into the graph it is handed, and `Data` is the graph every editor page is bound to. Reloading from SQLite is safe precisely because every edit writes through immediately.
- Ordering: `ClassNameComparer` sorts class names naturally (`9A` before `10A`) by splitting leading digits from the section.
- **Hour settings**: `CloneSettings()` hands a page a detached copy to bind to (the `Settings` property returns the live object every grid reads — never edit that in place); `PresetSettings(profile)` loads a preset *without* saving it, so a preset button is only a suggestion; `SaveSettings(settings, basedOn)` writes it to the run state and records which preset it came from.

### 6.2 `ScheduleGenerationService` — bridge to the engine

`Generate(data, settings, profile, algorithm, excelFormat, exportToExcel)` mirrors the console flow: set the static `RuntimeSchoolSettings` → run the engine on the caller's catalog via `ScheduleGenerator.GenerateBestSchedules(ScheduleExportCount, ScheduleCandidatePoolSize)` (defaults 10 / 15) → optionally export.

> **Both inputs are the active profile's own, passed in by the page** — `settings` from `CloneSettings()`, `data` from `CloneDataForGeneration()`. Neither is reloaded from a preset or a workbook inside the service. `settings` used to be `SettingsSelector.Load(profile)`, which silently threw away edited shift hours; `data` used to be a fresh `GetData(settings.DataExcelPath)`, which silently threw away the whole edited catalog — under `DefaultSettings`' null path it scheduled **the hardcoded sample dataset** instead. The `profile` argument is now only the label/`RuntimeSchoolSettings.CurrentProfile`. Choosing a preset in the Generate dropdown *applies and saves* it (`OnProfileSelected`); since it no longer decides the data, it only moves the hours.

> **An empty catalog stops the run**: no classes or no assignments returns `Succeeded = false` carrying the `gen.error.noData` key, instead of quietly scheduling data the user never loaded. `settings.DataExcelPath` is now read by nothing in the web app (the console still uses it); `OrarFixExcelPath` is still a workbook and still read here.

- The result reports what it actually ran on — `SourceClassCount` / `SourceTeacherCount` / `SourceAssignmentCount`, rendered as `generate.dataFromProfile`.
- Fixed hours: reads `OrarFix` pins via `FixedScheduleReader`, and converts everything hand-placed in the schedule editor into **HARD `FixedAssignment` pins matched by class/subject/teacher *name*** (not id). Name matching predates the catalog switch — the two graphs now share ids — but it still covers a schedule saved before its assignments were rebuilt. See [FIXED_HOURS.md](FIXED_HOURS.md).
- **Manual pins are HARD only under the Google (OR-Tools) algorithm** — the Legacy engine ignores them, and the result carries an explicit warning saying so.
- Excel export goes through `ScheduleExportBatch`, which writes to a **hardcoded root**: `C:\Users\IulianMohonea\PersonalStuff\Generated Schedules\{timestamp}_{profileName}\Schedule_NN.xlsx`. Export exceptions are caught into `result.ExportError`.
- Runs on `Task.Run` from the Generate page. Because it mutates process-wide statics, **two concurrent generations would race**.

### 6.3 `ScheduleStateService` — the shared viewed/edited schedule

Mirrors `SchoolDataService.ActiveSchedule` on profile change; `Set(...)` persists through `PersistSchedule`. For the editor:

- `EnsureEditable(settings, required, newScheduleLabel)` creates an empty `Schedule` when none exists; **the caller supplies the label** (the Schedule page passes the translated `schedule.manualLabel`) because it is stored with the schedule and later shown verbatim.
- `CanPlace(cs, day, clockHour, settings)` — non-mutating check: shift window, teacher double-booking, class double-booking. **It does not check teacher unavailability/restrictions** — those are only honoured by the solver.
- `Place` re-checks and persists; `RemoveSlot` removes by id.
- On failure both return **`Error` as a `UiStrings` key**, not a sentence (`place.err.*`) — see § 6.4.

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
| `ScheduleStateService.CanPlace` / `Place` | `Error` = a `place.err.*` key | `Prefs.TOrSelf(error)` |
| `ScheduleGenerationService` warnings and conflicts | `gen.warn.*` / `gen.error.*` key mixed with engine English | `Prefs.TOrSelf(warning)` |
| `ProfileBundle.ReadAsync` | `ProfileBundleException(TextKey, Args)` | `Prefs.T(ex.TextKey, ex.Args)` |

`Prefs.TOrSelf(s)` translates `s` when it is a known key and returns it unchanged otherwise — the bridge for lists that mix web-authored keys with engine text.

> **Text from the scheduling engine is not translated.** Generation conflicts and `FixedScheduleReader` warnings come from the shared `ProiectOrarV2` project and stay in English in both languages; only web-authored messages carry a key. The conflict list mixes the two — the web's own `gen.error.*` entries sit among engine sentences — so it renders through `TOrSelf`, not `T`.

**Theming.** `wwwroot/css/site.css` defines the whole palette as custom properties on `:root` and redefines every one of them under `[data-theme="dark"]`. A new rule must use a token — **a hardcoded hex survives the theme switch unchanged**. Lesson tiles are the exception: their background is an inline style from `ScheduleView`'s subject palette, which has a light and a dark set of the same eight hues (`LightSubjectPalette` / `DarkSubjectPalette`, indexed by `subjectId % 8`), with the ink supplied by the `--ink-on-lesson` token.

**Adding UI text**: add one entry to `UiStrings.Table` with both languages, then `@Prefs.T("your.key")` — and make the component `@inherits LocalizedComponentBase`, or its text will not follow the language switch. Never put a literal sentence in a `.razor` file.

## 7. Pages & user workflow

| Route | Page | Purpose |
|---|---|---|
| `/` | `Index.razor` | Menu: data-source line + cards to Data Management and Generate |
| `/profiles` | `Profiles.razor` | Profile CRUD: create-and-switch, switch, duplicate, rename, delete (no confirm) |
| `/data` | `DataManagement.razor` | Counts summary; import from project workbook / upload Excel / clean state; **export & import profile files** |
| `/teachers` | `Teachers.razor` | Add/remove teachers; the **only place assignments are created** (inline per-teacher add row) |
| `/classes` | `Classes.razor` | Add/remove classes (name, track, shift, max hours/day); assignment lists are read-only here |
| `/subjects` | `Subjects.razor` | Add/remove subjects (max hours/day, min consecutive, prefer-distributed) |
| `/hours` | `ShiftHours.razor` | The profile's shift start times, to the minute, **typed straight into a plain text box on a 24-hour clock** (`HH:mm`; `8`, `730`, `7.30` are accepted and tidied on blur — never a native `type="time"` picker, which imposes the browser locale's AM/PM); preset buttons (**Unirea first**) fill the form as a suggestion, the user edits and saves |
| `/generate` | `Generate.razor` | Pick settings profile / algorithm / Excel format, run generation on `Task.Run`, show results (summary grid, conflicts, warnings, flat best-schedule table); selections are remembered per profile |
| `/schedule` | `ScheduleView.razor` | Timetable grids by Teacher / Class / Classroom, grid zoom, snapshots, and the drag-and-drop edit boards (per teacher **and** per class) |

The data pages share a sub-nav (`Shared/DataSubNav.razor`); `Shared/MainLayout.razor` carries the profile switcher, page zoom, and top nav, re-rendering on `ActiveProfileChanged`.

> The **Data Management** tab is a plain `<a>` with a hand-computed `active` class, not a `NavLink`: its section is several *flat* routes (`data`, `teachers`, `classes`, `subjects`, `hours` — listed in `DataSectionRoutes`), and a `NavLink href="data"` matches only the first, so the tab went dark the moment you opened Teachers/Classes/Subjects. Adding a page to the sub-nav means adding its route there too. `MainLayout` subscribes to `LocationChanged` because no `NavLink` is watching the URL on that tab's behalf. Its top-right corner (`.corner-prefs`) holds the two per-viewer toggles — **language (🌐 Română / English) and theme (☀️ Luminos / 🌙 Întunecat)**, each a single pill showing the setting in force with the action in its tooltip (§ 6.4).

## 8. The schedule editor (`ScheduleView.razor`)

There are **two edit boards — one per teacher, one per class** — and three ways into them: the "Edit teacher (drag & drop)" / "Edit class (drag & drop)" dropdown, or **clicking a name in the first column of the overview grid** (`OpenBoard`), which is the same click for either perspective. `BackToOverview` (and the dropdown's "— overview —" option) leaves. Only one board is open at a time; the Classroom perspective stays read-only, because a classroom is derived (`GetClassroom`), not assigned.

A board is a **palette of post-its** plus a drop grid:

| | Teacher board | Class board |
|---|---|---|
| Palette | one post-it per `ClassSubject` of that teacher | one per `ClassSubject` of that class |
| Post-it top line (`pi-main`) | class name | subject |
| Post-it bottom line (`pi-alt`) | subject | **teacher who takes it** |
| Grid rows | the *global* hour range (`GetHourRange`) — a teacher can hold both a morning and an afternoon class | that class's own day: shift start + `MaxHoursPerDay`, widened by already-placed slots (`ClassBoardHours`) |

- `pi-main` / `pi-alt` are **layout roles, not fields** — which value goes where depends on the board. The `.for-class` modifier widens the tile, since subject and teacher names are longer than a class code.
- Post-its show remaining hours (`NumberOfHoursPerWeek − PlacedHours`) and are disabled when exhausted; colour comes from an 8-colour palette indexed by `subjectId % 8` (a light and a dark set, § 6.4) so a subject keeps its colour.
- Two gestures both funnel into one `Place(...)`, which resolves the dragged/selected post-it through `BoardClassSubjects()` — whichever board is open. Placement itself is unchanged: `ScheduleState.CanPlace` / `Place` is still the single authority, so both boards enforce the same three rules.
- While a post-it is selected, **cells that can't take it shade red**; errors render inline in the exact cell. Placed lessons get a `×` remove button.
- `ClassBoardHours` deliberately uses `MaxHoursPerDay`, **not** `GetScheduleWindowPeriods` — the latter stretches an afternoon class to the end of the shared room timeline and would draw rows nobody teaches in. Placement into those extra periods is still legal; the grid just doesn't offer them.
- The **Snapshots** panel saves/restores/deletes named checkpoints; **"Fresh schedule"** clears the live schedule but keeps snapshots.
- The read-only master grid shows one row per teacher/class/classroom with sticky row headers; hour range derives from each class's shift start + `MaxHoursPerDay`, widened by the schedule's own hours. Days are hardcoded **Monday–Friday**.
- **Hour labels are ringing times, never bare hours.** The class board uses `FormatClassClockHour` (one class, one shift, so the minute is unambiguous). The master grid and the teacher board share an axis that carries both shifts, so they go through `AxisHourLabels`: one time when the shifts agree on the minute, otherwise the minute of whichever shift actually reaches that hour (`ShiftCovers` — its classes' `MaxHoursPerDay` day, widened by placed slots), and **both times stacked** on the rows where the two shifts overlap. `SchoolSettings.FormatAxisHour`'s bare-hour fallback is therefore only reachable from the Excel exporter.

## 9. Known gotchas

1. **Generation runs on the profile catalog** (§ 6.2) — the imported-and-edited data, not a workbook. An empty profile refuses to generate rather than falling back to sample data. The catalog reaches the engine as a **copy**, so a run never writes `ScheduledHours` into the graph the UI is bound to; hand generation `Data` directly and it would.
2. **Manual placements are HARD only under OR-Tools**; Legacy drops them (with a warning).
3. **No migrations** — schema changes require deleting `%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db`.
4. **Excel export path is hardcoded** in `ProiectOrarV2/Algorithm/ScheduleExportBatch.cs`.
5. **Process-wide static `RuntimeSchoolSettings`** + singleton services → not safe for concurrent users/tabs.
6. **`SlotState.Hour` is a period index**, converted to clock time through the *current* settings (§ 4).
7. **No confirmation prompts** on Clean state, Delete profile, Delete snapshot, or Remove teacher/class/subject (removals cascade and prune schedule slots).
8. `Index.razor`'s data-source line is misleading — `UsingExcel` resets to `false` on every profile load, so it always reports built-in sample data.
9. The grouping fields on assignments (`ParallelGroupId`, `SharedLessonGroupId`, `SynchronizedScheduleGroupId`, `DisplayAlias`, `PreferredClassroom`) round-trip through the DB and bundle files but are only populated by Excel import.
10. `DataPathResolver` searches the current directory and `AppContext.BaseDirectory` and walks **upwards through parents** — a stray `Date_Reale.xlsx` higher in the tree can win.
11. **UI language and theme are per browser, not per profile** (a cookie, § 6.4) — they are not in the DB and not in a profile bundle. Engine-produced text stays English in both languages, and a new CSS rule with a hardcoded colour will not follow the theme switch.

## 10. Source-file map

| File / class | Responsibility |
|---|---|
| `Program.cs` | Hosting, SQLite path + `EnsureCreated`, singleton DI, `GET /api/profile/export` |
| `Data/Entities.cs` | Profile + catalog row types (JSON columns for lists) |
| `Data/SchoolMakerDbContext.cs` | DbSets, composite `(ProfileId, Id)` keys |
| `Data/ProfileRepository.cs` | Row ↔ `GetData` mapping, profile CRUD, delete-and-reinsert saves, bundle export/import |
| `Data/ProfileRunState.cs` | The run-state blob: settings, schedule (`SlotState`), snapshots |
| `Data/ProfileBundle.cs` | Portable profile file format (v1), validation ladder, filename helper, `Counts()` for the summary line |
| `Data/ProfileBundleException.cs` | An unreadable bundle, as a translation key + args |
| `Services/UiPreferences.cs` | Scoped: the viewer's language/theme, `T(...)`, cookie write via interop |
| `Services/UiStrings.cs` | The whole UI text table, Romanian + English, and `UiLanguage` |
| `Services/DataSourceInfo.cs` | "Where the data came from", as a key + args instead of a sentence |
| `wwwroot/js/prefs.js` | The app's only JS: write the preferences cookie, flip `<html data-theme>` |
| `Services/SchoolDataService.cs` | Active profile hub: catalog mutations, data sources, snapshots, persistence |
| `Services/ScheduleGenerationService.cs` | Web bridge to the engine: settings statics, pins, generate, export |
| `Services/ScheduleGenerationResult.cs` | Generation result DTO + `ScheduleSlotRow` |
| `Services/ScheduleStateService.cs` | Shared viewed/edited schedule; `CanPlace` / `Place` / `RemoveSlot` |
| `Pages/*.razor` | See § 7 |
| `Shared/MainLayout.razor` | Profile switcher, page zoom, top nav, the corner language/theme toggles |
| `Shared/LocalizedComponentBase.cs` | Base for every component with translated text: injects `Prefs`, repaints on `Changed` |
| `wwwroot/css/site.css` | The app's entire styling (hand-written, no frameworks, no JS) |

## See also

- [SCHEDULEMAKER_CONTEXT.md](SCHEDULEMAKER_CONTEXT.md) — complete project context
- [SCHEDULING_ALGORITHMS.md](SCHEDULING_ALGORITHMS.md) — the two engines and how candidates are graded/selected
- [FIXED_HOURS.md](FIXED_HOURS.md) — OrarFix pins and manual HARD pins
- [EXCEL_IMPORT_EXPORT.md](EXCEL_IMPORT_EXPORT.md) — workbook input format and export formats
