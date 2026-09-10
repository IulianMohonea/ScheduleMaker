using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Models;

namespace ScheduleMaker.Web.Data
{
    /// <summary>
    /// Translates between the SQLite rows and the in-memory <see cref="GetData"/> object graph the
    /// rest of the app works with. Saves are whole-profile delete-and-reinsert inside a transaction;
    /// data sizes are tiny (a school = dozens of rows), so this stays simple and avoids change
    /// tracking. The returned <see cref="GetData"/> is unsorted — callers apply their canonical order.
    /// </summary>
    public class ProfileRepository
    {
        private readonly IDbContextFactory<SchoolMakerDbContext> _contextFactory;

        public ProfileRepository(IDbContextFactory<SchoolMakerDbContext> contextFactory)
        {
            _contextFactory = contextFactory;
        }

        // --- Profile management ----------------------------------------------------------

        public List<DataProfileEntity> ListProfiles()
        {
            using var db = _contextFactory.CreateDbContext();
            return db.Profiles.AsNoTracking().OrderBy(p => p.Name).ToList();
        }

        public DataProfileEntity CreateProfile(string name, string? description = null)
        {
            using var db = _contextFactory.CreateDbContext();
            var now = DateTime.Now;
            var profile = new DataProfileEntity
            {
                Name = string.IsNullOrWhiteSpace(name) ? "Untitled" : name.Trim(),
                Description = description,
                CreatedAt = now,
                UpdatedAt = now,
                RunStateJson = Serialize(new ProfileRunState()),
            };
            db.Profiles.Add(profile);
            db.SaveChanges();
            return profile;
        }

        /// <summary>
        /// Create a profile under a name that may well be taken already — a workbook's file name,
        /// say — deduplicated exactly the way a profile-file import is ("Date_Reale" becomes
        /// "Date_Reale (2)"). <see cref="CreateProfile"/> keeps the name it is handed, because there
        /// the user typed it and silently renaming it would be a surprise.
        /// </summary>
        public DataProfileEntity CreateProfileWithUniqueName(string? requestedName)
        {
            string name;
            using (var db = _contextFactory.CreateDbContext())
            {
                name = UniqueName(db, requestedName);
            }

            return CreateProfile(name);
        }

        public void RenameProfile(int profileId, string name)
        {
            using var db = _contextFactory.CreateDbContext();
            var profile = db.Profiles.Find(profileId);
            if (profile is null)
            {
                return;
            }

            profile.Name = string.IsNullOrWhiteSpace(name) ? profile.Name : name.Trim();
            profile.UpdatedAt = DateTime.Now;
            db.SaveChanges();
        }

        public void DeleteProfile(int profileId)
        {
            using var db = _contextFactory.CreateDbContext();
            DeleteRows(db, profileId);
            var profile = db.Profiles.Find(profileId);
            if (profile is not null)
            {
                db.Profiles.Remove(profile);
            }

            db.SaveChanges();
        }

