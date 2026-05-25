namespace ProiectOrarV2.Algorithm.ConstraintScheduling.Randomization
{
    internal class ScheduleSearchRandomizer
    {
        private readonly Random _random;

        public ScheduleSearchRandomizer(bool enabled = true, int? seed = null)
        {
            Enabled = enabled;
            _random = new Random(seed ?? Random.Shared.Next());
        }

        public bool Enabled { get; }

        public IEnumerable<T> Shuffle<T>(IEnumerable<T> items)
        {
            if (!Enabled)
            {
                return items.ToList();
            }

            return items
                .Select(item => new { Item = item, Sort = _random.Next() })
                .OrderBy(item => item.Sort)
                .Select(item => item.Item)
                .ToList();
        }

        public IReadOnlyList<DayOfWeek> ShuffleDays(IEnumerable<DayOfWeek> days)
        {
            return Shuffle(days).ToList();
        }

        public IEnumerable<T> ShuffleWithinPriority<T, TPriority>(
            IEnumerable<T> items,
            Func<T, TPriority> prioritySelector,
            IComparer<TPriority>? priorityComparer = null)
        {
            priorityComparer ??= Comparer<TPriority>.Default;

            if (!Enabled)
            {
                return items.OrderBy(prioritySelector, priorityComparer).ToList();
            }

            return items
                .Select(item => new
                {
                    Item = item,
                    Priority = prioritySelector(item),
                    RandomSort = _random.Next()
                })
                .OrderBy(item => item.Priority, priorityComparer)
                .ThenBy(item => item.RandomSort)
                .Select(item => item.Item)
                .ToList();
        }
    }
}
