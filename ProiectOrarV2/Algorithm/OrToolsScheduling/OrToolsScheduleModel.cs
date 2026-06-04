using Google.OrTools.Sat;

namespace ProiectOrarV2.Algorithm.OrToolsScheduling
{
    /// <summary>
    /// A built CP-SAT model plus the metadata needed to read solutions back, add
    /// no-good cuts between solves, and surface build-time problems.
    /// </summary>
    internal sealed class OrToolsScheduleModel
    {
        public CpModel Model { get; } = new CpModel();

        // Every block-start variable created, with the (day, start period) it represents.
        public List<BlockPlacement> Placements { get; } = new List<BlockPlacement>();

        // Problems found while building the model (e.g. a teacher with no feasible slot
        // for a required lesson). When non-empty the model is not worth solving.
        public List<string> BuildErrors { get; } = new List<string>();

        public bool HasErrors => BuildErrors.Count > 0;
    }

    /// <summary>One candidate placement of a block at a given day and start period.</summary>
    internal sealed class BlockPlacement
    {
        public BlockPlacement(OrToolsBlock block, int dayIndex, int startPeriod, BoolVar variable)
        {
            Block = block;
            DayIndex = dayIndex;
            StartPeriod = startPeriod;
            Variable = variable;
        }

        public OrToolsBlock Block { get; }

        public int DayIndex { get; }

        public int StartPeriod { get; }

        public BoolVar Variable { get; }
    }
}