        /// <summary>Create a copy of an existing profile (data + slots) under a new name.</summary>
        public DataProfileEntity DuplicateProfile(int sourceProfileId, string newName)
        {
            using var db = _contextFactory.CreateDbContext();
            var now = DateTime.Now;
            var source = db.Profiles.AsNoTracking().FirstOrDefault(p => p.Id == sourceProfileId);
            var copy = new DataProfileEntity
            {
                Name = string.IsNullOrWhiteSpace(newName) ? "Copy" : newName.Trim(),
                CreatedAt = now,
                UpdatedAt = now,
                RunStateJson = source?.RunStateJson ?? Serialize(new ProfileRunState()),
            };
            db.Profiles.Add(copy);
            db.SaveChanges(); // assigns copy.Id

            int target = copy.Id;

            db.Teachers.AddRange(db.Teachers.AsNoTracking().Where(t => t.ProfileId == sourceProfileId)
                .Select(t => new TeacherEntity
                {
                    ProfileId = target, Id = t.Id, Name = t.Name, ExternalId = t.ExternalId, IsLocked = t.IsLocked,
                    UnavailableDaysJson = t.UnavailableDaysJson, UnavailableHoursJson = t.UnavailableHoursJson,
                    RestrictionsJson = t.RestrictionsJson,
                }).ToList());

            db.Classes.AddRange(db.Classes.AsNoTracking().Where(c => c.ProfileId == sourceProfileId)
                .Select(c => new ClassEntity
                {
                    ProfileId = target, Id = c.Id, Name = c.Name, Profile = c.Profile,
                    IsMorningShift = c.IsMorningShift, MaxHoursPerDay = c.MaxHoursPerDay,
                    BlockedSlotsJson = c.BlockedSlotsJson,
                }).ToList());

            db.Subjects.AddRange(db.Subjects.AsNoTracking().Where(s => s.ProfileId == sourceProfileId)
                .Select(s => new SubjectEntity
                {
                    ProfileId = target, Id = s.Id, Name = s.Name, MaxHoursPerDay = s.MaxHoursPerDay,
                    MinConsecutiveHours = s.MinConsecutiveHours, PreferDistributedSchedule = s.PreferDistributedSchedule,
                }).ToList());

            db.ClassSubjects.AddRange(db.ClassSubjects.AsNoTracking().Where(cs => cs.ProfileId == sourceProfileId)
                .Select(cs => new ClassSubjectEntity
                {
                    ProfileId = target, Id = cs.Id, ClassId = cs.ClassId, SubjectId = cs.SubjectId,
                    TeacherId = cs.TeacherId, NumberOfHoursPerWeek = cs.NumberOfHoursPerWeek,
                    ParallelGroupId = cs.ParallelGroupId, SharedLessonGroupId = cs.SharedLessonGroupId,
                    SynchronizedScheduleGroupId = cs.SynchronizedScheduleGroupId, DisplayAlias = cs.DisplayAlias,
                    PreferredClassroom = cs.PreferredClassroom, ScheduledHours = cs.ScheduledHours,
                }).ToList());

            db.SaveChanges();
            return copy;
        }

        // --- Portable export / import ----------------------------------------------------

        /// <summary>
        /// Read a profile out as a portable <see cref="ProfileBundle"/>. With
        /// <paramref name="includeSchedule"/> false the hour settings and Generate choices still
        /// travel, but the timetable and its snapshots are left behind so the file carries only the
        /// inputs.
        /// </summary>
        public ProfileBundle ExportProfile(int profileId, bool includeSchedule)
        {
            using var db = _contextFactory.CreateDbContext();
            var profile = db.Profiles.AsNoTracking().FirstOrDefault(p => p.Id == profileId)
                ?? throw new InvalidOperationException("That profile no longer exists.");

            var runState = (Deserialize<ProfileRunState>(profile.RunStateJson) ?? new ProfileRunState()).Repaired();
            if (!includeSchedule)
            {
                runState.ScheduleLabel = null;
                runState.ScheduleCreatedAt = null;
                runState.ScheduleScore = int.MaxValue;
                runState.ScheduleIsValid = false;
                runState.ScheduleErrors = new();
                runState.Slots = new();
                runState.Snapshots = new();
            }

            var bundle = new ProfileBundle
            {
                ExportedAt = DateTime.Now,
                Name = profile.Name,
                Description = profile.Description,
                RunState = runState,
                Teachers = db.Teachers.AsNoTracking().Where(t => t.ProfileId == profileId).ToList(),
                Classes = db.Classes.AsNoTracking().Where(c => c.ProfileId == profileId).ToList(),
                Subjects = db.Subjects.AsNoTracking().Where(s => s.ProfileId == profileId).ToList(),
                ClassSubjects = db.ClassSubjects.AsNoTracking().Where(cs => cs.ProfileId == profileId).ToList(),
            };

            StampProfileId(bundle, 0);
            return bundle;
        }

        /// <summary>
        /// Create a new profile from a bundle and return it. Existing profiles are never touched; a
        /// name already in use gets a "(2)" suffix rather than merging into it.
        /// </summary>
        public DataProfileEntity ImportProfileAsNew(ProfileBundle bundle)
        {
            using var db = _contextFactory.CreateDbContext();
            using var tx = db.Database.BeginTransaction();

            var now = DateTime.Now;
            var profile = new DataProfileEntity
            {
                Name = UniqueName(db, bundle.Name),
                Description = bundle.Description,
                CreatedAt = now,
                UpdatedAt = now,
                RunStateJson = Serialize(bundle.RunState.Repaired()),
            };
            db.Profiles.Add(profile);
            db.SaveChanges(); // assigns profile.Id

            InsertRows(db, profile.Id, bundle);
            db.SaveChanges();
            tx.Commit();
            return profile;
        }

