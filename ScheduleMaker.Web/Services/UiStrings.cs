using System.Globalization;

namespace ScheduleMaker.Web.Services
{
    /// <summary>The UI languages the app ships with. Romanian is the default — this is a Romanian school.</summary>
    public enum UiLanguage
    {
        Romanian,
        English,
    }

    /// <summary>
    /// Every piece of UI chrome, in both languages, as one table. A hand-written dictionary rather
    /// than .resx satellite assemblies keeps the app in the style of the rest of the front end (no
    /// frameworks, one file to review) and lets a key be added without touching the build.
    /// </summary>
    /// <remarks>
    /// Text produced by the scheduling engine (generation conflicts, OrarFix reader warnings) is
    /// <b>not</b> translated — it stays in English, because it comes from the shared console project.
    /// Web-authored messages that travel through the engine's result objects are passed as keys and
    /// resolved by <see cref="UiPreferences.TOrSelf"/> at render time.
    /// </remarks>
    public static class UiStrings
    {
        public static CultureInfo CultureFor(UiLanguage language) =>
            language == UiLanguage.English
                ? CultureInfo.GetCultureInfo("en-GB")
                : CultureInfo.GetCultureInfo("ro-RO");

        /// <summary>The two-letter tag written to the <c>&lt;html lang&gt;</c> attribute.</summary>
        public static string TagFor(UiLanguage language) => language == UiLanguage.English ? "en" : "ro";

        public static UiLanguage ParseLanguage(string? tag) =>
            string.Equals(tag, "en", StringComparison.OrdinalIgnoreCase)
                ? UiLanguage.English
                : UiLanguage.Romanian;

        /// <summary>True when <paramref name="key"/> is a known translation key.</summary>
        public static bool Has(string? key) => key is not null && Table.ContainsKey(key);

        /// <summary>
        /// The translation for <paramref name="key"/>. An unknown key comes back unchanged so a typo
        /// shows up in the page instead of silently rendering an empty label.
        /// </summary>
        public static string Get(string key, UiLanguage language)
        {
            if (!Table.TryGetValue(key, out var pair))
            {
                return key;
            }

            return language == UiLanguage.English ? pair.En : pair.Ro;
        }

