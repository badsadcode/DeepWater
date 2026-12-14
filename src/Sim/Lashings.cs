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
    /// <summary>How well this stack was lashed, 0.9–1.1: no two lashing gangs are the same.</summary>
    public double Quality { get; init; } = 1;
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
/// Container lashings on deck. Two things load them:
///
/// - Green water, on the foredeck stacks the sea can get at (the outer rows, and the front of a bay
///   where there's a gap ahead of it): the water that piles up against the bottom tier once it climbs
///   above the hatch cover the stack stands on (see <see cref="FaceLoad"/>).
/// - Rolling, on every deck stack: the sideways acceleration at the stack's centre of gravity,
///   g·sin φ from the heel plus φ''·r from the roll acceleration at height r above the roll axis,
///   against what lashings of that height are rated for (<see cref="RackingLimit"/>). Ordinary rolling
///   uses a fraction of it; a parametric roll past 25° or so uses all of it.
///
/// The two add up as a utilisation. Above 1 the lashings stretch, and every second spent there wears
/// them in proportion to the overload. Worn past <see cref="WorkingAt"/> they're "working" (visibly
/// loose, and the bosun will tell you); worn through, the stack goes: the twistlocks shear, the whole
/// deck stack falls over the side, and its neighbour inboard takes a knock. Only a stack with nothing
/// outboard of it on its side can go over the side (or one the sea reaches directly); the ones inside
/// it can be worn to the edge, and go when their turn comes. So a bad roll strips a bay from the
/// outside in.
///
/// It's a game model with honest shapes (loads like a wave on a wall and a pendulum on a spring,
/// damage like fatigue), tuned so that a storm taken at full speed costs boxes and the same storm at
/// reduced speed doesn't.
/// </summary>
public sealed class Lashings
{
    // Game numbers, tuned against this deck-water model rather than taken from a lashing manual: the
    // coarse grid understates the peak loads of a real green sea about as much as these understate
    // real lashing gear. LashingTests holds the result: a storm at full speed costs boxes, slowing down doesn't.
    public const double Rating = 15_000;      // N of green water on a stack before its lashings stretch
    public const double Endurance = 1.2;      // s at double the rating to wear them through
    public const double WorkingAt = 0.45;     // wear at which they're visibly loose
    public const double KnockOn = 0.35;       // wear a collapsing stack adds to the one inboard of it
    public const double InnerSupport = 0.8;   // a stack with neighbours outboard takes this share of the racking

    private readonly List<StackLashing> _stacks = new();

    public Lashings(DeckWater water)
    {
        for (int bay = 0; bay < Foredeck.Bays; bay++)
            for (int row = 0; row < Foredeck.Rows; row++)
            {
                if (!Foredeck.StackAllowed(bay, row)) continue;
                var faces = bay <= 2 ? Foredeck.ExposedFaces(water, bay, row) : new List<(int, double, double)>();
                _stacks.Add(new StackLashing(bay, row, faces) { Quality = 0.9 + 0.2 * new SeededRandom((ulong)(bay * 101 + row + 1)).NextDouble() });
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
    /// Sideways acceleration (in g) a stack of <paramref name="tiers"/> deck tiers is lashed for. Taller
    /// stacks have more leverage over the same lashing rods: about 36° of static heel for one high,
    /// 26° for six. Rolling adds the roll acceleration on top, so in practice they go at 25–30° of roll.
    /// </summary>
    public static double RackingLimit(int tiers) => 0.62 - 0.03 * Math.Max(1, tiers);

    /// <summary>
    /// Sideways acceleration (in g) at the centre of a deck stack <paramref name="tiers"/> high, at
    /// <paramref name="roll"/> rad with <paramref name="rollAcceleration"/> rad/s². The roll axis is
    /// taken at the waterline.
    /// </summary>
    public static double Racking(int tiers, double roll, double rollAcceleration)
    {
        double height = Foredeck.Hull.HatchTop - Foredeck.Hull.DesignDraft + tiers * 2.896 / 2;
        // Along the deck, to starboard: the slope of the deck, plus the d'Alembert force of the roll
        // acceleration. At the end of a swing the two add: she's heeled over and being flung back.
        return Math.Abs(SeaFrame.Gravity * Math.Sin(roll) - rollAcceleration * height) / SeaFrame.Gravity;
    }

    /// <summary>
    /// Load the stacks from the water on deck (null: none, e.g. under time compression) and the roll,
    /// and wear their lashings; a stack that lets go loses its deck tiers from <paramref name="cargo"/>.
    /// Returns what changed state.
    /// </summary>
    public List<LashingEvent> Step(DeckWater? water, CargoPlan cargo, double roll, double rollAcceleration, double dt)
    {
        var events = new List<LashingEvent>();
        if (dt <= 0) return events;
        foreach (var s in _stacks)
        {
            int deckTiers = cargo.Stack(s.Bay, s.Row).Count - cargo.HoldTiers;
            if (s.Reported == LashingState.Parted || deckTiers < 1) { s.Load = 0; continue; }

            double load = 0;
            if (water is not null)
                foreach (var (c, nx, nz) in s.Faces)
                {
                    // Water running into the face (against its outward normal) hits it; water running away doesn't.
                    double inflow = Math.Max(0, -(water.FlowX[c] * nx + water.FlowY[c] * nz));
                    load += FaceLoad(water.Depth[c], inflow) * water.Cell;
                }
            s.Load = load;

            bool outermost = Outermost(s, cargo);
            double racking = Racking(deckTiers, roll, rollAcceleration) / RackingLimit(deckTiers) * (outermost ? 1 : InnerSupport);
            double use = (load / Rating + racking) / s.Quality;
            if (use > 1)
            {
                // Only a stack that can fall clear (or that the sea is hitting) can be worn right through.
                double cap = outermost || load > 0 ? 1 : 0.99;
                s.Wear = Math.Max(s.Wear, Math.Min(cap, s.Wear + (use - 1) * dt / Endurance));
            }
            if (s.State == s.Reported) continue;
            s.Reported = s.State;
            events.Add(new LashingEvent(s.Bay, s.Row, s.State, s.State == LashingState.Parted ? Collapse(s, cargo) : Array.Empty<(Slot, Box)>()));
        }
        return events;
    }

    /// <summary>Nothing on deck outboard of this stack, on its side of the ship.</summary>
    private static bool Outermost(StackLashing s, CargoPlan cargo)
    {
        int centre = (Foredeck.Rows - 1) / 2;
        int step = s.Row < centre ? -1 : 1;
        for (int r = s.Row + step; r >= 0 && r < Foredeck.Rows; r += step)
            if (cargo.Stack(s.Bay, r).Count > cargo.HoldTiers) return false;
        return true;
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