        /// <summary>Replace an existing profile's rows and run state with a bundle's contents.</summary>
        public void ImportProfileInto(int profileId, ProfileBundle bundle)
        {
            using var db = _contextFactory.CreateDbContext();
            using var tx = db.Database.BeginTransaction();

            var profile = db.Profiles.Find(profileId);
            if (profile is null)
            {
                return;
            }

            DeleteRows(db, profileId);
            InsertRows(db, profileId, bundle);
            profile.RunStateJson = Serialize(bundle.RunState.Repaired());
            profile.UpdatedAt = DateTime.Now;
            db.SaveChanges();
            tx.Commit();
        }

        // Queue a bundle's rows for insertion under the given profile. Duplicate ids inside one
        // section would break the (ProfileId, Id) key, so the first row of each id wins — a
        // hand-edited file cannot take the app down.
        private static void InsertRows(SchoolMakerDbContext db, int profileId, ProfileBundle bundle)
        {
            StampProfileId(bundle, profileId);
            db.Teachers.AddRange(DistinctById(bundle.Teachers, t => t.Id));
            db.Classes.AddRange(DistinctById(bundle.Classes, c => c.Id));
            db.Subjects.AddRange(DistinctById(bundle.Subjects, s => s.Id));
            db.ClassSubjects.AddRange(DistinctById(bundle.ClassSubjects, cs => cs.Id));
        }

        private static void StampProfileId(ProfileBundle bundle, int profileId)
        {
            foreach (var teacher in bundle.Teachers)
            {
                teacher.ProfileId = profileId;
            }

            foreach (var classEntity in bundle.Classes)
            {
                classEntity.ProfileId = profileId;
            }

            foreach (var subject in bundle.Subjects)
            {
                subject.ProfileId = profileId;
            }

            foreach (var assignment in bundle.ClassSubjects)
            {
                assignment.ProfileId = profileId;
            }
        }

        private static List<T> DistinctById<T>(List<T> rows, Func<T, int> id)
        {
            var seen = new HashSet<int>();
            return rows.Where(row => seen.Add(id(row))).ToList();
        }

