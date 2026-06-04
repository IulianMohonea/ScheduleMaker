using ProiectOrarV2.Algorithm.ConstraintScheduling;
using ProiectOrarV2.Algorithm.OrToolsScheduling;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Creates the scheduling engine selected by the user.
    /// </summary>
    public static class ScheduleAlgorithmFactory
    {
        public static IScheduleAlgorithm Create(AlgorithmChoice choice)
        {
            return choice switch
            {
                AlgorithmChoice.Google => new OrToolsScheduleAlgorithm(),
                _ => new EarlyFirstScheduleAlgorithm()
            };
        }
    }
}
