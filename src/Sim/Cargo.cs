namespace DeepWater.Sim;

/// <summary>A box. Destination is a port code (see Geo.Ports). Weight in tonnes, including the box.</summary>
public sealed record Box(string Id, string Destination, double WeightTonnes, bool Reefer = false, bool HighCube = true)
{
    public double Height => HighCube ? 2.896 : 2.591;
}

/// <summary>Where a container sits. Bay counts from the bow (0) aft; row from port (0) to starboard; tier from the bottom (0).</summary>
public readonly record struct Slot(int Bay, int Row, int Tier);

/// <summary>A container that will be in the way: it sits above <see cref="Buried"/> but leaves the ship later.</summary>
public readonly record struct Overstow(Box Blocker, Box Buried, Slot BlockerSlot, Slot BuriedSlot);

/// <summary>
/// The ship's stowage: stacks of containers per (bay, row). Positions are the single source of truth
/// for the ship's cargo: whoever moves a box (player crane, hired crew, a save file) goes through here,
/// so the Rotterdam box you buried in Gdańsk is still buried when you reach Rotterdam.
/// </summary>
public sealed class CargoPlan
{
    private readonly List<Box>[,] _stacks;

    public CargoPlan(int bays, int rows, int holdTiers, int deckTiers)
    {
        Bays = bays;
        Rows = rows;
        HoldTiers = holdTiers;
        DeckTiers = deckTiers;
        _stacks = new List<Box>[bays, rows];
        for (int b = 0; b < bays; b++)
            for (int r = 0; r < rows; r++)
                _stacks[b, r] = new List<Box>();
    }

    public int Bays { get; }
    public int Rows { get; }
    /// <summary>Tiers below the hatch covers. Tier indices below this are in the hold.</summary>
    public int HoldTiers { get; }
    public int DeckTiers { get; }
    public int MaxTiers => HoldTiers + DeckTiers;

    public IReadOnlyList<Box> Stack(int bay, int row) => _stacks[bay, row];

    public int Count
    {
        get
        {
            int n = 0;
            foreach (var s in _stacks) n += s.Count;
            return n;
        }
    }

    public IEnumerable<(Slot Slot, Box Box)> All()
    {
        for (int b = 0; b < Bays; b++)
            for (int r = 0; r < Rows; r++)
            {
                var s = _stacks[b, r];
                for (int t = 0; t < s.Count; t++)
                    yield return (new Slot(b, r, t), s[t]);
            }
    }

    public Slot? Find(string containerId)
    {
        foreach (var (slot, box) in All())
            if (box.Id == containerId) return slot;
        return null;
    }

    public bool CanPlace(int bay, int row) => _stacks[bay, row].Count < MaxTiers;

    /// <summary>
    /// What would go wrong if <paramref name="box"/> were placed on top of this stack: every container
    /// already in the stack that leaves the ship before <paramref name="box"/> does.
    /// The cargo plan shows this before the player commits the lift.
    /// </summary>
    public IReadOnlyList<Box> PreviewBuried(Box box, int bay, int row, IReadOnlyList<string> itinerary)
    {
        int mine = PortIndex(itinerary, box.Destination);
        return _stacks[bay, row].Where(c => PortIndex(itinerary, c.Destination) < mine).ToList();
    }

    public Slot Place(Box box, int bay, int row)
    {
        if (!CanPlace(bay, row)) throw new InvalidOperationException($"Stack {bay}/{row} is full");
        if (Find(box.Id) is { } existing) throw new InvalidOperationException($"{box.Id} is already aboard at {existing}");
        var s = _stacks[bay, row];
        s.Add(box);
        return new Slot(bay, row, s.Count - 1);
    }

    /// <summary>Lifts the top container off a stack. Containers come off the top or not at all.</summary>
    public Box? LiftTop(int bay, int row)
    {
        var s = _stacks[bay, row];
        if (s.Count == 0) return null;
        var box = s[^1];
        s.RemoveAt(s.Count - 1);
        return box;
    }

    /// <summary>Every case where a box leaving later sits above one leaving sooner.</summary>
    public IReadOnlyList<Overstow> FindOverstows(IReadOnlyList<string> itinerary)
    {
        var result = new List<Overstow>();
        for (int b = 0; b < Bays; b++)
            for (int r = 0; r < Rows; r++)
            {
                var s = _stacks[b, r];
                for (int low = 0; low < s.Count; low++)
                {
                    int lowPort = PortIndex(itinerary, s[low].Destination);
                    for (int high = low + 1; high < s.Count; high++)
                        if (PortIndex(itinerary, s[high].Destination) > lowPort)
                            result.Add(new Overstow(s[high], s[low], new Slot(b, r, high), new Slot(b, r, low)));
                }
            }
        return result;
    }

    /// <summary>Containers to discharge at a port, and how many other boxes must be shifted to reach them.</summary>
    public (List<(Slot Slot, Box Box)> Due, int Restows) DischargeList(string port, IReadOnlyList<string> itinerary)
    {
        var due = All().Where(x => x.Box.Destination == port).ToList();
        int restows = FindOverstows(itinerary).Where(o => o.Buried.Destination == port).Select(o => o.Blocker.Id).Distinct().Count();
        return (due, restows);
    }

    /// <summary>Unknown ports sort last: a box with nowhere to go is never in anyone's way.</summary>
    private static int PortIndex(IReadOnlyList<string> itinerary, string port)
    {
        for (int i = 0; i < itinerary.Count; i++)
            if (itinerary[i] == port) return i;
        return int.MaxValue;
    }

    /// <summary>A plausible departure load for testing and the first playable: lighter boxes higher, later ports lower.</summary>
    public static CargoPlan Generate(int bays, int rows, int holdTiers, int deckTiers, IReadOnlyList<string> itinerary, double fill, ulong seed,
        Func<int, int, bool>? stackAllowed = null)
    {
        var plan = new CargoPlan(bays, rows, holdTiers, deckTiers);
        var rng = new SeededRandom(seed);
        int id = 0;
        for (int b = 0; b < bays; b++)
            for (int r = 0; r < rows; r++)
            {
                // Lower stacks at the bow: the holds are full (the hull there is narrow, not empty), but the
                // deck stacks of the first bays step down towards the outer rows.
                double taper = b < 3 ? Math.Abs(r - (rows - 1) / 2.0) / (rows / 2.0) : 0;
                if (stackAllowed is not null && !stackAllowed(b, r)) continue;
                int height = (int)Math.Round(plan.MaxTiers * fill * rng.Range(0.85, 1.05));
                height = Math.Clamp(height, 0, plan.MaxTiers);
                if (height > holdTiers) height = holdTiers + (int)Math.Round((height - holdTiers) * (1 - 0.6 * taper * (3 - b) / 3.0));
                // Later ports first (bottom), sooner ports on top: a well-planned stack.
                var ports = Enumerable.Range(0, height)
                    .Select(_ => itinerary[rng.Range(0, itinerary.Count)])
                    .OrderByDescending(p => IndexOf(itinerary, p))
                    .ToList();
                for (int t = 0; t < height; t++)
                {
                    double weight = t < holdTiers ? rng.Range(14, 26) : rng.Range(10, 24);
                    bool reefer = t >= holdTiers && rng.NextDouble() < 0.06;
                    plan.Place(new Box($"BIWU{++id:D7}", ports[t], Math.Round(weight, 1), reefer), b, r);
                }
            }
        return plan;
    }

    private static int IndexOf(IReadOnlyList<string> list, string value)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i] == value) return i;
        return -1;
    }
}
