using Microsoft.EntityFrameworkCore;

namespace ScheduleMaker.Web.Data
{
    /// <summary>
    /// SQLite-backed store for the saved datasets ("Profiles"). Resolved through an
    /// <see cref="IDbContextFactory{TContext}"/> so the singleton services can open short-lived
    /// contexts on demand (a DbContext is not thread-safe).
    /// </summary>
    public class SchoolMakerDbContext : DbContext
    {
        public SchoolMakerDbContext(DbContextOptions<SchoolMakerDbContext> options) : base(options)
        {
        }

        public DbSet<DataProfileEntity> Profiles => Set<DataProfileEntity>();
        public DbSet<TeacherEntity> Teachers => Set<TeacherEntity>();
        public DbSet<ClassEntity> Classes => Set<ClassEntity>();
        public DbSet<SubjectEntity> Subjects => Set<SubjectEntity>();
        public DbSet<ClassSubjectEntity> ClassSubjects => Set<ClassSubjectEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // Profiles own the surrogate key; everything else uses the app-assigned domain id,
            // scoped within a profile via a composite (ProfileId, Id) key.
            modelBuilder.Entity<DataProfileEntity>().HasKey(e => e.Id);

            modelBuilder.Entity<TeacherEntity>(e =>
            {
                e.HasKey(t => new { t.ProfileId, t.Id });
                e.Property(t => t.Id).ValueGeneratedNever();
            });

            modelBuilder.Entity<ClassEntity>(e =>
            {
                e.HasKey(c => new { c.ProfileId, c.Id });
                e.Property(c => c.Id).ValueGeneratedNever();
            });

            modelBuilder.Entity<SubjectEntity>(e =>
            {
                e.HasKey(s => new { s.ProfileId, s.Id });
                e.Property(s => s.Id).ValueGeneratedNever();
            });

            modelBuilder.Entity<ClassSubjectEntity>(e =>
            {
                e.HasKey(cs => new { cs.ProfileId, cs.Id });
                e.Property(cs => cs.Id).ValueGeneratedNever();
            });
        }
    }
}
