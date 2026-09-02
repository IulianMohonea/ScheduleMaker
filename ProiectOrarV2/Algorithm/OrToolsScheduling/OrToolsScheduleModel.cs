using Google.OrTools.Sat;
using ProiectOrarV2.Algorithm.Scheduling;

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

        /// <summary>
        /// Every room claim, keyed by (room, day, clock period, owner). A multi-room lesson claims
        /// exactly one of its rooms, so this is how the solution reader knows which one to stamp on
        /// the slot. Set by the builder; empty until then.
        /// </summary>
        public IReadOnlyDictionary<RoomClaimKey, BoolVar> RoomClaims { get; set; } =
            new Dictionary<RoomClaimKey, BoolVar>();

        // Problems found while building the model (e.g. a teacher with no feasible slot
        // for a required lesson). When non-empty the model is not worth solving.
        public List<string> BuildErrors { get; } = new List<string>();

        public bool HasErrors => BuildErrors.Count > 0;
    }

    /// <summary>
    /// Who holds which room when: one claim per (room, cell, owner), the owner being the combined
    /// lesson a lesson belongs to or else its class — whoever <c>ClassroomHelper.MayShareRoom</c>
    /// lets share a room raises one claim between them.
    /// </summary>
    internal readonly record struct RoomClaimKey(string Room, int Day, int ClockPeriod, string Owner);

    /// <summary>One candidate placement of a block at a given day and start period.</summary>
    internal sealed class BlockPlacement
    {
        public BlockPlacement(ScheduleBlock block, int dayIndex, int startPeriod, BoolVar variable)
        {
            Block = block;
            DayIndex = dayIndex;
            StartPeriod = startPeriod;
            Variable = variable;
        }

        public ScheduleBlock Block { get; }

        public int DayIndex { get; }

        public int StartPeriod { get; }

        public BoolVar Variable { get; }
    }
}