        // "Draft" becomes "Draft (2)" when the name is taken, so an import is always additive.
        private static string UniqueName(SchoolMakerDbContext db, string? requested)
        {
            string baseName = string.IsNullOrWhiteSpace(requested) ? "Imported profile" : requested.Trim();
            var taken = db.Profiles.AsNoTracking().Select(p => p.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (!taken.Contains(baseName))
            {
                return baseName;
            }

            for (int suffix = 2; ; suffix++)
            {
                string candidate = $"{baseName} ({suffix})";
                if (!taken.Contains(candidate))
                {
                    return candidate;
                }
            }
        }

        // --- Load ------------------------------------------------------------------------

        /// <summary>
        /// Build a fresh <see cref="GetData"/> graph from the stored rows for a profile, wiring the
        /// navigation collections (Teacher/Class ↔ ClassSubject). Caller sorts afterwards.
        /// </summary>
        public GetData LoadProfile(int profileId)
        {
            using var db = _contextFactory.CreateDbContext();

            var data = new GetData();
            data.Teachers.Clear();
            data.Classes.Clear();
            data.Subjects.Clear();
            data.ClassSubjects.Clear();

            foreach (var t in db.Teachers.AsNoTracking().Where(t => t.ProfileId == profileId))
            {
                data.Teachers.Add(new Teacher
                {
                    Id = t.Id,
                    Name = t.Name,
                    ExternalId = t.ExternalId,
                    IsLocked = t.IsLocked,
                    UnavailableDays = Deserialize<List<DayOfWeek>>(t.UnavailableDaysJson) ?? new(),
                    UnavailableHours = Deserialize<List<int>>(t.UnavailableHoursJson) ?? new(),
                    Restrictions = Deserialize<List<TeacherRestriction>>(t.RestrictionsJson) ?? new(),
                });
            }

            foreach (var c in db.Classes.AsNoTracking().Where(c => c.ProfileId == profileId))
            {
                data.Classes.Add(new Class
                {
                    Id = c.Id,
                    Name = c.Name,
                    Profile = c.Profile,
                    IsMorningShift = c.IsMorningShift,
                    MaxHoursPerDay = c.MaxHoursPerDay,
                    BlockedSlots = Deserialize<List<ClassBlockedSlot>>(c.BlockedSlotsJson) ?? new(),
                });
            }

            foreach (var s in db.Subjects.AsNoTracking().Where(s => s.ProfileId == profileId))
            {
                data.Subjects.Add(new Subject
                {
                    Id = s.Id,
                    Name = s.Name,
                    MaxHoursPerDay = s.MaxHoursPerDay,
                    MinConsecutiveHours = s.MinConsecutiveHours,
                    PreferDistributedSchedule = s.PreferDistributedSchedule,
                });
            }

            var teacherById = data.Teachers.ToDictionary(t => t.Id);
            var classById = data.Classes.ToDictionary(c => c.Id);
            var subjectById = data.Subjects.ToDictionary(s => s.Id);

            foreach (var cs in db.ClassSubjects.AsNoTracking().Where(cs => cs.ProfileId == profileId))
            {
                if (!teacherById.TryGetValue(cs.TeacherId, out var teacher) ||
                    !classById.TryGetValue(cs.ClassId, out var classEntity) ||
                    !subjectById.TryGetValue(cs.SubjectId, out var subject))
                {
                    continue; // dangling reference — skip rather than crash
                }

                var assignment = new ClassSubject
                {
                    Id = cs.Id,
                    ClassId = cs.ClassId,
                    SubjectId = cs.SubjectId,
                    TeacherId = cs.TeacherId,
                    Class = classEntity,
                    Subject = subject,
                    Teacher = teacher,
                    NumberOfHoursPerWeek = cs.NumberOfHoursPerWeek,
                    ParallelGroupId = cs.ParallelGroupId,
                    SharedLessonGroupId = cs.SharedLessonGroupId,
                    SynchronizedScheduleGroupId = cs.SynchronizedScheduleGroupId,
                    DisplayAlias = cs.DisplayAlias,
                    PreferredClassroom = cs.PreferredClassroom,
                    ScheduledHours = cs.ScheduledHours,
                };

                data.ClassSubjects.Add(assignment);
                teacher.ClassSubjects.Add(assignment);
                classEntity.ClassSubjects.Add(assignment);
            }

            return data;
        }

        /// <summary>Load the per-profile run state (settings, Generate choices, schedule).</summary>
        public ProfileRunState LoadRunState(int profileId)
        {
            using var db = _contextFactory.CreateDbContext();
            var profile = db.Profiles.AsNoTracking().FirstOrDefault(p => p.Id == profileId);
            return (Deserialize<ProfileRunState>(profile?.RunStateJson) ?? new ProfileRunState()).Repaired();
        }

        // --- Save ------------------------------------------------------------------------

        // The two writers below exist because SaveProfileData below is a whole-profile
        // delete-and-reinsert. That is fine for the edits it was written for — adding a teacher, a
        // class, a subject — which a person makes one at a time by typing. It is badly wrong for an
        // edit that only touches one JSON column on one row and that the user repeats quickly:
        // rewriting several hundred rows per click made blocking an hour take seconds and flood the
        // console with DELETE/INSERT statements. Blocked hours therefore save through these, one
        // SELECT and one UPDATE, the same way a schedule edit only rewrites the run-state blob.

        /// <summary>
        /// Write one teacher's constraint columns (unavailable days/hours, restrictions) and nothing
        /// else. A teacher no longer in the profile is a no-op, not an error.
        /// </summary>
        public void SaveTeacherConstraints(int profileId, Teacher teacher)
        {
            using var db = _contextFactory.CreateDbContext();
            var row = db.Teachers.FirstOrDefault(t => t.ProfileId == profileId && t.Id == teacher.Id);
            if (row is null)
            {
                return;
            }

            row.UnavailableDaysJson = Serialize(teacher.UnavailableDays);
            row.UnavailableHoursJson = Serialize(teacher.UnavailableHours);
            row.RestrictionsJson = Serialize(teacher.Restrictions);
            db.SaveChanges();
        }

        /// <summary>
        /// Write one class's blocked-periods column and nothing else. A class no longer in the
        /// profile is a no-op, not an error.
        /// </summary>
        public void SaveClassBlocks(int profileId, Class classEntity)
        {
            using var db = _contextFactory.CreateDbContext();
            var row = db.Classes.FirstOrDefault(c => c.ProfileId == profileId && c.Id == classEntity.Id);
            if (row is null)
            {
                return;
            }

            row.BlockedSlotsJson = Serialize(classEntity.BlockedSlots);
            db.SaveChanges();
        }

        /// <summary>Replace all teacher/class/subject/assignment rows for a profile.</summary>
        public void SaveProfileData(int profileId, GetData data)
        {
            using var db = _contextFactory.CreateDbContext();
            using var tx = db.Database.BeginTransaction();

            db.Teachers.RemoveRange(db.Teachers.Where(t => t.ProfileId == profileId));
            db.Classes.RemoveRange(db.Classes.Where(c => c.ProfileId == profileId));
            db.Subjects.RemoveRange(db.Subjects.Where(s => s.ProfileId == profileId));
            db.ClassSubjects.RemoveRange(db.ClassSubjects.Where(cs => cs.ProfileId == profileId));
            db.SaveChanges();

            db.Teachers.AddRange(data.Teachers.Select(t => new TeacherEntity
            {
                ProfileId = profileId,
                Id = t.Id,
                Name = t.Name,
                ExternalId = t.ExternalId,
                IsLocked = t.IsLocked,
                UnavailableDaysJson = Serialize(t.UnavailableDays),
                UnavailableHoursJson = Serialize(t.UnavailableHours),
                RestrictionsJson = Serialize(t.Restrictions),
            }));

            db.Classes.AddRange(data.Classes.Select(c => new ClassEntity
            {
                ProfileId = profileId,
                Id = c.Id,
                Name = c.Name,
                Profile = c.Profile,
                IsMorningShift = c.IsMorningShift,
                MaxHoursPerDay = c.MaxHoursPerDay,
                BlockedSlotsJson = Serialize(c.BlockedSlots),
            }));

            db.Subjects.AddRange(data.Subjects.Select(s => new SubjectEntity
            {
                ProfileId = profileId,
                Id = s.Id,
                Name = s.Name,
                MaxHoursPerDay = s.MaxHoursPerDay,
                MinConsecutiveHours = s.MinConsecutiveHours,
                PreferDistributedSchedule = s.PreferDistributedSchedule,
            }));

            db.ClassSubjects.AddRange(data.ClassSubjects.Select(cs => new ClassSubjectEntity
            {
                ProfileId = profileId,
                Id = cs.Id,
                ClassId = cs.ClassId,
                SubjectId = cs.SubjectId,
                TeacherId = cs.TeacherId,
                NumberOfHoursPerWeek = cs.NumberOfHoursPerWeek,
                ParallelGroupId = cs.ParallelGroupId,
                SharedLessonGroupId = cs.SharedLessonGroupId,
                SynchronizedScheduleGroupId = cs.SynchronizedScheduleGroupId,
                DisplayAlias = cs.DisplayAlias,
                PreferredClassroom = cs.PreferredClassroom,
                ScheduledHours = cs.ScheduledHours,
            }));

            db.SaveChanges();
            TouchProfile(db, profileId);
            tx.Commit();
        }

        /// <summary>Persist the per-profile run state (settings, Generate choices, schedule).</summary>
        public void SaveRunState(int profileId, ProfileRunState state)
        {
            using var db = _contextFactory.CreateDbContext();
            var profile = db.Profiles.Find(profileId);
            if (profile is null)
            {
                return;
            }

            profile.RunStateJson = Serialize(state);
            profile.UpdatedAt = DateTime.Now;
            db.SaveChanges();
        }

        private static void TouchProfile(SchoolMakerDbContext db, int profileId)
        {
            var profile = db.Profiles.Find(profileId);
            if (profile is not null)
            {
                profile.UpdatedAt = DateTime.Now;
                db.SaveChanges();
            }
        }

        private static void DeleteRows(SchoolMakerDbContext db, int profileId)
        {
            db.Teachers.RemoveRange(db.Teachers.Where(t => t.ProfileId == profileId));
            db.Classes.RemoveRange(db.Classes.Where(c => c.ProfileId == profileId));
            db.Subjects.RemoveRange(db.Subjects.Where(s => s.ProfileId == profileId));
            db.ClassSubjects.RemoveRange(db.ClassSubjects.Where(cs => cs.ProfileId == profileId));
            db.SaveChanges();
        }

        private static string Serialize<T>(T value) => JsonSerializer.Serialize(value);

        private static T? Deserialize<T>(string? json) =>
            string.IsNullOrWhiteSpace(json) ? default : JsonSerializer.Deserialize<T>(json);
    }
}
