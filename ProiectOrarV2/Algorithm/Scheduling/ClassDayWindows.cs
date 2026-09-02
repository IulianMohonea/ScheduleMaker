using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.Scheduling
{
    /// <summary>
    /// Every class's day window, worked out once <b>before</b> anything is solved: its shift's window
    /// from <see cref="SchoolSettings.GetDayWindow"/>, widened to hold any hour a human has already
    /// pinned that class into.
    /// </summary>
    /// <remarks>
    /// <para>The shift's first hour is a <b>hard floor</b> — an afternoon class may not be taught
    /// before <see cref="SchoolSettings.AfternoonStartingHour"/> — and the objective then keeps the
    /// day at that hour unless a hard constraint forces it later (which is why the floor is a window
    /// bound and the lateness is a price, not an equality).</para>
    /// <para>The pins are read here because they are the one thing that moves a floor: a lesson a
    /// human placed at 08:30 for an afternoon class says that class is there at 08:30, and a floor
    /// that refused it would turn an instruction into an unsatisfiable model.</para>
    /// <para>Everything downstream reads this: the block domains, the daily-load cap, the occupancy
    /// variables, the no-holes rule and the day-start price all see one consistent window per class.</para>
    /// </remarks>
    public sealed class ClassDayWindows
    {
        private readonly Dictionary<int, ClassDayWindow> _windowByClassId;
        private readonly SchoolSettings _settings;

        private ClassDayWindows(Dictionary<int, ClassDayWindow> windowByClassId, SchoolSettings settings)
        {
            _windowByClassId = windowByClassId;
            _settings = settings;
        }

        public static ClassDayWindows Build(
            IEnumerable<Class> classes,
            SchoolSettings settings,
            IReadOnlyList<FixedAssignment> fixedAssignments)
        {
            var windows = new Dictionary<int, ClassDayWindow>();
            foreach (var classEntity in classes)
            {
                windows[classEntity.Id] = settings.GetDayWindow(classEntity);
            }

            foreach (var pin in fixedAssignments)
            {
                int classId = pin.ClassSubject.ClassId;
                if (windows.TryGetValue(classId, out var window))
                {
                    windows[classId] = window.Widened(pin.Period);
                }
            }

            return new ClassDayWindows(windows, settings);
        }

        /// <summary>
        /// The window for a class — its settings window when the class was not part of the run this
        /// was built for, so a caller never has to check.
        /// </summary>
        public ClassDayWindow For(Class classEntity)
        {
            return _windowByClassId.TryGetValue(classEntity.Id, out var window)
                ? window
                : _settings.GetDayWindow(classEntity);
        }


    }
}
