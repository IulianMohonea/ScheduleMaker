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

            // ---- Navigation ----
            ["nav.menu"] = ("Meniu", "Menu"),
            ["nav.data"] = ("Gestionare date", "Data Management"),
            ["nav.generate"] = ("Generare", "Generate"),
            ["nav.schedule"] = ("Orar", "Schedule"),
            ["nav.profiles"] = ("Profiluri", "Profiles"),
            ["nav.overview"] = ("Import / Sumar", "Import / Overview"),
            ["nav.hours"] = ("Ore de start", "Shift hours"),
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
            ["label.teacher"] = ("Profesor", "Teacher"),
            ["label.teachers"] = ("Profesori", "Teachers"),
            ["label.class"] = ("Clasă", "Class"),
            ["label.classes"] = ("Clase", "Classes"),
            ["label.subject"] = ("Materie", "Subject"),
            ["label.subjects"] = ("Materii", "Subjects"),
            ["label.assignments"] = ("Repartizări", "Assignments"),
            ["label.hoursPerWeek"] = ("Ore/săpt.", "Hours/week"),
            ["label.maxHoursPerDay"] = ("Max ore/zi", "Max hours/day"),
            ["label.minConsecutive"] = ("Min. consecutive", "Min consecutive"),
            ["label.shift"] = ("Tură", "Shift"),
            ["label.day"] = ("Zi", "Day"),
            ["label.period"] = ("Nr. oră", "Period"),
            ["label.time"] = ("Interval", "Time"),
            ["label.room"] = ("Sala", "Room"),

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
                "Importă date, editează profesori / clase / materii sau curăță starea",
                "Import data, edit teachers / classes / subjects, or clean state"),
            ["index.card.generateTitle"] = ("Generează orarul", "Generate schedule"),
            ["index.card.generateDesc"] = (
                "Rulează motorul de planificare și exportă",
                "Run the scheduling engine and export"),

            // ---- Data Management ----
            ["data.currentSource"] = ("Sursa curentă: {0}", "Current source: {0}"),
            ["data.importReset"] = ("Import / resetare", "Import / reset"),
            ["data.projectWorkbook"] = ("Fișierul din proiect", "Project workbook"),
            ["data.importFromProject"] = ("Importă din proiect", "Import from project"),
            ["data.uploadExcel"] = ("Încarcă un fișier Excel", "Upload an Excel file"),
            ["data.startOver"] = ("Începe de la zero", "Start over"),
            ["data.clean"] = ("Curăță starea", "Clean state"),
            ["data.importing"] = ("Se importă…", "Importing…"),
            ["data.loadedFromProject"] = (
                "S-au încărcat {0} profesori, {1} clase și {2} materii din fișierul proiectului.",
                "Loaded {0} teachers, {1} classes, {2} subjects from the project workbook."),
            ["data.loadedFromFile"] = (
                "S-au încărcat {0} profesori, {1} clase și {2} materii din {3}.",
                "Loaded {0} teachers, {1} classes, {2} subjects from {3}."),
            ["data.cleaned"] = ("Datele au fost șterse. Modelul este acum gol.", "Data cleared. The model is now empty."),
            ["data.importFailed"] = ("Importul a eșuat: {0}", "Import failed: {0}"),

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
            ["source.projectWorkbook"] = ("Fișierul proiectului: {0}", "Project workbook: {0}"),
            ["source.sampleData"] = (
                "Date-exemplu incluse (fișierul proiectului nu a fost găsit)",
                "Built-in sample data (project workbook not found)"),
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
            ["teachers.addClass"] = ("Adaugă clasa", "Add class"),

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
            ["profiles.msg.created"] = ("S-a creat și s-a comutat pe '{0}'.", "Created and switched to '{0}'."),
            ["profiles.msg.switched"] = ("S-a comutat pe '{0}'.", "Switched to '{0}'."),
            ["profiles.msg.duplicated"] = (
                "Duplicat în '{0}' și s-a comutat pe el.",
                "Duplicated into '{0}' and switched to it."),
            ["profiles.msg.renamed"] = ("Profilul a fost redenumit.", "Profile renamed."),
            ["profiles.msg.deleted"] = (
                "'{0}' a fost șters. Profilul activ este acum '{1}'.",
                "Deleted '{0}'. Active profile is now '{1}'."),

            // ---- Shift hours (settings) ----
            ["hours.intro"] = (
                "Ora la care începe prima oră de curs, pentru fiecare tură. Alege mai jos un set " +
                "sugerat ca punct de plecare, modifică ce vrei, apoi salvează. Setările aparțin " +
                "profilului activ și pleacă împreună cu el atunci când exporți fișierul de profil.",
                "The time the first lesson of each shift begins. Pick a suggested set below as a " +
                "starting point, change what you like, then save. The settings belong to the active " +
                "profile and travel with it when you export the profile file."),
            ["hours.presets"] = ("Seturi sugerate", "Suggested sets"),
            ["hours.applyPreset"] = ("Completează cu {0}", "Fill in with {0}"),
            ["hours.presetApplied"] = (
                "Câmpurile au fost completate cu {0}. Modifică-le dacă vrei, apoi apasă Salvează.",
                "The fields are filled in with {0}. Change them if you like, then press Save."),
            ["hours.edit"] = ("Ore de start", "Shift start times"),
            ["hours.morning"] = ("Tura de dimineață începe la", "Morning shift starts at"),
            ["hours.afternoon"] = ("Tura de după-amiază începe la", "Afternoon shift starts at"),
            ["hours.basedOn"] = ("Bazat pe: {0}", "Based on: {0}"),
            ["hours.saved"] = (
                "Salvat. Tura de dimineață începe la {0}, cea de după-amiază la {1}.",
                "Saved. The morning shift starts at {0}, the afternoon one at {1}."),
            ["hours.placeholder"] = ("07:30", "07:30"),
            ["hours.formatNote"] = (
                "Scrie ora direct, în format de 24 de ore: 07:30, 8, 13:15. Fără AM/PM.",
                "Type the time straight in, on a 24-hour clock: 07:30, 8, 13:15. No AM/PM."),
            ["hours.err.badTime"] = (
                "Introdu ora în format de 24 de ore, ORĂ:MINUT, între 00:00 și 23:59 — " +
                "de exemplu 07:30 sau 13:15.",
                "Enter the time on a 24-hour clock, HOUR:MINUTE, between 00:00 and 23:59 — " +
                "for example 07:30 or 13:15."),
            ["hours.err.order"] = (
                "Tura de după-amiază trebuie să înceapă la o oră mai târzie decât cea de dimineață.",
                "The afternoon shift has to start at a later hour than the morning one."),
            ["hours.preview"] = ("Cum arată orele", "How the lessons fall"),
            ["hours.previewMorning"] = ("Dimineața: {0}", "Morning: {0}"),
            ["hours.previewAfternoon"] = ("După-amiaza: {0}", "Afternoon: {0}"),
            ["hours.periodNote"] = (
                "Orele durează 60 de minute și se succed fără pauză — minutul pe care îl alegi mută " +
                "toată tura, nu schimbă ce poate plasa algoritmul.",
                "Lessons are 60 minutes and run back to back — the minute you choose shifts the whole " +
                "shift, it does not change what the algorithm may place."),
            ["hours.unalignedNote"] = (
                "Cele două ture pornesc la minute diferite, așa că grilele care le arată împreună " +
                "afișează ambele ore de start pe rândurile unde turele se suprapun; orarul unei " +
                "clase arată doar ora ei.",
                "The two shifts ring on different minutes, so grids that show them together carry " +
                "both start times on the rows where the shifts overlap; a single class's week " +
                "shows only its own."),

            // ---- Generate ----
            ["generate.title"] = ("Generează orarul", "Generate schedule"),
            ["generate.settingsProfile"] = ("Profil de setări", "Settings profile"),
            ["generate.effectiveHours"] = (
                "Se folosesc orele salvate: dimineața {0}, după-amiaza {1}.",
                "Using the saved shift hours: morning {0}, afternoon {1}."),
            ["generate.editHours"] = ("Modifică orele →", "Change the hours →"),
            ["generate.algorithm"] = ("Algoritm", "Algorithm"),
            ["generate.excelFormat"] = ("Format Excel", "Excel format"),
            ["generate.exportToExcel"] = ("Exportă în Excel", "Export to Excel"),
            ["generate.running"] = ("Se generează…", "Generating…"),
            ["generate.result"] = ("Rezultat", "Result"),
            ["generate.valid"] = ("Valid", "Valid"),
            ["generate.failed"] = ("Eșuat", "Failed"),
            ["generate.schedulesGenerated"] = ("Orare generate", "Schedules generated"),
            ["generate.lessonsBest"] = ("Lecții (cel mai bun)", "Lessons (best)"),
            ["generate.teacherHoles"] = ("Ferestre în orarul profesorilor", "Teacher schedule holes"),
            ["generate.conflicts"] = ("Conflicte", "Conflicts"),
            ["generate.pinned"] = ("Lecții fixate (OrarFix)", "Pinned (fixed) lessons"),
            ["generate.manualHard"] = ("Lecții manuale HARD", "Manual HARD lessons"),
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
            ["algorithm.legacy"] = ("Clasic (căutare early-first)", "Legacy (early-first search)"),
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

            ["gen.warn.manualPinsLegacy"] = (
                "Lecțiile plasate manual sunt HARD doar cu algoritmul Google (OR-Tools). " +
                "Algoritmul Clasic selectat le-a ignorat — alege Google pentru a le păstra fixate.",
                "Your manually-placed lessons are HARD only under the Google (OR-Tools) algorithm. " +
                "The selected Legacy algorithm ignored them — choose Google to keep them fixed."),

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
            ["schedule.teacherClasses"] = ("{0} — clase", "{0} — classes"),
            ["schedule.classSubjects"] = ("{0} — materii de plasat", "{0} — subjects to place"),
            ["schedule.boardWeek"] = ("{0} — săptămâna", "{0} — week"),
            ["schedule.boardHelp"] = (
                "Dă clic pe un post-it, apoi pe o celulă liberă ca să-l plasezi — sau trage-l pe o celulă. " +
                "Orele deja plasate se trag în altă celulă ca să le muți sau se șterg cu ×.",
                "Click a post-it then click an empty cell to place it — or drag it onto a cell. " +
                "Lessons already on the board can be dragged to another cell to move them, or removed with ×."),
            ["schedule.boardHelpClass"] = (
                "Fiecare post-it este o materie a clasei, cu profesorul care o predă și orele rămase. " +
                "Dă clic pe unul, apoi pe o celulă liberă ca să-l plasezi — sau trage-l pe o celulă. " +
                "Orele deja plasate se trag în altă celulă ca să le muți sau se șterg cu ×.",
                "Each post-it is one of the class's subjects, with the teacher who takes it and the " +
                "hours left. Click one, then click an empty cell to place it — or drag it onto a cell. " +
                "Lessons already on the board can be dragged to another cell to move them, or removed with ×."),
            ["schedule.hoursLeft"] = ("ore rămase", "hours left"),
            ["schedule.removeSlot"] = ("șterge", "remove"),
            ["schedule.moveSlot"] = (
                "Trage ora într-o altă celulă ca să o muți.",
                "Drag this lesson to another cell to move it."),

            // ---- Blocked hours ----
            ["block.reason"] = ("Motiv (opțional)", "Reason (optional)"),
            ["block.reasonPlaceholder"] = ("ex. Consiliu profesoral", "e.g. Staff meeting"),
            ["block.confirm"] = ("Blochează", "Block"),
            ["block.cancel"] = ("Renunță", "Cancel"),
            ["block.badge"] = ("BLOCAT", "BLOCKED"),
            ["block.noReason"] = ("fără motiv", "no reason given"),
            ["block.unblock"] = ("Deblochează", "Unblock"),
            ["block.unblockRange"] = ("Deblochează {0} {1}", "Unblock {0} {1}"),
            ["block.allDay"] = ("toată ziua", "all day"),
            ["block.hintTeacher"] = (
                "Dă clic pe o celulă liberă, fără niciun post-it selectat, ca să blochezi ora " +
                "pentru acest profesor. Orele blocate sunt respectate de ambii algoritmi.",
                "Click an empty cell with no post-it selected to block that hour for this teacher. " +
                "Blocked hours are honoured by both algorithms."),
            ["block.hintClass"] = (
                "Dă clic pe o celulă liberă, fără niciun post-it selectat, ca să blochezi ora " +
                "pentru această clasă. Orele blocate sunt respectate de ambii algoritmi.",
                "Click an empty cell with no post-it selected to block that hour for this class. " +
                "Blocked hours are honoured by both algorithms."),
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
        };
    }
}
