using System.Text.Json;
using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;
using ScheduleMaker.Web.Data;

namespace ScheduleMaker.Web.Services
{
    /// <summary>
    /// Owns the active "Profile" (a named, isolated saved dataset) and everything tied to it: the
    /// editable catalog (<see cref="GetData"/>) plus the <see cref="ProfileRunState"/> — the settings
    /// the run used, the last Generate choices, and the schedule. The catalog and the run state are
    /// loaded from SQLite on profile switch and every edit/import/generation is written straight back,
    /// so one profile is a complete, self-contained snapshot of a run.
    /// </summary>
    public class SchoolDataService
    {
        private readonly object _gate = new();
        private readonly ProfileRepository _repo;

        private bool _initialized;
        private GetData? _data;
        private ProfileRunState _runState = new();
        private Schedule? _activeSchedule;
        private List<TimeSlot> _activeSlots = new();
        private List<DataProfileEntity> _profiles = new();
        private int _activeProfileId;

        public SchoolDataService(ProfileRepository repo)
        {
            _repo = repo;
        }

        /// <summary>Raised whenever the active dataset changes (switch, import, clean, removal).</summary>
        public event Action? ActiveProfileChanged;

        public string? SourcePath { get; private set; }
        public bool UsingExcel { get; private set; }

        // Settings that match the loaded data, used to map period indices to clock hours and to
        // know the morning/afternoon start hours when drawing the timetable grid. Backed by the
        // active profile's run state so it is persisted and restored with the rest of the run.
        public SchoolSettings Settings
        {
            get
            {
                EnsureInitialized();
                return _runState.Settings;
            }
        }

        /// <summary>Where the current data came from, as a key the UI renders in its own language.</summary>
        public DataSourceInfo Source { get; private set; } = new("source.none");

        public GetData Data
        {
            get
            {
                EnsureInitialized();
                return _data!;
            }
        }

        /// <summary>
        /// A fresh, private copy of the active profile's catalog, for a generation run to consume.
        /// <para>
        /// Generation must never be handed <see cref="Data"/> itself. A generated <c>Schedule</c>
        /// holds references to the very <c>Class</c> and <c>ClassSubject</c> objects it was built
        /// from, and <see cref="Data"/> is the graph every editor page is bound to and that
        /// <c>PersistData</c> writes back — so a shared graph would let a later catalog edit rewrite
        /// a timetable that has already been produced (and, historically, let the engine's own
        /// scratch state leak into the UI). Reloading from the store also means the run sees exactly
        /// what was saved, since every edit writes through immediately.
        /// </para>
        /// Ids are preserved, so a schedule generated from this copy rehydrates against the profile.
        /// </summary>
        public GetData CloneDataForGeneration()
        {
            lock (_gate)
            {
                EnsureInitializedLocked();

                var copy = _repo.LoadProfile(_activeProfileId);
                SortData(copy);

                // Deliberately NOT carrying _runState.ImportWarnings onto the copy. Those describe
                // the workbook as it was imported — one of them is even about a row the import
                // created nothing for — so replaying them on every run told the user about problems
                // they may since have fixed by hand, and about rows nothing in the catalog can
                // clear. Generation warns about the catalog it is actually given
                // (ScheduleGenerationService.FindCatalogWarnings); the import's own record stays on
                // the profile and is shown on the Data page, where the file it came from is named.
                return copy;
            }
        }

        // --- Run state exposed to the schedule view / generate page ----------------------

        /// <summary>The active profile's saved schedule (rebuilt against the live graph), or null.</summary>
        public Schedule? ActiveSchedule
        {
            get
            {
                EnsureInitialized();
                return _activeSchedule;
            }
        }

        public string? ActiveScheduleLabel
        {
            get
            {
                EnsureInitialized();
                return _runState.ScheduleLabel;
            }
        }

        /// <summary>
        /// What the Excel import that filled this profile found wrong in the workbook — a frozen
        /// record of that file, not a statement about the catalog as it stands now (the Data page
        /// says which file, and hand edits since then are not reflected). Empty for a profile built
        /// by hand.
        /// </summary>
        public IReadOnlyList<string> ImportWarnings
        {
            get { EnsureInitialized(); return _runState.ImportWarnings; }
        }

        public SettingsProfile LastSettingsProfile
        {
            get { EnsureInitialized(); return _runState.SettingsProfile; }
        }

        public ExcelFormat LastExcelFormat
        {
            get { EnsureInitialized(); return _runState.ExcelFormat; }
        }

        // --- Profiles --------------------------------------------------------------------

        public IReadOnlyList<DataProfileEntity> Profiles
        {
            get
            {
                EnsureInitialized();
                return _profiles;
            }
        }

        public int ActiveProfileId
        {
            get
            {
                EnsureInitialized();
                return _activeProfileId;
            }
        }

        public string ActiveProfileName =>
            Profiles.FirstOrDefault(p => p.Id == ActiveProfileId)?.Name ?? "—";

        /// <summary>Load a different saved profile as the active dataset.</summary>
        public void SwitchProfile(int profileId)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                if (_profiles.All(p => p.Id != profileId))
                {
                    return;
                }

                LoadActive(profileId);
            }

