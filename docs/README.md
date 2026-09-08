# ScheduleMaker Documentation

> **For LLMs:** open **[CODE_MAP.md](CODE_MAP.md)** first. It routes every task to the two or three
> files that matter, so you never have to read the tree. The documents below are the *why*; open only
> the section a route points at.

## Documents

| Document | Covers | Open when |
|---|---|---|
| [CODE_MAP.md](CODE_MAP.md) | Every source file in one line — role, public surface, anchors to grep; task → files routes; call chains; test coverage table; dead code to skip. | **First, for any code change.** |
| [SCHEDULEMAKER_CONTEXT.md](SCHEDULEMAKER_CONTEXT.md) | Product and domain model (§ 2: entities, the one 07:30–18:30 period axis with **the morning and afternoon shift windows on it**, nullable daily limits, grouping labels, `GetConflicts`, classrooms as booked resources); architecture and global statics (§ 3); data input (§ 4); generation overview (§ 5); settings (§ 6); console modes (§ 7); localization (§ 10); testing (§ 11); known issues and dead code (§ 12); Romanian glossary (§ 13). | You need domain vocabulary, the period-vs-clock rule, or the known-issues list. |
| [ORTOOLS_ALGORITHM.md](ORTOOLS_ALGORITHM.md) | **The one engine.** Shared building blocks (§ 1 — blocks, **the shift windows and the pins that widen them**, the exact daily-load plan, the pre-flight `ScheduleFeasibilityChecker`); the pipeline, time budget and what each failure status means (§ 2); the CP-SAT model (§ 3 — variables, occupancy units, constraints in build order, objective); grading and selection (§ 4 — the hard-subject penalty is dead for imported data); **the model ⇄ validator correspondence table and the two deliberate differences (§ 5)**; what the deleted legacy engine took with it and where its useful parts went (§ 7). | Before touching the engine, the grader or the pre-flight checks. |
| [FIXED_HOURS.md](FIXED_HOURS.md) | Pins (§ 1–4): OrarFix workbook layout, template writer, warn-and-skip reader, and the web editor's board — **every lesson left on it is a HARD pin**, so a run refills only the hours deleted from it; `TimeSlot.HardPinned` (the board tile's pushpin) marks the promises — an unplaceable one is a build error, an unplaceable unpinned one is released with a warning — and it survives the run that honours it. Blocked hours (§ 5): teacher blocks in clock hours vs class blocks in periods, one enforcement point shared by the solver, the validator and the editor, **not counted as holes**, `Show`/`NoShow` printing, and a pushpin that only guards the `×`. | Pins, blocked hours, or anything the solver must not move. |
| [EXCEL_IMPORT_EXPORT.md](EXCEL_IMPORT_EXPORT.md) | The `Date_Reale.xlsx` schema and every derivation rule (§ 1), and **the catalog written back out in that same schema** for a round trip through Excel — what survives it and what stays in the profile (§ 1.4); the legacy 3-part export, the "Orar Unirea" layout as workbook and as CSV, batch folders and the hardcoded output root, EPPlus licensing (§ 2–3). | The input workbook, its export from the Data page, or any exported cell. |
| [WEB_APP.md](WEB_APP.md) | Hosting and SQLite without migrations (§ 2); profiles, run state and snapshots (§ 3–4); portable profile files (§ 5); services (§ 6 — the data hub, the generation bridge, the editor state, language/theme/view preset); pages and tab order (§ 7); the drag-and-drop editor (§ 8); gotchas (§ 9). | Anything under `ScheduleMaker.Web`. |

## Testing

`dotnet test ScheduleMaker.Tests/ScheduleMaker.Tests.csproj` (~10 s). Covers the import, the settings
timelines, `Schedule.GetConflicts`, the pre-flight `ScheduleFeasibilityChecker`, the OrarFix pin
reader, both exporters' cell text, and the web app's store, services and editor rules. **No test runs an engine**, and new tests must not either
(scope note in `ScheduleMaker.Tests/TestSetup.cs`). The console's `--verify-*generation` modes are
operator-only — never run them. Coverage table: [CODE_MAP.md § 5](CODE_MAP.md#5-schedulemakertests--xunit-sequential-no-engine-ever-runs); rationale: [SCHEDULEMAKER_CONTEXT.md § 11](SCHEDULEMAKER_CONTEXT.md#11-testing).

## See Also

- [../CLAUDE.md](../CLAUDE.md) — the standing rules for agents working in this repo
- [../README.md](../README.md) — repository overview and quick start
