namespace DeepWater.Sim;

/// <summary>
/// A place on deck where rain collects: a low spot in the plating by the bulwark, the camber hollow
/// of a walkway, a corner of a bridge wing. Ship-local metres (x starboard, y up, z aft); the
/// catchment is how much deck drains into it, as a multiple of its own area.
/// </summary>
public readonly record struct PuddleSite(double X, double Y, double Z, double Radius, double MaxDepth, double Catchment, double DrainTime, int Cell);

/// <summary>
/// Rainwater standing on deck. Rain fills the low spots, the scuppers drain them, wind and sun dry
/// them, and the water runs to the low side as she rolls and pitches: past a few degrees it sheets
/// off over the side. Green water over the bow fills the foredeck puddles with sea water.
/// Depths are a centimetre or two at most: a ship's deck has camber and scuppers, not ponds.
/// </summary>
public sealed class DeckPuddles
{
    /// <summary>Rainfall at Rain = 1 (a downpour), mm per hour.</summary>
    public const double HeavyRainMmPerHour = 25;
    /// <summary>Tilt (as a slope) the water stands without running off.</summary>
    public const double SpillSlope = 0.05;
    /// <summary>Fraction of the water lost per second for each 0.1 of slope past <see cref="SpillSlope"/>.</summary>
    public const double SpillRate = 0.5;
    /// <summary>Response of the water to a tilt: a damped spring with this period (s) and damping ratio.</summary>
    public const double SloshPeriod = 2.5, SloshDamping = 0.55;

    public PuddleSite[] Sites { get; }
    /// <summary>Water depth per site, metres.</summary>
    public double[] Depth { get; }
    /// <summary>Where the water has run to, as a fraction of the site's radius (x starboard, z aft).</summary>
    public double[] OffsetX { get; }
    public double[] OffsetZ { get; }
    private readonly double[] _velX, _velZ;

    public DeckPuddles(PuddleSite[] sites)
    {
        Sites = sites;
        Depth = new double[sites.Length];
        OffsetX = new double[sites.Length];
        OffsetZ = new double[sites.Length];
        _velX = new double[sites.Length];
        _velZ = new double[sites.Length];
    }

    /// <summary>The ship's puddle sites (see <see cref="Layout"/>).</summary>
    public static DeckPuddles ForShip() => new(Layout());

    /// <summary>How full a site is, 0..1: the view sizes the puddle by it.</summary>
    public double Fill(int i) => Math.Clamp(Depth[i] / Sites[i].MaxDepth, 0, 1);

    /// <summary>Total standing water, litres (for the record and the tests).</summary>
    public double Litres
    {
        get
        {
            double sum = 0;
            for (int i = 0; i < Sites.Length; i++) sum += Fill(i) * Math.PI * Sites[i].Radius * Sites[i].Radius * Depth[i] * 1000;
            return sum;
        }
    }

    /// <summary>Evaporation, metres per second, for a wind (m/s) and sunshine (0 night or overcast .. 1 full sun).</summary>
    public static double Evaporation(double wind, double sun) => (0.4 + 0.06 * Math.Max(0, wind) + 1.5 * Math.Clamp(sun, 0, 1)) / 1000 / 3600;

    /// <summary>Rain reaching a site, metres per second.</summary>
    public static double Inflow(PuddleSite s, double rain) => Math.Max(0, rain) * HeavyRainMmPerHour / 1000 / 3600 * s.Catchment;

    /// <summary>
    /// Advance by dt seconds. Rain 0..1, wind m/s, sun 0..1; roll (starboard down +) and pitch
    /// (bow up +) in radians.
    /// </summary>
    public void Step(double dt, double rain, double wind, double sun, double roll, double pitch)
    {
        if (dt <= 0) return;
        double slopeX = Math.Sin(roll), slopeZ = Math.Sin(pitch);
        double slope = Math.Sqrt(slopeX * slopeX + slopeZ * slopeZ);
        double spill = Math.Max(0, slope - SpillSlope) / 0.1 * SpillRate;
        double evaporation = Evaporation(wind, sun);

        // The water runs downhill: starboard down sends it to +x, bow up sends it aft (+z).
        // Past the spill slope it is pressed hard against the low edge.
        double reach = Math.Clamp(slope / (SpillSlope * 1.5), 0, 1);
        double targetX = slope > 1e-9 ? slopeX / slope * reach : 0;
        double targetZ = slope > 1e-9 ? slopeZ / slope * reach : 0;
        double w = 2 * Math.PI / SloshPeriod, k = w * w, c = 2 * SloshDamping * w;

        // The spring is stiff next to a long frame at high time compression: sub-step it.
        int n = Math.Clamp((int)Math.Ceiling(dt / 0.1), 1, 20);
        double h = dt / n;
        for (int i = 0; i < Sites.Length; i++)
        {
            var s = Sites[i];
            double d = Depth[i] + Inflow(s, rain) * dt;
            d -= d * (1 - Math.Exp(-dt / s.DrainTime));       // scuppers
            d -= d * (1 - Math.Exp(-spill * dt));             // sheeting off as she lies over
            d -= evaporation * dt;
            Depth[i] = Math.Clamp(d, 0, s.MaxDepth * 1.2);    // past full, it overflows to the scuppers

            if (dt > 2)
            {
                // At high compression the slosh is far faster than the step: just sit at the target.
                OffsetX[i] = targetX; OffsetZ[i] = targetZ; _velX[i] = _velZ[i] = 0;
                continue;
            }
            for (int j = 0; j < n; j++)
            {
                _velX[i] += (k * (targetX - OffsetX[i]) - c * _velX[i]) * h;
                _velZ[i] += (k * (targetZ - OffsetZ[i]) - c * _velZ[i]) * h;
                OffsetX[i] += _velX[i] * h;
                OffsetZ[i] += _velZ[i] * h;
            }
        }
    }