        private static readonly Dictionary<string, (string Ro, string En)> Table = new(StringComparer.Ordinal)
        {
            // ---- App shell ----
            ["app.title"] = ("Generator de Orar Școlar", "School Schedule Maker"),
            ["app.notFound"] = ("Ne pare rău, nu există nimic la această adresă.", "Sorry, there's nothing at this address."),

            // ---- Header tools ----
            ["header.profile"] = ("Profil", "Profile"),
            ["header.activeDataset"] = ("Setul de date activ", "Active dataset"),
            ["header.manage"] = ("Gestionare", "Manage"),
            ["header.manageProfiles"] = ("Gestionează profilurile", "Manage profiles"),
            ["header.pageZoom"] = ("Zoom pagină", "Page zoom"),
            // The corner toggles show the choice currently in force; their tooltip says what a click
            // does. A language is named in its own tongue, so those two labels do not translate.
            ["header.languageRo"] = ("Română", "Română"),
            ["header.languageEn"] = ("English", "English"),
            ["header.switchToRomanian"] = ("Schimbă limba în română", "Switch the language to Romanian"),
            ["header.switchToEnglish"] = ("Schimbă limba în engleză", "Switch the language to English"),
            ["header.themeDark"] = ("Întunecat", "Dark"),
            ["header.themeLight"] = ("Luminos", "Light"),
            ["header.themeToDark"] = ("Comută pe tema întunecată", "Switch to the dark theme"),
            ["header.themeToLight"] = ("Comută pe tema luminoasă", "Switch to the light theme"),
            // Both presets show the same board — all five days and the whole 07:30–18:30 day. The
            // Focșani one just draws it small enough to fit a 2560×1440 screen in one piece.
            ["header.viewFocsani"] = ("Vizualizare: Focșani", "View: Focșani"),
            ["header.viewStandard"] = ("Vizualizare: Standard", "View: Standard"),
            ["header.viewToFocsani"] = (
                "Vizualizarea Focșani: bilețele mai mici și rânduri pe toată înălțimea, ca toate cele cinci zile și toate orele 07:30–18:30 să încapă pe un ecran de 2560×1440",
                "Focșani view: smaller post-its and full-height rows, so all five days and every 07:30–18:30 hour fit a 2560×1440 screen"),
            ["header.viewToStandard"] = (
                "Vizualizarea standard: bilețele 96×68 și rânduri de cel mult 56px",
                "Standard view: 96×68 post-its and rows of at most 56px"),

            // ---- Navigation ----
            ["nav.menu"] = ("Meniu", "Menu"),
            ["nav.data"] = ("Gestionare date", "Data Management"),
            ["nav.generate"] = ("Generare", "Generate"),
            ["nav.schedule"] = ("Orar", "Schedule"),
            ["nav.profiles"] = ("Profiluri", "Profiles"),
            ["nav.overview"] = ("Import / Sumar", "Import / Overview"),
            ["nav.teachers"] = ("Profesori", "Teachers"),
            ["nav.classes"] = ("Clase", "Classes"),
            ["nav.subjects"] = ("Materii", "Subjects"),

            // ---- Shared labels & buttons ----
            ["common.add"] = ("Adaugă", "Add"),
            ["common.remove"] = ("Șterge", "Remove"),
            ["common.delete"] = ("Șterge", "Delete"),
            ["common.save"] = ("Salvează", "Save"),
            ["common.cancel"] = ("Anulează", "Cancel"),
            ["common.reset"] = ("Resetare", "Reset"),
            ["common.collapse"] = ("Restrânge", "Collapse"),
            ["common.expand"] = ("Extinde", "Expand"),
            ["common.zoomIn"] = ("Mărește", "Zoom in"),
            ["common.zoomOut"] = ("Micșorează", "Zoom out"),
            ["common.gridZoom"] = ("Zoom grilă", "Grid zoom"),
            ["common.yes"] = ("da", "yes"),
            ["common.no"] = ("nu", "no"),

            ["label.name"] = ("Nume", "Name"),
            // The school's own identifier for a teacher (Teacher.ExternalId) as a column head.
            // Spelled the same in both languages, which is why it is not in the ro/en differ-check
            // theories.
            ["label.id"] = ("Id", "Id"),
            ["label.teacher"] = ("Profesor", "Teacher"),
            ["label.teachers"] = ("Profesori", "Teachers"),
            ["label.class"] = ("Clasă", "Class"),
            ["label.classes"] = ("Clase", "Classes"),
            ["label.subject"] = ("Materie", "Subject"),
            ["label.subjects"] = ("Materii", "Subjects"),
            ["label.assignments"] = ("Repartizări", "Assignments"),
            ["label.hoursPerWeek"] = ("Ore/săpt.", "Hours/week"),
            ["label.maxHoursPerDay"] = ("Max ore/zi", "Max hours/day"),
            ["label.maxHoursPerDayOptional"] = ("Max ore/zi (opțional)", "Max hours/day (optional)"),
            ["label.noLimit"] = ("fără limită", "no limit"),
            ["label.minConsecutive"] = ("Min. consecutive", "Min consecutive"),
            ["label.shift"] = ("Tură", "Shift"),
            ["label.day"] = ("Zi", "Day"),
            ["label.period"] = ("Nr. oră", "Period"),
            ["label.time"] = ("Interval", "Time"),
            ["label.room"] = ("Sala", "Room"),
            ["label.roomOptional"] = ("Sala (opțional)", "Room (optional)"),
            ["label.externalIdOptional"] = ("ID extern (opțional)", "External ID (optional)"),
            ["label.roomPlaceholder"] = ("ex. 14 sau 14, 16", "e.g. 14 or 14, 16"),
            ["label.noRoom"] = ("fără sală", "no room"),

            ["shift.morning"] = ("Dimineață", "Morning"),
            ["shift.afternoon"] = ("După-amiază", "Afternoon"),
            ["shift.morningShort"] = ("dimineață", "morning"),
            ["shift.afternoonShort"] = ("după-amiază", "afternoon"),

            // ---- Days of the week (the schedule week is Monday–Friday) ----
            ["day.Monday"] = ("Luni", "Monday"),
            ["day.Tuesday"] = ("Marți", "Tuesday"),
            ["day.Wednesday"] = ("Miercuri", "Wednesday"),
            ["day.Thursday"] = ("Joi", "Thursday"),
            ["day.Friday"] = ("Vineri", "Friday"),
            ["day.Saturday"] = ("Sâmbătă", "Saturday"),
            ["day.Sunday"] = ("Duminică", "Sunday"),

            // ---- Menu (Index) ----
            ["index.dataSourceLabel"] = ("Sursa datelor:", "Data source:"),
            ["index.dataSourceSample"] = (
                "Sursa datelor: date-exemplu incluse (fișierul nu a fost găsit).",
                "Data source: built-in sample data (workbook not found)."),
            ["index.card.dataDesc"] = (
                "Importă date, editează profesori / clase / materii sau schimbă fișiere de profil",
                "Import data, edit teachers / classes / subjects, or exchange profile files"),
            ["index.card.generateTitle"] = ("Generează orarul", "Generate schedule"),
            ["index.card.generateDesc"] = (
                "Rulează motorul de planificare și exportă",
                "Run the scheduling engine and export"),

            // ---- Data Management ----
            ["data.importWarnings"] = (
                "Importul care a umplut acest profil a semnalat {0} problemă(e) în fișier. Descriu " +
                "fișierul importat, nu datele de acum — modificările făcute între timp nu apar aici:",
                "The import that filled this profile flagged {0} problem(s) in the file. These " +
                "describe the imported workbook, not the data as it stands — edits made since are " +
                "not reflected here:"),
            ["data.currentSource"] = ("Sursa curentă: {0}", "Current source: {0}"),
            ["data.importReset"] = ("Import", "Import"),
            ["data.excelFile"] = ("Fișier Excel (.xlsx)", "Excel workbook (.xlsx)"),
            ["data.import"] = ("Importă", "Import"),
            ["data.importing"] = ("Se importă…", "Importing…"),
            ["data.loadedFromFile"] = (
                "S-au încărcat {0} profesori, {1} clase și {2} materii din {3}.",
                "Loaded {0} teachers, {1} classes, {2} subjects from {3}."),
            ["data.loadedIntoNewProfile"] = (
                "S-au încărcat {0} profesori, {1} clase și {2} materii din {3} în profilul nou " +
                "'{4}'. Profilul de dinainte a rămas salvat neatins — comută pe el ca să revii.",
                "Loaded {0} teachers, {1} classes, {2} subjects from {3} into the new profile " +
                "'{4}'. The profile you were on is left saved untouched — switch back to it to return."),
            ["data.importKeepsProfiles"] = (
                "Importul nu suprascrie nimic: fișierul intră într-un profil nou, numit după el, iar " +
                "profilul curent rămâne salvat. Doar un profil gol este completat pe loc.",
                "An import overwrites nothing: the workbook goes into a new profile named after it " +
                "and the current profile stays saved. Only an empty profile is filled in place."),
            ["data.importFailed"] = ("Importul a eșuat: {0}", "Import failed: {0}"),

            ["data.excelExport.title"] = ("Exportă datele în Excel", "Export the data to Excel"),
            ["data.excelExport.desc"] = (
                "Scrie profesorii, clasele, materiile și repartizările profilului activ — așa cum " +
                "sunt acum, cu tot ce ai modificat aici — într-un fișier Excel cu exact structura pe " +
                "care o citește importul (foile 'Clase - rezumat' și 'Profesori - rezumat'). " +
                "Editează-l în Excel și importă-l înapoi. Un profil gol dă un șablon doar cu antete.",
                "Writes the active profile's teachers, classes, subjects and assignments — as they " +
                "stand now, with every edit made here — to an Excel workbook in exactly the layout " +
                "the import reads (the 'Clase - rezumat' and 'Profesori - rezumat' sheets). Edit it " +
                "in Excel and import it back. An empty profile gives a headers-only template."),
            ["data.excelExport.notCarried"] = (
                "Fișierul duce doar ce poate citi importul. Orele blocate ale profesorilor și " +
                "claselor, limitele de ore pe zi, un schimb (dimineață/după-amiază) schimbat manual, " +
                "orele fixate și orarul rămân în profil — pentru ele folosește fișierul de profil de " +
                "mai jos. Un profesor, o clasă sau o materie fără nicio repartizare nu apare în " +
                "fișier, fiindcă importul le deduce din rândurile de repartizări.",
                "The workbook carries only what the import can read. Teachers' and classes' blocked " +
                "hours, daily hour limits, a shift changed by hand, hard pins and the timetable stay " +
                "in the profile — use the profile file below for those. A teacher, class or subject " +
                "with no assignment is not in the workbook, since the import derives them from the " +
                "assignment rows."),
            ["data.excelExport.download"] = ("Descarcă fișierul Excel", "Download Excel workbook"),

            ["data.export.title"] = ("Exportă profilul într-un fișier", "Export profile to a file"),
            ["data.export.desc"] = (
                "Scrie profilul activ — profesori, clase, materii, repartizări, restricțiile " +
                "profesorilor și setările de ore — într-un singur fișier JSON. Copiază fișierul pe " +
                "alt calculator și importă-l acolo. Spre deosebire de un fișier Excel, acesta " +
                "duce cu el și restricțiile și setările.",
                "Writes the active profile — teachers, classes, subjects, assignments, teacher " +
                "restrictions and hour settings — into one JSON file. Copy that file to another " +
                "computer and import it there. Unlike an Excel workbook it carries the " +
                "restrictions and settings too."),
            ["data.export.includeSchedule"] = ("Include orarul și instantaneele lui", "Include the schedule and its snapshots"),
            ["data.export.download"] = ("Descarcă fișierul profilului", "Download profile file"),

            ["data.import.title"] = ("Importă un profil dintr-un fișier", "Import profile from a file"),
            ["data.import.desc"] = (
                "Citește un fișier produs de exportul de mai sus. Ca profil nou nu se atinge nimic " +
                "din ce este salvat aici; înlocuirea suprascrie datele și orarul profilului activ.",
                "Reads a file produced by the export above. As a new profile nothing saved here is " +
                "touched; replacing overwrites the active profile's data and schedule."),
            ["data.import.mode"] = ("Importă ca", "Import as"),
            ["data.import.modeNew"] = ("Un profil nou (și comută pe el)", "A new profile (switch to it)"),
            ["data.import.modeReplace"] = ("Înlocuiește profilul activ", "Replace the active profile"),
            ["data.import.file"] = ("Fișier de profil (.json)", "Profile file (.json)"),
            ["data.import.replaced"] = ("'{0}' a fost înlocuit cu {1}, din {2}.", "Replaced '{0}' with {1}, from {2}."),
            ["data.import.imported"] = (
                "{0} — importat în profilul nou '{1}' și s-a comutat pe el.",
                "Imported {0} into a new profile '{1}' and switched to it."),

            // ---- Where the active data came from (SchoolDataService.Source) ----
            ["source.none"] = ("Încă nu s-au încărcat date.", "No data loaded yet."),
            ["source.profileFile"] = ("Fișier de profil importat: {0}", "Imported profile file: {0}"),
            ["source.profileEmpty"] = ("Profilul '{0}' — gol.", "Profile '{0}' — empty."),
            ["source.profileCleaned"] = ("Profilul '{0}' — gol (curățat).", "Profile '{0}' — empty (cleaned)."),
            ["source.profileCounts"] = (
                "Profilul '{0}' — {1} profesori, {2} clase, {3} materii.",
                "Profile '{0}' — {1} teachers, {2} classes, {3} subjects."),
            ["source.importedWorkbook"] = ("Fișier Excel importat: {0}", "Imported workbook: {0}"),

            // ---- Portable profile files ----
            ["bundle.counts"] = (
                "{0} profesori, {1} clase, {2} materii, {3} repartizări",
                "{0} teachers, {1} classes, {2} subjects, {3} assignments"),
            ["bundle.withSchedule"] = (", un orar cu {0} lecții", ", a schedule of {0} lessons"),
            ["bundle.noSchedule"] = (", fără orar", ", no schedule"),
            ["bundle.withSnapshots"] = (" și {0} instantanee", " and {0} snapshot(s)"),
            ["bundle.err.invalidJson"] = ("Nu este un fișier de profil valid — {0}", "Not a valid profile file — {0}"),
            ["bundle.err.empty"] = ("Fișierul este gol.", "The file is empty."),
            ["bundle.err.wrongApp"] = (
                "Acest fișier nu a fost exportat de Generatorul de Orar Școlar.",
                "This file was not exported by School Schedule Maker."),
            ["bundle.err.newerVersion"] = (
                "Fișierul a fost exportat de o versiune mai nouă (format {0}; această versiune citește {1}).",
                "The file was exported by a newer version (format {0}; this build reads {1})."),

            // ---- Teachers ----
            ["teachers.add"] = ("Adaugă profesor", "Add teacher"),
            ["teachers.namePlaceholder"] = ("ex. Popescu Ana", "e.g. Popescu Ana"),
            ["teachers.loaded"] = ("{0} profesori încărcați.", "{0} teachers loaded."),
            ["teachers.none"] = ("Nicio repartizare.", "No assignments."),
            ["teachers.meta"] = ("ID {0} · {1} h/săpt.", "ID {0} · {1} h/week"),
            ["teachers.locked"] = (" · blocat", " · locked"),
            // The school's own identifier for a teacher (Teacher.ExternalId): the first sort key
            // of every teacher list; free text, blank when not given, and several teachers may
            // share one. The chip is rendered only when there is one to show.
            ["teachers.externalId"] = ("ID extern {0}", "External ID {0}"),
            ["teachers.externalId.label"] = ("ID extern", "External ID"),
            ["teachers.externalIdPlaceholder"] = ("ex. 07 sau A12", "e.g. 07 or A12"),
            ["teachers.addClass"] = ("Adaugă clasa", "Add class"),
            // Editing a teacher in place: the name, and each assignment's hours and room. A cut in
            // hours below what is already on the timetable is asked about before it is saved.
            ["teachers.edit"] = ("Editează", "Edit"),
            ["teachers.edit.err.name"] = (
                "Numele profesorului nu poate fi gol.",
                "The teacher's name cannot be blank."),
            ["teachers.edit.err.hours"] = (
                "Orele pe săptămână trebuie să fie cel puțin 1 — pentru a renunța la o repartizare, " +
                "șterge-o.",
                "Hours per week must be at least 1 — to drop an assignment, remove it instead."),
            ["teachers.edit.cutIntro"] = (
                "Reducerea orelor scoate lecții deja plasate în orar:",
                "Cutting the hours takes lessons already on the timetable off it:"),
            ["teachers.edit.cutRow"] = (
                "{0} · {1}: din {2} ore plasate se scot {3}, dintre care {4} fixate HARD (pioneză).",
                "{0} · {1}: {3} of the {2} placed hours will be removed, {4} of them hard-pinned (pushpin)."),
            ["teachers.edit.cutPolicy"] = (
                "Orele încă neplasate se pierd întâi și nu costă nimic. De pe orar se scot mai întâi " +
                "orele nefixate, începând de la sfârșitul săptămânii (vineri înaintea zilei de luni, " +
                "ultima oră a zilei înaintea celor dinainte); orele fixate HARD se scot ultimele.",
                "Hours not yet placed are given up first and cost nothing. On the timetable, unpinned " +
                "hours go first, latest in the week first (Friday before Monday, the last period of a " +
                "day before the earlier ones); hard-pinned hours go last."),
            ["teachers.edit.cutConfirm"] = ("Salvează și scoate orele", "Save and remove the hours"),

            // ---- Classes ----
            ["classes.add"] = ("Adaugă clasă", "Add class"),
            ["classes.namePlaceholder"] = ("ex. 10A", "e.g. 10A"),
            ["classes.track"] = ("Profil (specializare)", "Profile"),
            ["classes.trackPlaceholder"] = ("ex. Matematica-Informatica", "e.g. Matematica-Informatica"),
            ["classes.noTrack"] = ("fără profil", "no profile"),
            ["classes.loaded"] = ("{0} clase încărcate.", "{0} classes loaded."),
            ["classes.noSubjects"] = ("Nicio materie repartizată.", "No subjects assigned."),
            ["classes.meta"] = (
                "ID {0} · {1} · {2} · max {3} h/zi · {4} h/săpt.",
                "ID {0} · {1} · {2} · max {3} h/day · {4} h/week"),

            // ---- Subjects ----
            ["subjects.add"] = ("Adaugă materie", "Add subject"),
            ["subjects.namePlaceholder"] = ("ex. Matematica", "e.g. Matematica"),
            ["subjects.preferDistributed"] = ("Preferă distribuit", "Prefer distributed"),
            ["subjects.loaded"] = ("{0} materii încărcate.", "{0} subjects loaded."),

            // ---- Profiles ----
            ["profiles.intro"] = (
                "Un profil este un set de date salvat, independent — cu proprii profesori, clase, " +
                "materii, repartizări și orar. Comutarea între profiluri schimbă totul. Datele se " +
                "salvează automat într-o bază de date locală.",
                "A profile is an independent saved dataset — its own teachers, classes, subjects, " +
                "assignments and schedule. Switching profiles swaps everything. Data is saved " +
                "automatically to a local database."),
            ["profiles.create"] = ("Creează un profil nou", "Create a new profile"),
            ["profiles.namePlaceholder"] = ("ex. Ciornă 2025-2026", "e.g. 2025-2026 Draft"),
            ["profiles.createAndSwitch"] = ("Creează și comută", "Create & switch"),
            ["profiles.saved"] = ("Profiluri salvate", "Saved profiles"),
            ["profiles.active"] = ("Activ", "Active"),
            ["profiles.updated"] = ("Actualizat {0}", "Updated {0}"),
            ["profiles.switchTo"] = ("Comută pe el", "Switch to"),
            ["profiles.duplicate"] = ("Duplică", "Duplicate"),
            ["profiles.rename"] = ("Redenumește", "Rename"),
            ["profiles.copySuffix"] = ("{0} (copie)", "{0} (copy)"),
            ["profiles.delete.warning"] = (
                "Ștergerea profilului '{0}' îi șterge definitiv profesorii, clasele, materiile și " +
                "repartizările, împreună cu orarul salvat, instantaneele lui și setările lui. Nu " +
                "se poate anula — dacă s-ar putea să-ți mai trebuiască, exportă-l întâi într-un " +
                "fișier de profil.",
                "Deleting the profile '{0}' permanently removes its teachers, classes, subjects " +
                "and assignments, together with its saved timetable, its snapshots and its " +
                "settings. This cannot be undone — export it to a profile file first if you might " +
                "need it back."),
            ["profiles.delete.confirm"] = ("Șterge definitiv", "Delete permanently"),
            ["profiles.msg.created"] = ("S-a creat și s-a comutat pe '{0}'.", "Created and switched to '{0}'."),
            ["profiles.msg.switched"] = ("S-a comutat pe '{0}'.", "Switched to '{0}'."),
            ["profiles.msg.duplicated"] = (
                "Duplicat în '{0}' și s-a comutat pe el.",
                "Duplicated into '{0}' and switched to it."),
            ["profiles.msg.renamed"] = ("Profilul a fost redenumit.", "Profile renamed."),
            ["profiles.msg.deleted"] = (
                "'{0}' a fost șters. Profilul activ este acum '{1}'.",
                "Deleted '{0}'. Active profile is now '{1}'."),

            // ---- Generate ----
            ["generate.title"] = ("Generează orarul", "Generate schedule"),
            ["generate.settingsProfile"] = ("Profil de setări", "Settings profile"),
            ["generate.effectiveDay"] = (
                "Generarea folosește ziua {0}-{1} ({2} ore pe zi).",
                "Generation uses the {0}-{1} day ({2} periods per day)."),
            ["generate.excelFormat"] = ("Format Excel", "Excel format"),
            ["generate.exportToExcel"] = ("Exportă în Excel", "Export to Excel"),
            ["generate.keepBoard"] = (
                "Păstrează orarul curent",
                "Keep the current timetable"),
            ["generate.keepBoardHint"] = (
                "Fiecare oră rămasă în orar este fixată, deci se regenerează doar orele șterse. " +
                "Debifat, se păstrează numai orele fixate cu pioneza — restul orarului se face de la zero.",
                "Every hour still on the board is pinned, so only the hours you deleted are " +
                "scheduled again. Unchecked, only the hours you pinned with the pushpin are kept — " +
                "the rest of the timetable is built from scratch."),
            ["generate.running"] = ("Se generează…", "Generating…"),
            ["generate.result"] = ("Rezultat", "Result"),
            ["generate.valid"] = ("Valid", "Valid"),
            ["generate.failed"] = ("Eșuat", "Failed"),
            ["generate.schedulesGenerated"] = ("Orare generate", "Schedules generated"),
            ["generate.lessonsBest"] = ("Lecții (cel mai bun)", "Lessons (best)"),
            ["generate.teacherHoles"] = ("Ferestre în orarul profesorilor", "Teacher schedule holes"),
            ["generate.conflicts"] = ("Conflicte", "Conflicts"),
            ["generate.pinned"] = ("Lecții fixate (OrarFix)", "Pinned (fixed) lessons"),
            ["generate.hardPinned"] = ("Ore fixate HARD (📌)", "Hard-pinned hours (📌)"),
            ["generate.keptHard"] = ("Ore păstrate din orarul anterior", "Hours kept from the last run"),
            ["generate.viewSchedule"] = ("Vezi orarul →", "View schedule →"),
            ["generate.dataFromProfile"] = (
                "Date: profilul „{0}” ({1} clase, {2} profesori, {3} repartiții)",
                "Data: profile \"{0}\" ({1} classes, {2} teachers, {3} assignments)"),
            ["generate.exported"] = ("S-au exportat {0} fișier(e) în:", "Exported {0} file(s) to:"),
            ["generate.exportError"] = ("Eroare la exportul Excel: {0}", "Excel export error: {0}"),
            ["generate.conflictsHeading"] = ("Conflicte / erori de generare", "Conflicts / generation errors"),
            ["generate.warnings"] = ("Avertismente", "Warnings"),
            ["generate.bestSchedule"] = ("Cel mai bun orar", "Best schedule"),

            ["settingsProfile.default"] = ("Setări implicite", "Default settings"),
            ["settingsProfile.unirea"] = ("Setări Unirea", "Unirea settings"),
            ["algorithm.google"] = ("Google (OR-Tools CP-SAT)", "Google (OR-Tools CP-SAT)"),
            ["excelFormat.legacy"] = (
                "Clasic (sumar + pe clase + profesori)",
                "Legacy (overview + per-class + teacher)"),
            ["excelFormat.orarUnirea"] = ("Orar Unirea (o foaie pe zi)", "Orar Unirea (one sheet per day)"),

            ["gen.error.noData"] = (
                "Profilul activ nu conține date. Importă un fișier Excel sau încarcă datele " +
                "proiectului din pagina Date, apoi generează din nou.",
                "The active profile has no data. Import an Excel workbook or load the project data " +
                "on the Data page, then generate again."),

            // ---- Schedule view & editor ----
            ["schedule.viewBy"] = ("Vizualizare după", "View by"),
            ["perspective.teacher"] = ("Profesor", "Teacher"),
            ["perspective.class"] = ("Clasă", "Class"),
            ["perspective.classroom"] = ("Sală", "Classroom"),
            ["schedule.editTeacher"] = ("Editează profesorul (drag & drop)", "Edit teacher (drag & drop)"),
            ["schedule.editClass"] = ("Editează clasa (drag & drop)", "Edit class (drag & drop)"),
            ["schedule.overviewAll"] = ("— sumar (toți profesorii) —", "— overview (all teachers) —"),
            ["schedule.overviewAllClasses"] = ("— sumar (toate clasele) —", "— overview (all classes) —"),
            ["schedule.openTeacherBoard"] = (
                "Deschide săptămâna acestui profesor ca să plasezi ore",
                "Open this teacher's week to place hours"),
            ["schedule.openClassBoard"] = (
                "Deschide săptămâna acestei clase ca să plasezi ore",
                "Open this class's week to place hours"),
            ["schedule.overviewHint"] = (
                "Dă clic pe un nume din prima coloană ca să deschizi săptămâna respectivă și să plasezi ore.",
                "Click a name in the first column to open that week and place hours."),
            ["schedule.backToOverview"] = ("← Înapoi la sumar", "← Back to overview"),
            ["schedule.showing"] = ("Se afișează orarul.", "Showing schedule."),
            ["schedule.showingLabeled"] = ("Se afișează orarul · {0}.", "Showing schedule · {0}."),
            ["schedule.none"] = (
                "Încă nu există niciun orar — trage post-it-uri pe grilă ca să construiești unul, sau",
                "No schedule yet — drag post-its onto the grid to build one, or"),
            ["schedule.generateLink"] = ("generează →", "generate →"),
            ["schedule.snapshots"] = ("Instantanee", "Snapshots"),
            ["schedule.snapshotsHelp"] = (
                "Salvează orarul curent ca punct de control cu nume, apoi sari oricând la oricare " +
                "dintre cele salvate. Instantaneele aparțin acestui profil.",
                "Save the current schedule as a named checkpoint, then jump back to any saved one. " +
                "Snapshots belong to this profile."),
            ["schedule.nameThis"] = ("Denumește acest orar", "Name this schedule"),
            ["schedule.snapshotPlaceholder"] = ("ex. Înainte de a muta Matematica", "e.g. Before swapping Math"),
            ["schedule.saveCurrent"] = ("Salvează orarul curent", "Save current schedule"),
            ["schedule.fresh"] = ("Orar nou", "Fresh schedule"),
            ["schedule.savedSnapshots"] = ("Instantanee salvate", "Saved snapshots"),
            ["schedule.selectSnapshot"] = ("— alege un instantaneu —", "— select a snapshot —"),
            ["schedule.restore"] = ("Restaurează", "Restore"),
            ["schedule.msg.fresh"] = (
                "S-a început un orar nou, gol. Instantaneele salvate au fost păstrate.",
                "Started a fresh, empty schedule. Saved snapshots are kept."),
            ["schedule.msg.nothingToSave"] = (
                "Nimic de salvat — construiește sau generează mai întâi un orar.",
                "Nothing to save — build or generate a schedule first."),
            ["schedule.msg.saved"] = ("Instantaneul '{0}' a fost salvat.", "Saved snapshot '{0}'."),
            ["schedule.msg.restored"] = ("'{0}' a fost restaurat.", "Restored '{0}'."),
            ["schedule.msg.deleted"] = ("Instantaneul '{0}' a fost șters.", "Deleted snapshot '{0}'."),
            ["schedule.manualLabel"] = ("Orar manual", "Manual schedule"),
            ["schedule.exportExcel"] = ("Exportă Excel", "Export Excel"),
            ["schedule.exportExcelHelp"] = (
                "Un fișier .xlsx cu cele zece foi: cele cinci zile ale elevilor, apoi cele cinci " +
                "ale profesorilor. Tot textul este centrat în celulă; orele blocate se exportă ca " +
                "celule goale.",
                "One .xlsx with all ten sheets: the five student days, then the five teacher days. " +
                "Every value sits centred in its cell; blocked hours export as empty cells."),
            // The CSV download's strings, kept while its button is unlisted on the Schedule page —
            // the endpoint still answers, so the button can come back without re-translating it.
            ["schedule.exportUnirea"] = ("Exportă CSV (model Unirea)", "Export CSV (Unirea model)"),
            ["schedule.exportUnireaHelp"] = (
                "Descarcă o arhivă .zip cu un fișier CSV pentru fiecare foaie din modelul Unirea: " +
                "cele cinci zile pe clase, apoi cele cinci zile pe profesori. Orele blocate se " +
                "exportă ca celule goale.",
                "Downloads a .zip with one CSV per sheet of the Unirea model: the five class days, " +
                "then the five teacher days. Blocked hours export as empty cells."),
            ["schedule.teacherClasses"] = ("{0} — clase", "{0} — classes"),
            ["schedule.classSubjects"] = ("{0} — materii de plasat", "{0} — subjects to place"),
            ["schedule.boardWeek"] = ("{0} — săptămâna", "{0} — week"),
            ["schedule.boardHelp"] = (
                "Dă clic pe un post-it, apoi pe o celulă liberă ca să-l plasezi — sau trage-l pe o celulă. " +
                "Orele deja plasate se trag în altă celulă ca să le muți sau se șterg cu ×. " +
                "Pioneza din stânga sus fixează ora HARD: generarea o lasă exact unde e, " +
                "iar ștergerea cere confirmare.",
                "Click a post-it then click an empty cell to place it — or drag it onto a cell. " +
                "Lessons already on the board can be dragged to another cell to move them, or removed with ×. " +
                "The pin in the top-left corner hard-pins the hour: a run leaves it exactly where it is, " +
                "and deleting it asks first."),
            ["schedule.boardHelpClass"] = (
                "Fiecare post-it este o materie a clasei, cu profesorul care o predă și orele rămase. " +
                "Dă clic pe unul, apoi pe o celulă liberă ca să-l plasezi — sau trage-l pe o celulă. " +
                "Orele deja plasate se trag în altă celulă ca să le muți sau se șterg cu ×. " +
                "Pioneza din stânga sus fixează ora HARD: generarea o lasă exact unde e, " +
                "iar ștergerea cere confirmare.",
                "Each post-it is one of the class's subjects, with the teacher who takes it and the " +
                "hours left. Click one, then click an empty cell to place it — or drag it onto a cell. " +
                "Lessons already on the board can be dragged to another cell to move them, or removed with ×. " +
                "The pin in the top-left corner hard-pins the hour: a run leaves it exactly where it is, " +
                "and deleting it asks first."),
            ["schedule.hoursLeft"] = ("ore rămase", "hours left"),
            ["schedule.removeSlot"] = ("șterge", "remove"),
            ["schedule.moveSlot"] = (
                "Trage ora într-o altă celulă ca să o muți.",
                "Drag this lesson to another cell to move it."),

            // Room choice. Only assignments whose Sali entry names several rooms get the selector —
            // an hour is taught in one of them, and until now nobody could say which.
            ["schedule.roomAuto"] = ("auto", "auto"),
            ["schedule.roomUnset"] = ("?", "?"),
            ["schedule.roomPick"] = (
                "Sala în care intră orele plasate de pe acest post-it. " +
                "Pe „auto” se alege prima sală liberă, ca la generare.",
                "The room hours placed from this post-it go in. " +
                "On \"auto\" the first free room is taken, the way the solver does it."),
            ["schedule.roomSlot"] = (
                "Sala în care se ține această oră. O poți schimba dacă altă sală a materiei e liberă.",
                "The room this hour is in. Change it to another of the subject's rooms if that one is free."),
            ["schedule.roomOnly"] = (
                "Sala în care se ține materia — catalogul nu îi dă alta, deci nu e nimic de ales.",
                "The room this subject is held in — the catalog names no other, so there is nothing to choose."),

            // ---- Blocked hours ----
            ["block.reason"] = ("Motiv (opțional)", "Reason (optional)"),
            ["block.reasonPlaceholder"] = ("ex. Consiliu profesoral", "e.g. Staff meeting"),
            ["block.confirm"] = ("Blochează", "Block"),
            ["block.cancel"] = ("Renunță", "Cancel"),
            ["block.badge"] = ("BLOCAT", "BLOCKED"),
            ["block.display"] = ("În orar", "In the timetable"),
            ["block.display.noShow"] = (
                "Nu apare în orar (ora nu există)",
                "Not in the timetable (the hour is not there)"),
            ["block.display.show"] = (
                "Apare în orar, cu motivul drept denumire",
                "In the timetable, the reason as its name"),
            ["block.display.noShowShort"] = ("ascuns", "hidden"),
            ["block.display.showShort"] = ("în orar", "in timetable"),
            ["block.noReason"] = ("fără motiv", "no reason given"),
            ["block.unblock"] = ("Deblochează", "Unblock"),
            ["block.unblockRange"] = ("Deblochează {0} {1}", "Unblock {0} {1}"),
            ["block.allDay"] = ("toată ziua", "all day"),
            ["block.hintTeacher"] = (
                "Dă clic pe o celulă liberă, fără niciun post-it selectat, ca să blochezi ora " +
                "pentru acest profesor. Orele blocate sunt respectate la generare.",
                "Click an empty cell with no post-it selected to block that hour for this teacher. " +
                "Blocked hours are honoured by the solver."),
            // ---- Hard pins ----
            // The pushpin in a tile's top-left corner. On a lesson it is a promise about the cell —
            // the next generation keeps that hour exactly there; on a blocked hour it only guards the
            // block against a stray click, since a block is HARD either way.
            ["pin.pinSlot"] = (
                "Fixează ora HARD: generarea o va păstra exact aici.",
                "Hard-pin this hour: a run will keep it exactly here."),
            ["pin.unpinSlot"] = (
                "Ora e fixată HARD. Dă clic ca să o eliberezi — generarea o va putea muta.",
                "This hour is hard-pinned. Click to release it, and a run may move it again."),
            ["pin.pinBlock"] = (
                "Fixează blocajul, ca să nu poată fi ridicat dintr-un clic. Ora e blocată oricum.",
                "Pin this block so it cannot be lifted with one click. The hour is blocked either way."),
            ["pin.unpinBlock"] = (
                "Blocajul e fixat. Dă clic ca să-l eliberezi — ora rămâne blocată.",
                "This block is pinned. Click to release the pin; the hour stays blocked."),
            ["pin.confirmSlot"] = (
                "Ora e fixată HARD. O ștergi oricum?",
                "This hour is hard-pinned. Delete it anyway?"),
            ["pin.confirmBlock"] = (
                "Blocajul e fixat. Îl ridici oricum?",
                "This block is pinned. Lift it anyway?"),
            ["pin.deleteAnyway"] = ("Șterge", "Delete"),
            ["pin.unblockAnyway"] = ("Deblochează", "Unblock"),
            ["pin.pinnedBadge"] = ("fixat HARD", "hard-pinned"),

            ["block.hintClass"] = (
                "Dă clic pe o celulă liberă, fără niciun post-it selectat, ca să blochezi ora " +
                "pentru această clasă. Orele blocate sunt respectate la generare.",
                "Click an empty cell with no post-it selected to block that hour for this class. " +
                "Blocked hours are honoured by the solver."),
            ["schedule.cantTakePre"] = ("Celulele colorate în roșu nu pot primi", "Cells shaded red can't take"),
            ["schedule.cantTakePost"] = (".", "."),
            ["schedule.noTeachers"] = ("Nu există profesori de afișat.", "No teachers to show."),
            ["schedule.noClasses"] = ("Nu există clase de afișat.", "No classes to show."),
            ["schedule.noClassrooms"] = ("Nu există săli de afișat.", "No classrooms to show."),
            ["schedule.classroomsAppear"] = (
                "Sălile apar după ce orarul are lecții.",
                "Classrooms appear once a schedule has lessons."),
            ["schedule.importFirstPre"] = ("Importă mai întâi date în pagina", "Import data first on the"),
            ["schedule.importFirstPost"] = (".", "page."),

            // ---- Placement rules (ScheduleStateService returns these as keys) ----
            ["place.err.outsideShift"] = ("În afara turei acestei clase.", "Outside this class's shift."),
            ["place.err.teacherBusy"] = ("Profesorul este deja ocupat atunci.", "Teacher already booked then."),
            ["place.err.classBusy"] = ("Clasa are deja o lecție atunci.", "Class already has a lesson then."),
            ["place.err.noSchedule"] = ("Nu există niciun orar de editat.", "No schedule to edit."),
            ["place.err.noHoursLeft"] = ("Nu mai sunt ore pentru {0} / {1}.", "No hours left for {0} / {1}."),
            ["place.err.teacherBlocked"] = (
                "Profesorul are ora blocată atunci.",
                "The teacher has that hour blocked."),
            ["place.err.classBlocked"] = (
                "Clasa are ora blocată atunci.",
                "The class has that hour blocked."),
            ["place.err.classroomBusy"] = (
                "Sala {0} este ocupată de clasa {1} atunci.",
                "Classroom {0} is taken by {1} then."),
            ["place.err.roomUnknown"] = (
                "Sala {0} nu este trecută în catalog pentru această materie.",
                "Room {0} is not one of this subject's rooms."),
        };
    }
}
