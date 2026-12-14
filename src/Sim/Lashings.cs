namespace DeepWater.Sim;

public enum LashingState { Tight, Working, Parted }

/// <summary>A deck stack that the sea can get at: where it is, which deck cells wash against it, how worn its lashings are.</summary>
public sealed class StackLashing
{
    public StackLashing(int bay, int row, List<(int Cell, double Nx, double Nz)> faces)
    {
        Bay = bay;
        Row = row;
        Faces = faces;
    }

    public int Bay { get; }
    public int Row { get; }
    public List<(int Cell, double Nx, double Nz)> Faces { get; }
    /// <summary>0 = as lashed in port, 1 = the lashing rods and twistlocks have let go.</summary>
    public double Wear { get; set; }
    /// <summary>The last step's load from the water against the stack, N.</summary>
    public double Load { get; set; }
    /// <summary>The state last reported in a <see cref="LashingEvent"/>.</summary>
    public LashingState Reported { get; set; }
    public LashingState State => Wear >= 1 ? LashingState.Parted : Wear >= Lashings.WorkingAt ? LashingState.Working : LashingState.Tight;
}

/// <summary>Something that happened to the deck cargo this step.</summary>
public readonly record struct LashingEvent(int Bay, int Row, LashingState State, IReadOnlyList<(Slot Slot, Box Box)> Lost);

/// <summary>
/// Container lashings on the foredeck under green water. Each exposed stack (the outer rows, and the
/// front of a bay where there's a gap ahead of it) feels the water that piles up against its bottom
/// tier once it climbs above the hatch cover the stack stands on (see <see cref="FaceLoad"/>).
///
/// Lashings are rated for a load; above it they stretch, and every second spent over the rating
/// wears them in proportion to the overload. Roll makes it worse: the stack is already leaning on
/// its lashings. Worn past <see cref="WorkingAt"/> they're "working" (visibly loose, and the bosun
/// will tell you); worn through, the stack goes: the twistlocks shear, the whole deck stack falls over the
/// side, and its neighbour inboard takes a knock.
///
/// It's a game model with honest shapes (loads like a wave on a wall, damage like fatigue), tuned so
/// that a storm taken at full speed costs boxes and the same storm at reduced speed doesn't.
/// </summary>
public sealed class Lashings
{
    // Game numbers, tuned against this deck-water model rather than taken from a lashing manual: the
    // coarse grid understates the peak loads of a real green sea about as much as these understate
    // real lashing gear. LashingTests holds the result: a storm at full speed costs boxes, slowing down doesn't.
    public const double Rating = 15_000;      // N on a stack before its lashings stretch
    public const double Endurance = 1.2;      // s at double the rating to wear them through
    public const double WorkingAt = 0.45;     // wear at which they're visibly loose
    public const double KnockOn = 0.35;       // wear a collapsing stack adds to the one inboard of it
    private const double RollLean = 0.35;     // rad of roll at which half the rating is spent holding the stack up

    private readonly List<StackLashing> _stacks = new();

    public Lashings(DeckWater water)
    {
        for (int bay = 0; bay < Foredeck.Bays; bay++)
            for (int row = 0; row < Foredeck.Rows; row++)
            {
                if (!Foredeck.StackAllowed(bay, row)) continue;
                var faces = Foredeck.ExposedFaces(water, bay, row);
                if (faces.Count > 0) _stacks.Add(new StackLashing(bay, row, faces));
            }
    }

    public IReadOnlyList<StackLashing> Stacks => _stacks;
    public int BoxesLost { get; private set; }

    /// <summary>Back to as-lashed (a new port, a loaded save).</summary>
    public void Relash()
    {
        foreach (var s in _stacks) (s.Wear, s.Reported) = (0, LashingState.Tight);
    }

    /// <summary>
    /// Push (N per metre of face) on the boxes from water <paramref name="depth"/> deep on deck running
    /// into them at <paramref name="inflow"/> m/s. Water running into a wall piles up against it: by the
    /// momentum balance for a bore reflecting off a wall, to a height R with ρgR²/2 = ρgh²/2 + ρhv².
    /// Only what's above the hatch cover, which the boxes stand on, pushes on the boxes.
    /// </summary>
    public static double FaceLoad(double depth, double inflow)
    {
        if (depth < 0.05) return 0; // a wet film, however fast, has nothing behind it
        double g = SeaFrame.Gravity;
        inflow = Math.Min(inflow, 15);
        double piled = Math.Sqrt(depth * depth + 2 * depth * inflow * inflow / g);
        double h = piled - Foredeck.HatchAboveDeck;
        return h <= 0 ? 0 : 1025 * g * h * h / 2;
    }

    /// <summary>
    /// Load the stacks from the water on deck and wear their lashings; a stack that lets go loses its
    /// upper deck tiers from <paramref name="cargo"/>. Returns what changed state.
    /// </summary>
    public List<LashingEvent> Step(DeckWater water, CargoPlan cargo, double roll, double dt)
    {
        var events = new List<LashingEvent>();
        if (dt <= 0) return events;
        foreach (var s in _stacks)
        {
            int deckTiers = cargo.Stack(s.Bay, s.Row).Count - cargo.HoldTiers;
            if (s.Reported == LashingState.Parted || deckTiers < 1) { s.Load = 0; continue; }

            double load = 0;
            foreach (var (c, nx, nz) in s.Faces)
            {
                // Water running into the face (against its outward normal) hits it; water running away doesn't.
                double inflow = Math.Max(0, -(water.FlowX[c] * nx + water.FlowY[c] * nz));
                load += FaceLoad(water.Depth[c], inflow) * water.Cell;
            }
            s.Load = load;

            // Rolling towards the open side leans the whole stack on the same lashings.
            double rating = Rating * (1 - 0.5 * Math.Min(1.5, Math.Abs(roll) / RollLean) * Math.Min(1, deckTiers / 4.0));
            if (load > rating) s.Wear = Math.Min(1, s.Wear + (load / rating - 1) * dt / Endurance);
            if (s.State == s.Reported) continue;
            s.Reported = s.State;
            events.Add(new LashingEvent(s.Bay, s.Row, s.State, s.State == LashingState.Parted ? Collapse(s, cargo) : Array.Empty<(Slot, Box)>()));
        }
        return events;
    }

    private List<(Slot Slot, Box Box)> Collapse(StackLashing s, CargoPlan cargo)
    {
        var lost = new List<(Slot, Box)>();
        while (cargo.Stack(s.Bay, s.Row).Count > cargo.HoldTiers)
        {
            int tier = cargo.Stack(s.Bay, s.Row).Count - 1;
            if (cargo.LiftTop(s.Bay, s.Row) is { } box) lost.Add((new Slot(s.Bay, s.Row, tier), box));
        }
        BoxesLost += lost.Count;

        // The falling boxes lean on the next stack in.
        int inboard = s.Row + Math.Sign((Foredeck.Rows - 1) / 2.0 - s.Row);
        foreach (var n in _stacks)
            if (n.Bay == s.Bay && n.Row == inboard && n.State != LashingState.Parted)
                n.Wear = Math.Min(0.99, n.Wear + KnockOn);
        return lost;
    }
}
