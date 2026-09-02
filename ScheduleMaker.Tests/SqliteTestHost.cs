using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ScheduleMaker.Web.Data;
using ScheduleMaker.Web.Services;

namespace ScheduleMaker.Tests;

/// <summary>
/// The web app's singleton services wired over a throwaway SQLite file — the same registrations
/// <c>Program.cs</c> makes, minus the web host. Each test gets its own database, so nothing here
/// can touch the real <c>%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db</c>.
/// </summary>
internal sealed class SqliteTestHost : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly string _databasePath;

    public SqliteTestHost()
    {
        _databasePath = TempWorkbook.NewPath(".db");

        var services = new ServiceCollection();
        services.AddDbContextFactory<SchoolMakerDbContext>(options =>
            options.UseSqlite($"Data Source={_databasePath}"));
        services.AddSingleton<ProfileRepository>();
        services.AddSingleton<SchoolDataService>();
        services.AddSingleton<ScheduleStateService>();
        services.AddSingleton<ScheduleGenerationService>();
        _provider = services.BuildServiceProvider();

        using var db = _provider.GetRequiredService<IDbContextFactory<SchoolMakerDbContext>>().CreateDbContext();
        db.Database.EnsureCreated();
        SchemaUpgrade.Apply(db);   // same two steps Program.cs runs
    }

    /// <summary>The database file, for tests that need to reshape it behind the app's back.</summary>
    public string DatabasePath => _databasePath;

    public SchoolMakerDbContext CreateDbContext() =>
        _provider.GetRequiredService<IDbContextFactory<SchoolMakerDbContext>>().CreateDbContext();

    public ProfileRepository Repository => _provider.GetRequiredService<ProfileRepository>();

    public SchoolDataService Data => _provider.GetRequiredService<SchoolDataService>();

    public ScheduleGenerationService Generation => _provider.GetRequiredService<ScheduleGenerationService>();

    public ScheduleStateService State => _provider.GetRequiredService<ScheduleStateService>();

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        try
        {
            if (File.Exists(_databasePath))
            {
                File.Delete(_databasePath);
            }
        }
        catch (IOException)
        {
            // A leftover temp file is not worth failing a test over.
        }
    }
}
