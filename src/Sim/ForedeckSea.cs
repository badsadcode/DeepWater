namespace DeepWater.Sim;

/// <summary>
/// The whole green-water chain for one step: the sea against the bow sets the level outside every
/// edge cell, water comes aboard and runs about the <see cref="DeckWater"/> grid, and what piles up
/// against the deck stacks, together with the roll, works their <see cref="Lashings"/>. The game's ShipController and the
/// calibration tests both drive this, so what the tests measure is what the player gets.
/// </summary>
public sealed class ForedeckSea
{
    /// <summary>Inflow (m³/s) that counts as shipping a green sea.</summary>
    public const double GreenSeaRate = 15;

    private readonly int[] _edge;
    private bool _shipping;

    public ForedeckSea()
    {
        Water = Foredeck.Water();
        Lashings = new Lashings(Water);
        // The drain row at the aft end of the grid isn't the sea: it stays at its default far below.
        _edge = Water.EdgeSeaCells().Where(c => c / Water.Width < Water.Height - 1).ToArray();
    }

    public DeckWater Water { get; }
    public Lashings Lashings { get; }
    public int GreenSeas { get; private set; }

    /// <summary>A test surge (m over the bulwark top) for the forecastle; decays over a second or two.</summary>
    public double Surge { get; set; }

    /// <summary>What happened this step.</summary>
    public readonly record struct Outcome(double GreenSeaRate, List<LashingEvent> Cargo);

    /// <summary>Empty the deck: time compression jumps whole waves, and a loaded save starts dry.</summary>
    public void Clear()
    {
        Water.Clear();
        _shipping = false;
    }

    public Outcome Step(WaveField waves, HullParticulars hull, ShipState ship, HullAttitude att, double rollAcceleration, double time, double dt, CargoPlan cargo)
    {
        double deck = hull.Depth - hull.DesignDraft;
        double highest = double.MinValue;
        foreach (int c in _edge)
        {
            var (x, z) = Foredeck.CellCentre(c % Water.Width, c / Water.Width);
            double level = BowSea.LevelAboveDeck(waves, hull, ship, att, time, -z, x, deck);
            if (Surge > 0 && z < Foredeck.ForecastleAft)
                level = Math.Max(level, Surge + Foredeck.BulwarkHeight - 0.03 * (z + Foredeck.HalfLength));
            Water.SeaLevel[c] = level;
            highest = Math.Max(highest, level - Water.Sill[c]);
        }
        Surge = Math.Max(0, Surge - dt * 1.2);

        // Nothing aboard and the sea nowhere near the top of the bulwark: only the roll works the lashings.
        if (highest < -0.5 && Water.Volume <= 0)
        {
            _shipping = false;
            return new Outcome(0, Lashings.Step(null, cargo, att.Roll, rollAcceleration, dt));
        }
        Water.SeaVelocityY = Math.Max(0, ship.Surge); // grid y runs aft
        Water.Step(dt, -Math.Sin(att.Roll), -Math.Sin(att.Pitch));
        var cargoEvents = Lashings.Step(Water, cargo, att.Roll, rollAcceleration, dt);

        double rate = Water.ShippedLastStep / dt, green = 0;
        if (!_shipping && rate > GreenSeaRate)
        {
            _shipping = true;
            GreenSeas++;
            green = rate;
        }
        else if (_shipping && rate < 1) _shipping = false;
        return new Outcome(green, cargoEvents);
    }
}