    /// <summary>Green water: any site the sea has got to is brim full.</summary>
    public void Flood(DeckWater? water)
    {
        if (water is null) return;
        for (int i = 0; i < Sites.Length; i++)
        {
            int c = Sites[i].Cell;
            if (c >= 0 && c < water.Depth.Length && water.Depth[c] > 0.02) Depth[i] = Sites[i].MaxDepth;
        }
    }

    /// <summary>
    /// Start at the level this weather would have left: for a new voyage, a load or a time jump.
    /// The steady level is where rain in balances the scuppers and drying.
    /// </summary>
    public void Settle(double rain, double wind, double sun)
    {
        double evaporation = Evaporation(wind, sun);
        for (int i = 0; i < Sites.Length; i++)
        {
            var s = Sites[i];
            Depth[i] = Math.Clamp((Inflow(s, rain) - evaporation) * s.DrainTime, 0, s.MaxDepth);
            OffsetX[i] = OffsetZ[i] = _velX[i] = _velZ[i] = 0;
        }
    }

    public void Clear() => Settle(0, 0, 0);

    /// <summary>
    /// Where the puddles are: along both walkways, on the forecastle around the windlass and
    /// breakwater, on the after mooring deck and in the corners of the bridge wings. Seeded, so the
    /// same puddles come back every voyage.
    /// </summary>
    public static PuddleSite[] Layout()
    {
        var sites = new List<PuddleSite>();
        var rng = new SeededRandom(0x5C0FFE);
        double deck = Foredeck.Hull.Depth - Foredeck.Hull.DesignDraft;

        void Add(double x, double y, double z, double radius, double catchment)
        {
            double maxDepth = rng.Range(0.006, 0.016);
            double drain = rng.Range(600.0, 1500.0);
            int cell = Math.Abs(y - deck) < 0.1 ? Foredeck.CellAt(x, z) : -1;
            sites.Add(new PuddleSite(x, y, z, radius, maxDepth, catchment, drain, cell));
        }

        // Walkways, both sides, from abreast the forecastle to the house: in the camber hollow by the bulwark.
        foreach (int side in new[] { -1, 1 })
            for (double z = -115; z < 104; z += rng.Range(7.0, 13.0))
            {
                if (rng.NextDouble() < 0.15) continue; // not every stretch holds water
                double r = rng.Range(0.8, 1.4);
                double x = side * (Foredeck.HalfWidthAt(z - r) - r - rng.Range(0.15, 0.5)); // the bow narrows forward
                Add(x, deck, z, r, rng.Range(1.5, 3.0));
            }

        // Forecastle: ahead of and behind the breakwater, around the windlasses.
        for (int i = 0; i < 9; i++)
        {
            double z = rng.Range(-146.0, -122.0);
            if (Math.Abs(z - (Foredeck.BreakwaterTipZ + Foredeck.BreakwaterEndZ) / 2) < 3) z += 6;
            double r = rng.Range(0.9, 1.8);
            double half = Foredeck.HalfWidthAt(z - r) - r - 0.3; // narrowest at the forward edge
            if (half < 1) continue;
            Add(rng.Range(-half, half), deck, z, r, rng.Range(1.5, 3.5));
        }

        // After mooring deck, behind the house and the stair tower.
        for (int i = 0; i < 7; i++)
        {
            double z = rng.Range(137.0, 147.0);
            double r = rng.Range(0.9, 1.7);
            double half = Foredeck.HalfWidthAt(z + r) - r - 0.3; // the stern narrows aft
            Add(rng.Range(-half, half), deck, z, r, rng.Range(1.5, 3.0));
        }

        // Bridge wings: a puddle in the outboard corner of each, under the rail.
        double bridge = deck + 8 * 2.8;
        foreach (int side in new[] { -1, 1 })
        {
            Add(side * (Foredeck.Hull.Beam / 2 - 1.0), bridge, 109.2, 0.7, 2.0);
            Add(side * (Foredeck.Hull.Beam / 2 - 2.6), bridge, 112.2, 0.6, 1.5);
        }
        return sites.ToArray();
    }
}
