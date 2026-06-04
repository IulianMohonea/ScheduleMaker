namespace ProiectOrarV2.Algorithm.Settings
{
    /// <summary>
    /// Which scheduling engine to run.
    /// </summary>
    public enum AlgorithmChoice
    {
        // The original early-first backtracking search.
        Legacy = 1,

        // The Google OR-Tools CP-SAT constraint solver.
        Google = 2
    }
}
