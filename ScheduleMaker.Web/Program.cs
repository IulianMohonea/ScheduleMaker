using Microsoft.EntityFrameworkCore;
using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Import;
using ScheduleMaker.Web.Data;
using ScheduleMaker.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddServerSideBlazor();

// SQLite store for the saved datasets ("Profiles"), kept in the user's local app data so it
// survives rebuilds and clutters neither the repo nor the output folder.
string dataDir = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScheduleMaker");
Directory.CreateDirectory(dataDir);
string dbPath = Path.Combine(dataDir, "schedulemaker.db");

builder.Services.AddDbContextFactory<SchoolMakerDbContext>(options =>
    options.UseSqlite($"Data Source={dbPath}"));
builder.Services.AddSingleton<ProfileRepository>();

// The scheduling engine keeps its selections in static RuntimeSchoolSettings, so a single
// generation service per app is the natural fit for this local, single-user tool.
builder.Services.AddSingleton<ScheduleGenerationService>();
builder.Services.AddSingleton<SchoolDataService>();
builder.Services.AddSingleton<ScheduleStateService>();

// The one deliberately non-singleton service: UI language and light/dark theme belong to whoever is
// looking at the page, are stored in a cookie on that browser, and never reach the profile database
// — so scoped (one instance per Blazor circuit), not shared like the data services.
builder.Services.AddScoped<UiPreferences>();

var app = builder.Build();

// Create the database schema on first run. EnsureCreated is enough for this local single-user
// tool; switch to EF migrations if the schema later needs to evolve in place.
using (var scope = app.Services.CreateScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<SchoolMakerDbContext>>();
    using var db = factory.CreateDbContext();
    db.Database.EnsureCreated();

    // EnsureCreated does nothing to a database that already exists, so a property added to an
    // entity would break every read of that table until the file was deleted. This adds the
    // columns that appeared since, keeping saved profiles.
    SchemaUpgrade.Apply(db);
}

app.UseStaticFiles();
app.UseRouting();

// Download the active profile as a portable JSON bundle. A plain GET the browser saves as an
// attachment keeps this free of JS interop, and the Blazor page the link sits on stays put.
app.MapGet("/api/profile/export", (HttpContext http, SchoolDataService data, bool? includeSchedule) =>
{
    var bundle = data.ExportActiveProfile(includeSchedule ?? true);
    // The profile keeps changing as the user edits, so never let the browser reuse an old download.
    http.Response.Headers.CacheControl = "no-store";
    return Results.File(bundle.ToBytes(), "application/json", bundle.SuggestedFileName());
});

// The active profile's catalog as an INPUT workbook — the two summary sheets exactly as the Excel
// import reads them — so a catalog edited in the app can be taken to Excel and imported back. It is
// read off the live profile at request time, never off a workbook on disk. An empty catalog is not a
// 404: it downloads a headers-only template, which is a useful thing to start filling in.
app.MapGet("/api/profile/export/workbook", (HttpContext http, SchoolDataService data) =>
{
    byte[] workbook = new ExcelScheduleDataWorkbookWriter().Build(data.Data);

    // The catalog keeps changing as the user edits, so never let the browser reuse an old download.
    http.Response.Headers.CacheControl = "no-store";
    return Results.File(
        workbook,
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ExcelScheduleDataWorkbookWriter.SuggestedFileName(data.ActiveProfileName));
});

// The schedule being viewed, in the "Orar Unirea" layout, as one CSV per sheet in a zip. CSV has
// no sheets, so the ten worksheets become ten files. Same plain-GET download the profile export
// uses, which keeps the button an <a> and leaves the Blazor page it sits on untouched.
app.MapGet("/api/schedule/export/unirea-csv", (
    HttpContext http, ScheduleStateService scheduleState, SchoolDataService data) =>
{
    var schedule = scheduleState.Current;
    if (schedule is null || schedule.TimeSlots.Count == 0)
    {
        // The button is inert without a schedule, so this is only reachable by typing the URL.
        return Results.NotFound();
    }

    // The settings the schedule was built with, exactly as the Schedule page reads them: they carry
    // the period-to-clock-hour mapping the whole layout is addressed by.
    var exporter = new UnireaCsvExporter(scheduleState.Settings ?? data.Settings);
    byte[] archive = exporter.BuildZip(schedule, data.Data.Classes.ToList());

    // The schedule keeps changing as the user edits, so never let the browser reuse an old download.
    http.Response.Headers.CacheControl = "no-store";
    return Results.File(archive, "application/zip", UnireaCsvExporter.SuggestedZipFileName());
});

// The same schedule as a real workbook: ten styled worksheets in one .xlsx. CSV cannot carry
// styling — every value centred, the merges, the grid borders — so the two downloads sit side by
// side rather than one replacing the other.
app.MapGet("/api/schedule/export/unirea-xlsx", (
    HttpContext http, ScheduleStateService scheduleState, SchoolDataService data) =>
{
    var schedule = scheduleState.Current;
    if (schedule is null || schedule.TimeSlots.Count == 0)
    {
        // The button is inert without a schedule, so this is only reachable by typing the URL.
        return Results.NotFound();
    }

    var exporter = new UnireaScheduleExporter(scheduleState.Settings ?? data.Settings);
    byte[] workbook = exporter.BuildWorkbook(schedule, data.Data.Classes.ToList());

    // The schedule keeps changing as the user edits, so never let the browser reuse an old download.
    http.Response.Headers.CacheControl = "no-store";
    return Results.File(
        workbook,
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        UnireaScheduleExporter.SuggestedFileName());
});

app.MapBlazorHub();
app.MapFallbackToPage("/_Host");

app.Run();
