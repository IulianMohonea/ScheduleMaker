using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Examples;

Console.WriteLine("=== SCHOOL SCHEDULE MANAGEMENT SYSTEM ===\n");

RuntimeSchoolSettings.Current = SettingsSelector.SelectFromConsole();
Console.WriteLine();

// Run the example demonstration
ScheduleExample.DemonstrateUsage();

Console.WriteLine("\n\n" + new string('=', 60));
Console.WriteLine("The Excel file has been created on your Desktop!");
Console.WriteLine("Open it to see the formatted timetables.");
Console.WriteLine(new string('=', 60));

Console.WriteLine("\n\nPress any key to exit...");
if (!Console.IsInputRedirected)
{
    Console.ReadKey();
}
