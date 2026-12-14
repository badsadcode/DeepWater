namespace DeepWater.Sim;

public enum VesselType { Container, Tanker, Bulker, RoRo, Fishing, Yacht }

/// <summary>Another ship. Sea-frame position like our own; sails straight lines (for now, it has no bridge team).</summary>
public sealed class Vessel
{
    public required uint Mmsi { get; init; }
    public required string Name { get; init; }
    public required VesselType Type { get; init; }
    public required double Length { get; init; }
    public double East { get; set; }
    public double North { get; set; }
    public double Course { get; set; }   // rad, nautical
    public double Speed { get; set; }    // m/s

    public (double East, double North) Velocity => (Math.Sin(Course) * Speed, Math.Cos(Course) * Speed);
}

/// <summary>Closest point of approach between two straight-line movers.</summary>
public readonly record struct Encounter(double Range, double Bearing, double Cpa, double Tcpa)
{
    public bool IsDangerous(double cpaLimit = 1852, double tcpaLimit = 12 * 60) => Cpa < cpaLimit && Tcpa > 0 && Tcpa < tcpaLimit;
}

public static class Collision
{
    /// <summary>Range (m), true bearing (rad) from own ship to target, CPA (m) and TCPA (s, negative = already passed).</summary>
    public static Encounter Assess(double ownE, double ownN, double ownVe, double ownVn, Vessel target)
    {
        double rx = target.East - ownE, ry = target.North - ownN;
        var (te, tn) = target.Velocity;
        double vx = te - ownVe, vy = tn - ownVn;
        double v2 = vx * vx + vy * vy;
        double tcpa = v2 < 1e-9 ? 0 : -(rx * vx + ry * vy) / v2;
        double cx = rx + vx * tcpa, cy = ry + vy * tcpa;
        return new Encounter(Math.Sqrt(rx * rx + ry * ry), SeaFrame.WrapHeading(Math.Atan2(rx, ry)), Math.Sqrt(cx * cx + cy * cy), tcpa);
    }

    public static Encounter Assess(ShipState own, Vessel target)
    {
        double sin = Math.Sin(own.Heading), cos = Math.Cos(own.Heading);
        return Assess(own.East, own.North, own.Surge * sin + own.Sway * cos, own.Surge * cos - own.Sway * sin, target);
    }
}

/// <summary>
/// Shipping around us: a handful of vessels within radar range, respawned over the horizon as they
/// drift out of it, so the sea is never empty and never crowded. Deterministic for a given seed.
/// </summary>
public sealed class TrafficSim
{
    public const double SpawnMin = 7 * 1852, SpawnMax = 11 * 1852, DespawnRange = 13 * 1852;

    private static readonly string[] Names =
    {
        "NORDIC TERN", "BALTIC DAWN", "SILVER GANNET", "OCEAN PILGRIM", "STELLA MARIS", "CAPE KITTIWAKE",
        "IRON PELICAN", "MORNING CORMORANT", "GREY HERON", "ATLANTIC DRIFTER", "LADY OF FALMOUTH", "SEA BISCUIT",
        "BAD IDEAS WORKS", "PATIENT ALBATROSS", "NORTHERN WREN", "EVENING PUFFIN", "VICTORIA LINE", "GOOD ENOUGH",
    };

    private readonly SeededRandom _rng;
    private readonly List<Vessel> _vessels = new();
    private int _nameIndex;

    public TrafficSim(ulong seed, int count = 7)
    {
        _rng = new SeededRandom(seed);
        Count = count;
    }

    public int Count { get; }
    public IReadOnlyList<Vessel> Vessels => _vessels;

    /// <summary>Spawns up to <see cref="Count"/> vessels around the ship, anywhere from 2 nm out (first fill) or over the radar horizon.</summary>
    public void Populate(ShipState own, bool initial = false)
    {
        while (_vessels.Count < Count) _vessels.Add(Spawn(own, initial ? 2 * 1852 : SpawnMin));
    }

    public void Step(double dt, ShipState own)
    {
        foreach (var v in _vessels)
        {
            var (ve, vn) = v.Velocity;
            v.East += ve * dt;
            v.North += vn * dt;
        }
        _vessels.RemoveAll(v =>
        {
            double dx = v.East - own.East, dy = v.North - own.North;
            return dx * dx + dy * dy > DespawnRange * DespawnRange;
        });
        Populate(own);
    }

    private Vessel Spawn(ShipState own, double minRange)
    {
        double bearing = _rng.Range(0, 2 * Math.PI);
        double range = _rng.Range(minRange, SpawnMax);
        var type = (VesselType)_rng.Range(0, 6);
        var (length, speedKn) = type switch
        {
            VesselType.Container => (_rng.Range(180.0, 400.0), _rng.Range(14.0, 21.0)),
            VesselType.Tanker => (_rng.Range(180.0, 330.0), _rng.Range(11.0, 15.0)),
            VesselType.Bulker => (_rng.Range(170.0, 290.0), _rng.Range(10.0, 14.0)),
            VesselType.RoRo => (_rng.Range(150.0, 230.0), _rng.Range(16.0, 22.0)),
            VesselType.Fishing => (_rng.Range(18.0, 45.0), _rng.Range(3.0, 9.0)),
            _ => (_rng.Range(10.0, 25.0), _rng.Range(5.0, 9.0)),
        };
        // Head roughly across or along our track, so some of them become encounters worth watching.
        double course = SeaFrame.WrapHeading(bearing + Math.PI + SeaFrame.Rad(_rng.Range(-70.0, 70.0)));
        return new Vessel
        {
            Mmsi = (uint)_rng.Range(200_000_000, 775_000_000),
            Name = Names[_nameIndex++ % Names.Length],
            Type = type,
            Length = Math.Round(length),
            East = own.East + Math.Sin(bearing) * range,
            North = own.North + Math.Cos(bearing) * range,
            Course = course,
            Speed = speedKn / SeaFrame.KnotsPerMetrePerSecond,
        };
    }
}
