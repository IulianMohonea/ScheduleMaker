using Xunit;

// RuntimeSchoolSettings (and the rest of the statics in ProiectOrarV2.Algorithm.Settings) is
// process-wide mutable state that Schedule.GetConflicts, the exporters and the graders all read at
// call/construction time. Tests that set it would race each other across collections, so the whole
// assembly runs sequentially. It is cheap: nothing in here solves a timetable.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

// ---------------------------------------------------------------------------------------------
// SCOPE: these tests never run a scheduling engine.
//
// No EarlyFirstScheduleAlgorithm, no OrToolsScheduleAlgorithm, no ScheduleGenerator, no
// ScheduleGenerationService success path — a real solve takes minutes and routinely fails for
// reasons that have nothing to do with the change under test, which is exactly why CLAUDE.md
// forbids the --verify-*-generation console modes. What is covered instead is everything the
// engines sit between: the Excel import, the settings/period-vs-clock-hour rules, the conflict
// validator, the OrarFix pin reader, and the web app's profile store and services.
// ---------------------------------------------------------------------------------------------