            RaiseChanged();
        }

        /// <summary>Create a new, empty profile and switch to it.</summary>
        public DataProfileEntity CreateProfile(string name)
        {
            DataProfileEntity created;
            lock (_gate)
            {
                EnsureInitializedLocked();
                created = _repo.CreateProfile(name);
                _profiles = _repo.ListProfiles();
                LoadActive(created.Id);
            }

            RaiseChanged();
            return created;
        }

        public void RenameProfile(int profileId, string name)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                _repo.RenameProfile(profileId, name);
                _profiles = _repo.ListProfiles();
            }

            RaiseChanged();
        }

        /// <summary>Copy an existing profile (data + run state) under a new name and switch to it.</summary>
        public DataProfileEntity DuplicateProfile(int sourceProfileId, string newName)
        {
            DataProfileEntity copy;
            lock (_gate)
            {
                EnsureInitializedLocked();
                copy = _repo.DuplicateProfile(sourceProfileId, newName);
                _profiles = _repo.ListProfiles();
                LoadActive(copy.Id);
            }

            RaiseChanged();
            return copy;
        }

        /// <summary>
        /// Delete a profile. If it was the active one, fall back to another profile (creating a new
        /// empty "Default" if it was the last).
        /// </summary>
        public void DeleteProfile(int profileId)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                _repo.DeleteProfile(profileId);
                _profiles = _repo.ListProfiles();

                if (_activeProfileId == profileId)
                {
                    if (_profiles.Count == 0)
                    {
                        var def = _repo.CreateProfile("Default");
                        _profiles = _repo.ListProfiles();
                        LoadActive(def.Id);
                    }
                    else
                    {
                        LoadActive(_profiles[0].Id);
                    }
                }
            }

            RaiseChanged();
        }

        // --- Portable profile files ------------------------------------------------------

        /// <summary>
        /// Read the active profile out as a portable bundle (see <see cref="ProfileBundle"/>) for
        /// download. Reads from the database, which every edit is written straight to.
        /// </summary>
        public ProfileBundle ExportActiveProfile(bool includeSchedule)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                return _repo.ExportProfile(_activeProfileId, includeSchedule);
            }
        }

        /// <summary>
        /// Import a bundle as a brand-new profile and switch to it. Nothing already saved is touched.
        /// </summary>
        public DataProfileEntity ImportProfileFromBundle(ProfileBundle bundle, string? fileName = null)
        {
            DataProfileEntity created;
            lock (_gate)
            {
                EnsureInitializedLocked();
                created = _repo.ImportProfileAsNew(bundle);
                _profiles = _repo.ListProfiles();
                LoadActive(created.Id);
                DescribeImportedFile(fileName);
            }

            RaiseChanged();
            return created;
        }

        /// <summary>Replace the active profile's catalog and run state with a bundle's contents.</summary>
        public void ReplaceActiveProfileFromBundle(ProfileBundle bundle, string? fileName = null)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                _repo.ImportProfileInto(_activeProfileId, bundle);
                _profiles = _repo.ListProfiles();
                LoadActive(_activeProfileId);
                DescribeImportedFile(fileName);
            }

            RaiseChanged();
        }

        // LoadActive describes the profile; say where it just came from instead, matching the
        // wording the Excel import uses.
        private void DescribeImportedFile(string? fileName)
        {
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                Source = new DataSourceInfo("source.profileFile", fileName);
            }
        }

        // --- Schedule + run-state persistence (called by ScheduleStateService) -----------

        /// <summary>
        /// Persist the schedule (slots + metadata) and, if supplied, the settings it was built with
        /// to the active profile's run state. Does not raise <see cref="ActiveProfileChanged"/> — the
        /// caller already holds the live schedule, so re-broadcasting would loop.
        /// </summary>
        public void PersistSchedule(Schedule? schedule, SchoolSettings? settings, string? label)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();

                if (settings is not null)
                {
                    _runState.Settings = settings;
                }

                _runState.ScheduleLabel = label;

                if (schedule is { } s && s.TimeSlots.Count > 0)
                {
                    _runState.ScheduleCreatedAt = s.CreatedAt;
                    _runState.ScheduleScore = s.Score;
                    _runState.ScheduleIsValid = s.IsValid;
                    _runState.ScheduleErrors = s.GenerationErrors?.ToList() ?? new();
                    _runState.Slots = s.TimeSlots.Select(ToSlotState).ToList();
                    _activeSchedule = s;
                    _activeSlots = s.TimeSlots;
                }
                else
                {
                    ResetScheduleRunState();
                }

                _repo.SaveRunState(_activeProfileId, _runState);
            }
        }

        // --- Schedule snapshots ----------------------------------------------------------

        /// <summary>Named, restorable checkpoints of the schedule for the active profile.</summary>
        public IReadOnlyList<ScheduleSnapshot> Snapshots
        {
            get { EnsureInitialized(); return _runState.Snapshots; }
        }

        /// <summary>
        /// Save the current schedule as a named checkpoint. Returns null if there is no schedule to
        /// capture.
        /// </summary>
        public ScheduleSnapshot? SaveSnapshot(string name)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                if (_runState.Slots.Count == 0)
                {
                    return null;
                }

                var snapshot = new ScheduleSnapshot
                {
                    Id = NextId(_runState.Snapshots.Select(s => s.Id)),
                    Name = string.IsNullOrWhiteSpace(name)
                        ? $"Snapshot {_runState.Snapshots.Count + 1}"
                        : name.Trim(),
                    CreatedAt = DateTime.Now,
                    Settings = CloneSettings(_runState.Settings),
                    ScheduleLabel = _runState.ScheduleLabel,
                    ScheduleScore = _runState.ScheduleScore,
                    ScheduleIsValid = _runState.ScheduleIsValid,
                    ScheduleErrors = _runState.ScheduleErrors.ToList(),
                    Slots = _runState.Slots.Select(CloneSlot).ToList(),
                };

                _runState.Snapshots.Add(snapshot);
                _repo.SaveRunState(_activeProfileId, _runState);
                return snapshot;
            }
        }

        /// <summary>Replace the current schedule with the contents of a saved snapshot.</summary>
        public void RestoreSnapshot(int snapshotId)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                var snapshot = _runState.Snapshots.FirstOrDefault(s => s.Id == snapshotId);
                if (snapshot is null)
                {
                    return;
                }

                _runState.Settings = CloneSettings(snapshot.Settings);
                _runState.ScheduleLabel = snapshot.ScheduleLabel ?? snapshot.Name;
                _runState.ScheduleCreatedAt = snapshot.CreatedAt;
                _runState.ScheduleScore = snapshot.ScheduleScore;
                _runState.ScheduleIsValid = snapshot.ScheduleIsValid;
                _runState.ScheduleErrors = snapshot.ScheduleErrors.ToList();
                _runState.Slots = snapshot.Slots.Select(CloneSlot).ToList();
                RebuildActiveSchedule();
                _repo.SaveRunState(_activeProfileId, _runState);
            }

            RaiseChanged();
        }

        public void DeleteSnapshot(int snapshotId)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                if (_runState.Snapshots.RemoveAll(s => s.Id == snapshotId) > 0)
                {
                    _repo.SaveRunState(_activeProfileId, _runState);
                }
            }
        }

        private static SchoolSettings CloneSettings(SchoolSettings settings) =>
            JsonSerializer.Deserialize<SchoolSettings>(JsonSerializer.Serialize(settings)) ?? new SchoolSettings();

        private static SlotState CloneSlot(SlotState s) => new()
        {
            Id = s.Id,
            ClassId = s.ClassId,
            ClassSubjectId = s.ClassSubjectId,
            Day = s.Day,
            Hour = s.Hour,
            Classroom = s.Classroom,
            HardPinned = s.HardPinned,
        };

        // --- Hour settings ----------------------------------------------------------------

        /// <summary>
        /// A detached copy of the profile's settings, safe for a page to bind to and edit. The
        /// property getter hands out the live object every grid reads, so never edit that in place.
        /// </summary>
        public SchoolSettings CloneSettings() => CloneSettings(Settings);

        /// <summary>
        /// The suggested values behind a preset button, loaded but <b>not</b> saved — the Settings
        /// page fills its form with these and the user decides whether to keep them.
        /// </summary>
        public static SchoolSettings PresetSettings(SettingsProfile profile) => SettingsSelector.Load(profile);

        /// <summary>
        /// Store edited settings on the active profile. They go into the run-state blob, so they are
        /// persisted per profile and travel in an exported profile bundle like everything else there.
        /// </summary>
        /// <param name="basedOn">
        /// The preset the values came from, recorded so the Generate page can show and restore it.
        /// </param>
        public void SaveSettings(SchoolSettings settings, SettingsProfile? basedOn = null)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                _runState.Settings = CloneSettings(settings);
                if (basedOn is not null)
                {
                    _runState.SettingsProfile = basedOn.Value;
                }

                _repo.SaveRunState(_activeProfileId, _runState);
            }

            RaiseChanged();
        }

        /// <summary>Remember the Generate page selections for this profile.</summary>
        public void SaveGenerateSelections(SettingsProfile profile, ExcelFormat format)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                _runState.SettingsProfile = profile;
                _runState.ExcelFormat = format;
                _repo.SaveRunState(_activeProfileId, _runState);
            }
        }

        // --- Initialization --------------------------------------------------------------

        private void EnsureInitialized()
        {
            if (_initialized)
            {
                return;
            }

            lock (_gate)
            {
                EnsureInitializedLocked();
            }
        }

        private void EnsureInitializedLocked()
        {
            if (_initialized)
            {
                return;
            }

            _profiles = _repo.ListProfiles();
            if (_profiles.Count == 0)
            {
                var def = _repo.CreateProfile("Default");
                _profiles = _repo.ListProfiles();
                _activeProfileId = def.Id;
            }
            else
            {
                _activeProfileId = _profiles[0].Id;
            }

            _initialized = true;
            LoadActive(_activeProfileId);
        }

        // Loads the given profile (catalog + run state + schedule) into memory. Caller holds _gate.
        private void LoadActive(int profileId)
        {
            _activeProfileId = profileId;

            var loaded = _repo.LoadProfile(profileId);
            SortData(loaded);
            _data = loaded;

            _runState = _repo.LoadRunState(profileId);
            RebuildActiveSchedule();

            SourcePath = null;
            UsingExcel = false;

            int total = loaded.Teachers.Count + loaded.Classes.Count + loaded.Subjects.Count;
            Source = total == 0
                ? new DataSourceInfo("source.profileEmpty", ActiveProfileName)
                : new DataSourceInfo(
                    "source.profileCounts",
                    ActiveProfileName,
                    loaded.Teachers.Count,
                    loaded.Classes.Count,
                    loaded.Subjects.Count);
        }

        // Rebuild the live Schedule from the run state's stored slots, linked to the current graph.
        private void RebuildActiveSchedule()
        {
            _activeSlots = BuildSlots(_data!, _runState.Slots);
            if (_activeSlots.Count == 0)
            {
                _activeSchedule = null;
                return;
            }

            _activeSchedule = new Schedule
            {
                TimeSlots = _activeSlots,
                RequiredClassSubjects = _data!.ClassSubjects.ToList(),
                CreatedAt = _runState.ScheduleCreatedAt ?? DateTime.Now,
                Score = _runState.ScheduleScore,
                IsValid = _runState.ScheduleIsValid,
                GenerationErrors = _runState.ScheduleErrors.ToList(),
            };
        }

        private void ResetScheduleRunState()
        {
            _runState.ScheduleCreatedAt = null;
            _runState.ScheduleScore = int.MaxValue;
            _runState.ScheduleIsValid = false;
            _runState.ScheduleErrors = new();
            _runState.Slots = new();
            _activeSchedule = null;
            _activeSlots = new();
        }

        // Drop any stored slots that reference a class/assignment no longer in the catalog (e.g.
        // after a teacher/class/subject/assignment was removed) and persist the cleaned run state.
        private void PruneScheduleForData()
        {
            var classIds = _data!.Classes.Select(c => c.Id).ToHashSet();
            var classSubjectIds = _data.ClassSubjects.Select(cs => cs.Id).ToHashSet();

            int before = _runState.Slots.Count;
            _runState.Slots.RemoveAll(s => !classIds.Contains(s.ClassId) || !classSubjectIds.Contains(s.ClassSubjectId));

            if (_runState.Slots.Count != before)
            {
                RebuildActiveSchedule();
                _repo.SaveRunState(_activeProfileId, _runState);
            }
        }

        private void RaiseChanged() => ActiveProfileChanged?.Invoke();

        // Write the in-memory catalog back to the active profile's rows.
        /// <param name="catalogEdited">
        /// True for a hand edit — which makes the profile's stored import warnings <b>stale</b>, so
        /// they are dropped: they describe the workbook this catalog was imported from, and once a
        /// person has changed the catalog they no longer describe anything the app can point at. (A
        /// user who deletes the subject a warning names must not keep being told about it; that is
        /// the whole reason this parameter exists.) False for the import itself, which has just
        /// written them.
        /// </param>
        private void PersistData(bool catalogEdited = true)
        {
            _repo.SaveProfileData(_activeProfileId, _data!);

            if (catalogEdited && _runState.ImportWarnings.Count > 0)
            {
                _runState.ImportWarnings.Clear();
                _repo.SaveRunState(_activeProfileId, _runState);
            }
        }

        private static List<TimeSlot> BuildSlots(GetData data, List<SlotState> slotStates)
        {
            var classById = data.Classes.ToDictionary(c => c.Id);
            var classSubjectById = data.ClassSubjects.ToDictionary(cs => cs.Id);

            var slots = new List<TimeSlot>();
            foreach (var s in slotStates)
            {
                if (!classById.TryGetValue(s.ClassId, out var classEntity) ||
                    !classSubjectById.TryGetValue(s.ClassSubjectId, out var classSubject))
                {
                    continue; // dangling reference — skip rather than crash
                }

                slots.Add(new TimeSlot
                {
                    Id = s.Id,
                    ClassId = s.ClassId,
                    Class = classEntity,
                    ClassSubjectId = s.ClassSubjectId,
                    ClassSubject = classSubject,
                    Day = (DayOfWeek)s.Day,
                    Hour = s.Hour,
                    Classroom = s.Classroom ?? string.Empty,
                    HardPinned = s.HardPinned,
                });
            }

            return slots;
        }

        private static SlotState ToSlotState(TimeSlot ts) => new()
        {
            Id = ts.Id,
            ClassId = ts.ClassId,
            ClassSubjectId = ts.ClassSubjectId,
            Day = (int)ts.Day,
            Hour = ts.Hour,
            Classroom = ts.Classroom,
            HardPinned = ts.HardPinned,
        };

        // --- Data sources ----------------------------------------------------------------

        /// <summary>
        /// Load an uploaded workbook as the active dataset.
        /// <para>
        /// <b>The profile that was active is left saved exactly as it is.</b> A workbook lands in a
        /// brand-new profile named after the file, and that one becomes active — so an import can
        /// never overwrite a catalog someone has been editing, and switching back to the old profile
        /// is all it takes to get it whole again. This mirrors
        /// <see cref="ImportProfileFromBundle"/>, which has always been additive.
        /// </para>
        /// <para>
        /// The one exception is an <b>empty</b> active profile: it has nothing to preserve, so the
        /// workbook fills it in place rather than leaving a stray empty profile behind. That keeps
        /// the first import after a fresh start — by far the common one — a single profile.
        /// </para>
        /// </summary>
        /// <returns>Which profile the workbook went into, and whether that profile is new.</returns>
        public async Task<ExcelImportOutcome> ImportFromExcelAsync(Stream stream, string fileName)
        {
            // GetData reads from a file path, so spool the upload to a temp file first.
            string extension = Path.GetExtension(fileName);
            string tempPath = Path.Combine(Path.GetTempPath(), $"schedulemaker-import-{Guid.NewGuid():N}{extension}");

            try
            {
                await using (var temp = File.Create(tempPath))
                {
                    await stream.CopyToAsync(temp);
                }

                // The profile's own settings decide which grades are afternoon classes, so the
                // import labels shifts the same way generation will read them.
                var loaded = new GetData(tempPath, CloneSettings());
                SortData(loaded);

                ExcelImportOutcome outcome;
                lock (_gate)
                {
                    EnsureInitializedLocked();

                    // Read before anything is replaced: whether there is a catalog worth keeping is
                    // the whole decision.
                    bool intoNewProfile = !IsCatalogEmpty(_data!);
                    if (intoNewProfile)
                    {
                        // Nothing is written to the outgoing profile — every edit was already
                        // persisted as it was made, so it is saved by simply being left alone.
                        var created = _repo.CreateProfileWithUniqueName(
                            Path.GetFileNameWithoutExtension(fileName));
                        _profiles = _repo.ListProfiles();
                        _activeProfileId = created.Id;

                        // A fresh profile starts on fresh run state; the outgoing profile keeps its
                        // own, schedule included.
                        _runState = new ProfileRunState();
                    }

                    _data = loaded;
                    SourcePath = fileName;
                    UsingExcel = true;
                    _runState.Settings = new SchoolSettings();
                    // Kept with the profile: this is the run's only record of what the import found,
                    // because generation reads the stored catalog and never the workbook again.
                    _runState.ImportWarnings = loaded.ImportWarnings.ToList();
                    Source = new DataSourceInfo("source.importedWorkbook", fileName);
                    ResetScheduleRunState();
                    PersistData(catalogEdited: false);
                    _repo.SaveRunState(_activeProfileId, _runState);
                    outcome = new ExcelImportOutcome(intoNewProfile, ActiveProfileName);
                }

                RaiseChanged();
                return outcome;
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }

        /// <summary>
        /// Whether a catalog holds nothing worth preserving. The same three counts
        /// <see cref="LoadActive"/> calls a profile empty by.
        /// </summary>
        private static bool IsCatalogEmpty(GetData data) =>
            data.Teachers.Count == 0 && data.Classes.Count == 0 && data.Subjects.Count == 0;

        /// <summary>
        /// Empty the active profile (catalog and schedule). No page calls this any more — the
        /// "Clean state" button was an unconfirmed way to wipe a profile in one click — but it is
        /// the only in-place empty there is, so it stays for the tests and for a future caller that
        /// asks first.
        /// </summary>
        public void Clean()
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                _data = CreateEmpty();
                SourcePath = null;
                UsingExcel = false;
                _runState.Settings = new SchoolSettings();
                _runState.ImportWarnings = new List<string>();
                Source = new DataSourceInfo("source.profileCleaned", ActiveProfileName);
                ResetScheduleRunState();
                PersistData();
                _repo.SaveRunState(_activeProfileId, _runState);
            }

            RaiseChanged();
        }

        private static GetData CreateEmpty()
        {
            var data = new GetData();
            data.Teachers.Clear();
            data.Classes.Clear();
            data.Subjects.Clear();
            data.ClassSubjects.Clear();
            return data;
        }

        // --- Mutations -------------------------------------------------------------------
        // These edit the in-memory model that the browse pages share and then write the whole
        // active profile back to SQLite. They keep the top-level lists and the navigation
        // collections (Teacher.ClassSubjects / Class.ClassSubjects) in sync so removals cascade to
        // the assignments that reference the deleted entity; removals also prune orphaned slots.

        /// <summary>
        /// Add a teacher. <paramref name="externalId"/> is the school's own identifier for them
        /// (<see cref="Teacher.ExternalId"/>) and is optional: blank, the default, means it was not
        /// given, which is also what an Excel import leaves behind. It is free text and not unique,
        /// and it is what decides where the new teacher lands in the catalog's order.
        /// </summary>
        public Teacher AddTeacher(string name, string? externalId = null)
        {
            Teacher teacher;
            lock (_gate)
            {
                EnsureInitializedLocked();
                teacher = new Teacher
                {
                    Id = NextId(_data!.Teachers.Select(t => t.Id)),
                    Name = name.Trim(),
                    ExternalId = externalId?.Trim() ?? string.Empty,
                };
                _data.Teachers.Add(teacher);
                SortData(_data);
                PersistData();
            }

            return teacher;
        }

        public void RemoveTeacher(int teacherId)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                var teacher = _data!.Teachers.FirstOrDefault(t => t.Id == teacherId);
                if (teacher is null)
                {
                    return;
                }

                RemoveAssignments(cs => cs.TeacherId == teacherId);
                _data.Teachers.Remove(teacher);
                PersistData();
                PruneScheduleForData();
            }

            RaiseChanged();
        }

        /// <param name="maxHoursPerDay">Most hours a day, or null for no limit (the default).</param>
        public Class AddClass(string name, string profile, bool isMorningShift, int? maxHoursPerDay)
        {
            Class classEntity;
            lock (_gate)
            {
                EnsureInitializedLocked();
                classEntity = new Class
                {
                    Id = NextId(_data!.Classes.Select(c => c.Id)),
                    Name = name.Trim(),
                    Profile = profile?.Trim() ?? string.Empty,
                    IsMorningShift = isMorningShift,
                    MaxHoursPerDay = maxHoursPerDay,
                };
                _data.Classes.Add(classEntity);
                SortData(_data);
                PersistData();
            }

            return classEntity;
        }

        public void RemoveClass(int classId)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                var classEntity = _data!.Classes.FirstOrDefault(c => c.Id == classId);
                if (classEntity is null)
                {
                    return;
                }

                RemoveAssignments(cs => cs.ClassId == classId);
                _data.Classes.Remove(classEntity);
                PersistData();
                PruneScheduleForData();
            }

            RaiseChanged();
        }

        // --- Blocked hours ---------------------------------------------------------------
        // Hours nobody may be scheduled into, with the reason typed by whoever blocked them. These
        // are catalog facts, not schedule annotations: they live on the teacher / class, survive
        // "Fresh schedule" and regeneration, and travel in an exported profile — which is the point,
        // since their whole job is to constrain the next generation. Both engines honour them (see
        // TeacherRestrictionHelper), so a block is HARD under Legacy *and* OR-Tools — unlike a
        // manual pin, which only OR-Tools keeps.
        //
        // The two are stored in different coordinates on purpose: a teacher block spans both shifts
        // so it is a CLOCK HOUR, a class block belongs to one shift so it is a PERIOD index.
        //
        // These deliberately do NOT go through PersistData(): that rewrites every row of the
        // profile, which for a real school is several hundred inserts to store one JSON column.
        // Blocking is a fast, repeated gesture, so it writes the single row it actually changed
        // (SaveTeacherConstraints / SaveClassBlocks) — and raises no ActiveProfileChanged, because
        // nothing else depends on a block: the page repaints from its own click handler.

        /// <summary>Block one clock hour for a teacher. A duplicate block is ignored.</summary>
        /// <param name="display">
        /// Whether the block is printed in the generated timetable. Both kinds block equally — see
        /// <see cref="BlockedHourDisplay"/>.
        /// </param>
        public void BlockTeacherHour(
            int teacherId, DayOfWeek day, int clockHour, string? reason, BlockedHourDisplay display)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                var teacher = _data!.Teachers.FirstOrDefault(t => t.Id == teacherId);
                if (teacher is null || teacher.Restrictions.Any(rule => rule.Blocks(day, clockHour)))
                {
                    return;
                }

                teacher.Restrictions.Add(
                    TeacherRestrictionHelper.NoTeachingAt(day, clockHour, reason, display));
                _repo.SaveTeacherConstraints(_activeProfileId, teacher);
            }
        }

        /// <summary>
        /// Lift the block covering this teacher's clock hour. A restriction spanning several hours
        /// (an imported one, say) is removed whole — the editor's tooltip names the range it will
        /// clear so that is never a surprise.
        /// </summary>
        public void UnblockTeacherHour(int teacherId, DayOfWeek day, int clockHour)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                var teacher = _data!.Teachers.FirstOrDefault(t => t.Id == teacherId);
                if (teacher is null || teacher.Restrictions.RemoveAll(rule => rule.Blocks(day, clockHour)) == 0)
                {
                    return;
                }

                _repo.SaveTeacherConstraints(_activeProfileId, teacher);
            }
        }

        /// <summary>Block one period for a class. A duplicate block is ignored.</summary>
        /// <param name="display">
        /// Whether the block is printed in the generated timetable. Both kinds block equally — see
        /// <see cref="BlockedHourDisplay"/>.
        /// </param>
        public void BlockClassPeriod(
            int classId, DayOfWeek day, int period, string? reason, BlockedHourDisplay display)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                var classEntity = _data!.Classes.FirstOrDefault(c => c.Id == classId);
                if (classEntity is null || classEntity.BlockedSlots.Any(slot => slot.Blocks(day, period)))
                {
                    return;
                }

                classEntity.BlockedSlots.Add(new ClassBlockedSlot
                {
                    Day = day,
                    Period = period,
                    Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
                    Display = display,
                });
                _repo.SaveClassBlocks(_activeProfileId, classEntity);
            }
        }

        /// <summary>Lift the block on this class's period.</summary>
        public void UnblockClassPeriod(int classId, DayOfWeek day, int period)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                var classEntity = _data!.Classes.FirstOrDefault(c => c.Id == classId);
                if (classEntity is null || classEntity.BlockedSlots.RemoveAll(slot => slot.Blocks(day, period)) == 0)
                {
                    return;
                }

                _repo.SaveClassBlocks(_activeProfileId, classEntity);
            }
        }

        /// <summary>
        /// Mark (or unmark) the restriction covering this teacher's clock hour as hard-pinned, so the
        /// editor asks before lifting it. <b>The block itself is unaffected</b> — it is HARD either
        /// way; see <see cref="TeacherRestriction.HardPinned"/>. A restriction spanning several hours
        /// is pinned whole, the same way <see cref="UnblockTeacherHour"/> lifts it whole.
        /// </summary>
        public void SetTeacherBlockPin(int teacherId, DayOfWeek day, int clockHour, bool hardPinned)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                var teacher = _data!.Teachers.FirstOrDefault(t => t.Id == teacherId);
                var covering = teacher?.Restrictions.Where(rule => rule.Blocks(day, clockHour)).ToList();
                if (teacher is null || covering is null || covering.Count == 0)
                {
                    return;
                }

                foreach (var rule in covering)
                {
                    rule.HardPinned = hardPinned;
                }

                _repo.SaveTeacherConstraints(_activeProfileId, teacher);
            }
        }

        /// <summary>
        /// Mark (or unmark) this class's blocked period as hard-pinned. <b>The block itself is
        /// unaffected</b> — see <see cref="ClassBlockedSlot.HardPinned"/>.
        /// </summary>
        public void SetClassBlockPin(int classId, DayOfWeek day, int period, bool hardPinned)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                var classEntity = _data!.Classes.FirstOrDefault(c => c.Id == classId);
                var block = classEntity?.BlockedSlots.FirstOrDefault(slot => slot.Blocks(day, period));
                if (classEntity is null || block is null)
                {
                    return;
                }

                block.HardPinned = hardPinned;
                _repo.SaveClassBlocks(_activeProfileId, classEntity);
            }
        }

        /// <param name="maxHoursPerDay">Most hours a day, or null for no limit (the default).</param>
        public Subject AddSubject(
            string name, int? maxHoursPerDay, int minConsecutiveHours, bool preferDistributed)
        {
            Subject subject;
            lock (_gate)
            {
                EnsureInitializedLocked();
                subject = new Subject
                {
                    Id = NextId(_data!.Subjects.Select(s => s.Id)),
                    Name = name.Trim(),
                    MaxHoursPerDay = maxHoursPerDay,
                    MinConsecutiveHours = minConsecutiveHours,
                    PreferDistributedSchedule = preferDistributed,
                };
                _data.Subjects.Add(subject);
                SortData(_data);
                PersistData();
            }

            return subject;
        }

        public void RemoveSubject(int subjectId)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                var subject = _data!.Subjects.FirstOrDefault(s => s.Id == subjectId);
                if (subject is null)
                {
                    return;
                }

                RemoveAssignments(cs => cs.SubjectId == subjectId);
                _data.Subjects.Remove(subject);
                PersistData();
                PruneScheduleForData();
            }

            RaiseChanged();
        }

        /// <summary>
        /// Links a teacher to a class + subject for a number of weekly hours. The new
        /// <see cref="ClassSubject"/> is registered in every navigation collection so the
        /// Classes and Subjects pages immediately reflect it. Returns null if any id is unknown.
        /// <para>
        /// <paramref name="classroom"/> is the room the lesson is taught in — the hand-typed twin of
        /// the workbook's <c>Sali</c> column, and the same shape: one room, or several separated by
        /// <c>,</c> when the subject's groups run at once in more than one. Blank is not the same as
        /// a room, and is stored as null: <c>ClassroomHelper</c> books nothing for a lesson whose
        /// catalog does not say where it is, so no room clash can refuse it and every export prints
        /// a synthetic placeholder label instead.
        /// </para>
        /// </summary>
        public ClassSubject? AddAssignment(
            int teacherId, int classId, int subjectId, int hoursPerWeek, string? classroom = null)
        {
            ClassSubject assignment;
            lock (_gate)
            {
                EnsureInitializedLocked();
                var teacher = _data!.Teachers.FirstOrDefault(t => t.Id == teacherId);
                var classEntity = _data.Classes.FirstOrDefault(c => c.Id == classId);
                var subject = _data.Subjects.FirstOrDefault(s => s.Id == subjectId);

                if (teacher is null || classEntity is null || subject is null)
                {
                    return null;
                }

                assignment = new ClassSubject
                {
                    Id = NextId(_data.ClassSubjects.Select(cs => cs.Id)),
                    TeacherId = teacherId,
                    ClassId = classId,
                    SubjectId = subjectId,
                    Teacher = teacher,
                    Class = classEntity,
                    Subject = subject,
                    NumberOfHoursPerWeek = Math.Max(1, hoursPerWeek),
                    PreferredClassroom = NormalizeRoom(classroom),
                };

                _data.ClassSubjects.Add(assignment);
                teacher.ClassSubjects.Add(assignment);
                classEntity.ClassSubjects.Add(assignment);
                SortData(_data);
                PersistData();
            }

            return assignment;
        }

        public void RemoveAssignment(int assignmentId)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                RemoveAssignments(cs => cs.Id == assignmentId);
                PersistData();
                PruneScheduleForData();
            }

            RaiseChanged();
        }

        private void RemoveAssignments(Func<ClassSubject, bool> predicate)
        {
            var doomed = _data!.ClassSubjects.Where(predicate).ToList();

            foreach (var assignment in doomed)
            {
                assignment.Class?.ClassSubjects.Remove(assignment);
                assignment.Teacher?.ClassSubjects.Remove(assignment);
                _data.ClassSubjects.Remove(assignment);
            }
        }

        // --- Editing a teacher in place -------------------------------------------------------
        // The Teachers page's Edit action: a teacher's name, and each assignment's weekly hours and
        // room. Changing an assignment's class or subject is not an edit — remove it and add another.
        //
        // Cutting hours is the one edit that reaches the board. When an assignment's weekly hours
        // drop below what is already placed on the timetable, the board is trimmed at once, so it
        // never claims more hours than the catalog grants. The cut consumes the assignment's
        // UNPLACED hours first (they cost nothing), and only the remainder is taken off the board —
        // unpinned hours before hard-pinned ones, and within each group the latest in the week first
        // (Friday before Monday, the last period of a day before the earlier ones). A hard pin is a
        // promise about a cell (TimeSlot.HardPinned), so it is the last thing to go and the preview
        // counts it separately; the page asks before saving whenever anything would be removed.
        // Raising the hours never touches the board. The generation-time guard in
        // ScheduleGenerationService.BuildBoardPins still covers a board some other path has outgrown
        // (a bundle import, a snapshot restored after a cut).

        /// <summary>
        /// What <see cref="UpdateAssignment"/> would take off the board for a new weekly-hour count:
        /// how many of the assignment's hours are on the board, how many of those would be removed,
        /// and how many of the removed ones are hard-pinned. Read-only — the page shows it before it
        /// saves, and it is only ever non-zero when the hours go <i>down</i>.
        /// </summary>
        public readonly record struct AssignmentHourCut(int PlacedHours, int HoursToRemove, int PinnedToRemove);

        /// <summary>Rename a teacher. A blank name is refused and nothing is written.</summary>
        /// <returns>False when the teacher is unknown or the name is blank.</returns>
        public bool RenameTeacher(int teacherId, string name) => UpdateTeacher(teacherId, name, externalId: null);

        /// <summary>
        /// Edit a teacher's head in place: the name and the school's own identifier for them
        /// (<see cref="Teacher.ExternalId"/>). A blank <b>name</b> is refused and nothing is
        /// written; when neither value changes nothing is written either. The id is the first sort
        /// key of every teacher list (<see cref="TeacherComparer"/>), so a change re-sorts the
        /// catalog. Any text is accepted, several teachers may share one, and — unlike the name —
        /// <b>blank is a legitimate value</b>, meaning "not given": pass <c>""</c> to clear an id
        /// and <c>null</c> to leave whatever is there alone (which is all
        /// <see cref="RenameTeacher"/> does).
        /// </summary>
        /// <returns>False when the teacher is unknown or the name is blank.</returns>
        public bool UpdateTeacher(int teacherId, string name, string? externalId)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                var teacher = _data!.Teachers.FirstOrDefault(t => t.Id == teacherId);
                string trimmed = name?.Trim() ?? string.Empty;
                if (teacher is null || trimmed.Length == 0)
                {
                    return false;
                }

                string identifier = externalId?.Trim() ?? teacher.ExternalId;
                if (string.Equals(teacher.Name, trimmed, StringComparison.Ordinal)
                    && string.Equals(teacher.ExternalId, identifier, StringComparison.Ordinal))
                {
                    return true;
                }

                teacher.Name = trimmed;
                teacher.ExternalId = identifier;
                SortData(_data);
                PersistData();
            }

            RaiseChanged();
            return true;
        }

        /// <summary>
        /// Preview of the hours <see cref="UpdateAssignment"/> would remove from the board if this
        /// assignment's weekly hours became <paramref name="hoursPerWeek"/>. Nothing is removed for
        /// an unknown assignment, for hours that are not going down, or when the unplaced hours
        /// absorb the whole cut.
        /// </summary>
        public AssignmentHourCut DescribeAssignmentHourCut(int assignmentId, int hoursPerWeek)
        {
            lock (_gate)
            {
                EnsureInitializedLocked();
                var assignment = _data!.ClassSubjects.FirstOrDefault(cs => cs.Id == assignmentId);
                return assignment is null
                    ? new AssignmentHourCut(0, 0, 0)
                    : DescribeCutLocked(assignment, hoursPerWeek);
            }
        }

        /// <summary>
        /// Change an assignment's weekly hours and room in place. Hours below 1 are refused — zero
        /// would mean "remove the assignment", and <see cref="RemoveAssignment"/> already is that.
        /// The room is normalised the way <see cref="AddAssignment"/> normalises it (trimmed, blank
        /// stored as null). When the new hours are fewer than the hours already on the board, the
        /// excess is taken off the board by the policy above and the schedule is rebuilt — the caller
        /// is expected to have shown <see cref="DescribeAssignmentHourCut"/> and asked first.
        /// Nothing is written when neither the catalog nor the board changes.
        /// </summary>
        /// <returns>False when the assignment is unknown or the hours are below 1.</returns>
        public bool UpdateAssignment(int assignmentId, int hoursPerWeek, string? classroom)
        {
            bool changed;
            lock (_gate)
            {
                EnsureInitializedLocked();
                var assignment = _data!.ClassSubjects.FirstOrDefault(cs => cs.Id == assignmentId);
                if (assignment is null || hoursPerWeek < 1)
                {
                    return false;
                }

                // Decided against the catalog as it stands, before the hours change under it.
                var cut = DescribeCutLocked(assignment, hoursPerWeek);
                string? room = NormalizeRoom(classroom);
                bool catalogChanged =
                    assignment.NumberOfHoursPerWeek != hoursPerWeek ||
                    !string.Equals(assignment.PreferredClassroom, room, StringComparison.Ordinal);

                if (catalogChanged)
                {
                    assignment.NumberOfHoursPerWeek = hoursPerWeek;
                    assignment.PreferredClassroom = room;
                    SortData(_data);
                    PersistData();
                }

                if (cut.HoursToRemove > 0)
                {
                    // By reference, never by SlotState.Id: every generated lesson carries Id 0.
                    foreach (var slot in ChooseSlotsToRemove(PlacedSlots(assignment.Id), cut.HoursToRemove))
                    {
                        _runState.Slots.Remove(slot);
                    }

                    RebuildActiveSchedule();
                    _repo.SaveRunState(_activeProfileId, _runState);
                }

                changed = catalogChanged || cut.HoursToRemove > 0;
            }

            if (changed)
            {
                RaiseChanged();
            }

            return true;
        }

        // Caller holds _gate. The cut only ever applies when the hours go DOWN: a board holding more
        // hours than the catalog grants through some other path is the generation guard's business,
        // and raising the hours must never remove anything.
        private AssignmentHourCut DescribeCutLocked(ClassSubject assignment, int hoursPerWeek)
        {
            var placed = PlacedSlots(assignment.Id);
            if (hoursPerWeek < 1 || hoursPerWeek >= assignment.NumberOfHoursPerWeek)
            {
                return new AssignmentHourCut(placed.Count, 0, 0);
            }

            // The unplaced hours absorb the cut first, so only what the board holds beyond the new
            // count has to go: max(0, placed − new), whatever the old count was.
            int hoursToRemove = Math.Max(0, placed.Count - hoursPerWeek);
            var doomed = ChooseSlotsToRemove(placed, hoursToRemove);
            return new AssignmentHourCut(placed.Count, hoursToRemove, doomed.Count(slot => slot.HardPinned));
        }

        private List<SlotState> PlacedSlots(int assignmentId) =>
            _runState.Slots.Where(slot => slot.ClassSubjectId == assignmentId).ToList();

        /// <summary>
        /// The removal order: unpinned before hard-pinned, and within each the latest in the week
        /// first — Friday before Monday, and the last period of a day before the earlier ones.
        /// <c>SlotState.Day</c> is a <c>DayOfWeek</c> (Monday 1 … Friday 5), so descending is the
        /// end of the week first.
        /// </summary>
        private static List<SlotState> ChooseSlotsToRemove(IEnumerable<SlotState> placed, int count) =>
            placed
                .OrderBy(slot => slot.HardPinned ? 1 : 0)
                .ThenByDescending(slot => slot.Day)
                .ThenByDescending(slot => slot.Hour)
                .Take(count)
                .ToList();

        // ---- Default ordering --------------------------------------------------------------
        // Classes are ordered "naturally" (9A before 10A); names are split into a leading grade
        // number and a section so the numeric part sorts as a number, not as text.
        public static readonly IComparer<string> ClassNameComparer = Comparer<string>.Create((a, b) =>
        {
            var (gradeA, sectionA) = SplitClassName(a);
            var (gradeB, sectionB) = SplitClassName(b);
            int byGrade = gradeA.CompareTo(gradeB);
            return byGrade != 0 ? byGrade : string.Compare(sectionA, sectionB, StringComparison.OrdinalIgnoreCase);
        });

        // Teachers are ordered by the school's own identifier first (Teacher.ExternalId — the
        // ones with none come first; numeric ids sort by value, so 2 before 10) and by name within
        // one id, since several teachers may share it. The rule itself lives on the domain model,
        // because the Excel exporters order their teacher sheets by it too and the engine project
        // cannot see this one; this is only the name the web app knows it by. SortData keeps
        // Data.Teachers in it, and a page that sorts a teacher list of its own must sort with
        // this, never by name alone.
        public static readonly IComparer<Teacher> TeacherComparer = Teacher.ByExternalIdThenName;

        private static (int Grade, string Section) SplitClassName(string? name)
        {
            name ??= string.Empty;
            string digits = new string(name.TakeWhile(char.IsDigit).ToArray());
            int grade = int.TryParse(digits, out int parsed) ? parsed : int.MaxValue;
            return (grade, name.Substring(digits.Length));
        }

        // Keeps every list in the canonical order: teachers by external id then name (a change to
        // either re-sorts, which is why every mutator that touches them calls this),
        // classes/subjects alphabetically and each class-subject assignment by Class name, then
        // Subject, then Teacher, then hours.
        private static void SortData(GetData data)
        {
            data.Teachers.Sort(TeacherComparer);
            data.Classes.Sort((a, b) => ClassNameComparer.Compare(a.Name, b.Name));
            data.Subjects.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

            SortAssignments(data.ClassSubjects);
            foreach (var classEntity in data.Classes)
            {
                SortAssignments(classEntity.ClassSubjects);
            }

            foreach (var teacher in data.Teachers)
            {
                SortAssignments(teacher.ClassSubjects);
            }
        }

        private static void SortAssignments(List<ClassSubject> assignments)
        {
            assignments.Sort((a, b) =>
            {
                int byClass = ClassNameComparer.Compare(a.Class?.Name, b.Class?.Name);
                if (byClass != 0)
                {
                    return byClass;
                }

                int bySubject = string.Compare(a.Subject?.Name, b.Subject?.Name, StringComparison.OrdinalIgnoreCase);
                if (bySubject != 0)
                {
                    return bySubject;
                }

                int byTeacher = string.Compare(a.Teacher?.Name, b.Teacher?.Name, StringComparison.OrdinalIgnoreCase);
                if (byTeacher != 0)
                {
                    return byTeacher;
                }

                return a.NumberOfHoursPerWeek.CompareTo(b.NumberOfHoursPerWeek);
            });
        }

        /// <summary>
        /// A hand-typed room list as the catalog stores one: trimmed, and null when blank. Null and
        /// "" mean the same thing to <c>ClassroomHelper</c> — no room — but only null says so the
        /// way the importer does, and a stray "   " would otherwise read as a room name in exports.
        /// The separators are left as typed; <c>ClassroomHelper.SplitRooms</c> is what parses them.
        /// </summary>
        private static string? NormalizeRoom(string? classroom)
        {
            string trimmed = classroom?.Trim() ?? string.Empty;
            return trimmed.Length == 0 ? null : trimmed;
        }

        private static int NextId(IEnumerable<int> existingIds)
        {
            int max = 0;
            foreach (int id in existingIds)
            {
                if (id > max)
                {
                    max = id;
                }
            }

            return max + 1;
        }
    }
}
