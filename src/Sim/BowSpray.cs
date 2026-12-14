namespace DeepWater.Sim;

/// <summary>
/// Spray over the bow. When the bow drops into a rising wave face, the water climbs the flare much
/// faster than the hull can get out of the way, and it leaves as a sheet of spray that the wind then
/// carries aft. We watch the water level relative to the bow (wave height at the stem minus the
/// stem's own heave and pitch) and fire one burst each time that level rises faster than
/// <see cref="Threshold"/>. Head seas and speed make it happen; following seas mostly don't.
///
/// Pure bookkeeping: the Game layer turns bursts into particles and, in a strong headwind, salt
/// on the bridge windows.
/// </summary>
public sealed class BowSpray
{
    /// <summary>
    /// m/s of water rising up the bow before it throws spray. Calibrated against SeaState at 17 kn:
    /// a force 6 head sea reaches it about once a minute, a gale on most waves.
    /// </summary>
    public const double Threshold = 2.3;

    /// <summary>One slam per wave: never two bursts closer than this.</summary>
    public const double MinGap = 2.5;

    /// <summary>How far forward of midships the stem is, as a fraction of length.</summary>
    public const double StemFraction = 0.47;

    private double _lastRelative;
    private bool _primed, _armed = true;
    private double _sinceLast = MinGap;

    /// <summary>
    /// Water level relative to the bow (m): wave height over the flare minus how far the bow has risen.
    /// The flare is tens of metres of steel, so the wave is averaged over it: short chop slaps the
    /// plating, it takes a proper wave to send water flying.
    /// </summary>
    public static double RelativeWater(WaveField waves, HullParticulars hull, ShipState ship, HullMotion motion, double time)
    {
        double stem = hull.Length * StemFraction;
        var (fe, fn) = SeaFrame.HeadingVector(ship.Heading);
        var (se, sn) = SeaFrame.HeadingVector(ship.Heading + Math.PI / 2);
        double wave = 0;
        foreach (var (along, across) in FlarePoints)
            wave += waves.HeightAt(ship.East + fe * (stem - along) + se * across, ship.North + fn * (stem - along) + sn * across, time);
        wave /= FlarePoints.Length;
        double rise = motion.Heave + (stem - 12) * Math.Sin(motion.Pitch);
        return wave - rise;
    }

    /// <summary>Where the flare meets the water: (metres aft of the stem, metres to starboard).</summary>
    private static readonly (double Along, double Across)[] FlarePoints =
        { (0, 0), (12, -9), (12, 9), (24, -14), (24, 14), (24, 0) };

    /// <summary>
    /// Advance by <paramref name="dt"/> seconds with the current relative water level.
    /// Returns the strength of a burst that starts now (0.15..1), or 0 for none.
    /// Steps longer than a second (heavy time compression) aren't spray-worthy: the tracker resets.
    /// </summary>
    public double Step(double dt, double relativeWater)
    {
        if (dt <= 0) return 0;
        if (dt > 1 || !_primed)
        {
            _primed = dt <= 1;
            _lastRelative = relativeWater;
            return 0;
        }
        double rising = (relativeWater - _lastRelative) / dt;
        _lastRelative = relativeWater;
        _sinceLast += dt;

        if (!_armed && rising < Threshold * 0.4) _armed = true; // the wave has passed: ready for the next
        // The flare only meets the water when the bow is down in it, not when it's pitched clear.
        if (!_armed || rising < Threshold || _sinceLast < MinGap || relativeWater < -4) return 0;
        _armed = false;
        _sinceLast = 0;
        return Math.Clamp(0.15 + (rising - Threshold) / 3.0, 0.15, 1);
    }

    /// <summary>
    /// Seconds for spray thrown at the bow to reach something <paramref name="distance"/> metres aft,
    /// carried by an apparent wind of <paramref name="headwind"/> m/s from ahead; null if it never will.
    /// Only a big slam in a gale gets salt as far as the bridge windows on a ship this size.
    /// </summary>
    public static double? FlightTime(double strength, double headwind, double distance)
    {
        // Spray hangs in the air a few seconds; a strong slam throws more, higher, so it lasts longer.
        double airborne = 4 + 10 * strength;
        if (headwind < 15 || strength < 0.6) return null;
        double time = distance / (headwind * 0.8);
        return time <= airborne * (headwind / 15) ? time : null;
    }
}
