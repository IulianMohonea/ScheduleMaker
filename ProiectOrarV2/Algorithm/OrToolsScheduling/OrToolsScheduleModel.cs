using Google.OrTools.Sat;
using ProiectOrarV2.Algorithm.FixedSchedule;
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

        /// <summary>
        /// One entry per HARD pin: the literal its "this lesson sits in this exact cell" constraint
        /// is enforced by, added to the model as a CP-SAT <b>assumption</b>, and the lesson it stands
        /// for. When a solve comes back infeasible the solver names the assumptions that suffice to
        /// prove it, and this is what turns those back into "9A/MAT (POP ANA) at Monday 10:30" — the
        /// pins that cannot all be kept, which is the one thing a person can act on.
        /// </summary>
        public List<PinAssumption> PinAssumptions { get; } = new List<PinAssumption>();

        // Problems found while building the model (e.g. a teacher with no feasible slot
        // for a required lesson). When non-empty the model is not worth solving.
        public List<string> BuildErrors { get; } = new List<string>();

        public bool HasErrors => BuildErrors.Count > 0;
    }

    /// <summary>The literal a pin's cell constraint is enforced by, and the pin it belongs to.</summary>
    internal sealed class PinAssumption
    {
        public PinAssumption(BoolVar literal, FixedAssignment pin)
        {
            Literal = literal;
            Pin = pin;
        }

        public BoolVar Literal { get; }

        public FixedAssignment Pin { get; }
    }

    /// <summary>
    /// Who holds which room when: one claim per (room, cell, owner), the owner being the class —
    /// whoever <c>ClassroomHelper.MayShareRoom</c> lets share a room raises one claim between them.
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
