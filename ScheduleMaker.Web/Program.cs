using ProiectOrarV2.Algorithm.Settings;
using ScheduleMaker.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddServerSideBlazor();

// The scheduling engine keeps its selections in static RuntimeSchoolSettings, so a single
// generation service per app is the natural fit for this local, single-user tool.
builder.Services.AddSingleton<ScheduleGenerationService>();
builder.Services.AddSingleton<SchoolDataService>();
builder.Services.AddSingleton<ScheduleStateService>();

var app = builder.Build();

app.UseStaticFiles();
app.UseRouting();

app.MapBlazorHub();
app.MapFallbackToPage("/_Host");

app.Run();
