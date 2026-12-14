namespace DeepWater.Sim;

/// <summary>
/// Heave, pitch and roll of the hull in waves: each a damped oscillator chasing the attitude the
/// sea surface under the hull "wants". Long ships average short waves away; a swell near the roll
/// period builds up a slow, heavy roll. Roll period comes from GM, so the cargo you load is what
/// you feel at sea.
///
/// Parametric roll: a container ship's flared bow and broad flat stern mean her waterplane, and so
/// her GM, changes as a long wave runs along her. Crest amidships, ends out of the water: GM drops.
/// Trough amidships, ends buried: GM rises. If that happens twice per roll period (the encounter
/// period is about half the roll period: head or following seas, wavelength near the ship's length),
/// the stiffness pumps the roll the way a child pumps a swing, and a few degrees become thirty in a
/// handful of rolls. That's a Mathieu-type instability: it needs the GM swing to beat the damping, and
/// it's cured by detuning it, with a change of speed or heading. Here the swing in GM follows
/// "relief" (the sea amidships against the mean at the ends), and quadratic damping plus a righting
/// lever that stiffens with heel cap where it ends up.
/// </summary>
public sealed class HullMotion
{
    private const double MaxStep = 0.05;

    public double Heave { get; private set; }   // m, + = up
    public double Pitch { get; private set; }   // rad, + = bow up
    public double Roll { get; private set; }    // rad, + = starboard down
    private double _heaveRate, _pitchRate, _rollRate;

    public double HeavePeriod { get; set; } = 11;
    public double PitchPeriod { get; set; } = 10;
    public double RollPeriod { get; set; } = 25;
    public double HeaveDamping { get; set; } = 0.45;  // fraction of critical
    public double PitchDamping { get; set; } = 0.5;
    public double RollDamping { get; set; } = 0.035;  // ships barely damp small rolls (bilge keels and eddies take over at big ones: see RollQuadraticDamping)

    /// <summary>Metacentric height in still water, m (from the loading condition).</summary>
    public double Gm { get; set; } = 2.0;

    /// <summary>m of GM lost per m the sea amidships stands above the mean at the ends (gained in a trough).</summary>
    public const double GmSwing = 0.45;
    /// <summary>Quadratic roll damping, 1/rad: bilge keels and eddies grow with the square of roll speed.</summary>
    public const double RollQuadraticDamping = 0.4;
    /// <summary>How much the righting lever stiffens with heel (deck edge and flare going under): GZ ∝ sin φ·(1 + k·sin²φ).</summary>
    public const double RollHardening = 1.2;

    /// <summary>Roll rate, rad/s, and roll acceleration, rad/s²: what the lashings feel.</summary>
    public double RollRate => _rollRate;
    public double RollAcceleration { get; private set; }

    /// <summary>GM right now, as the waves under her have it (m).</summary>
    public double InstantGm { get; private set; } = 2.0;

    /// <summary>Steady heel from wind and turning, added to the wave-driven roll target.</summary>
    public double SteadyHeel { get; set; }

    /// <summary>Set the roll (rad) with no roll rate: testing, or a ship knocked over by something else.</summary>
    public void Kick(double roll)
    {
        Roll = roll;
        _rollRate = 0;
    }

    public void Step(double dt, WaveField waves, HullParticulars hull, ShipState ship, double time)
    {
        if (dt <= 0) return;
        // During heavy time compression the motion isn't worth integrating: settle on the target.
        if (dt > 2.0)
        {
            var (h, p, r) = Targets(waves, hull, ship, time);
            Heave = h; Pitch = p; Roll = r;
            _heaveRate = _pitchRate = _rollRate = 0;
            RollAcceleration = 0;
            InstantGm = Gm;
            return;
        }
        int steps = Math.Max(1, (int)Math.Ceiling(dt / MaxStep));
        double step = dt / steps;
        for (int i = 0; i < steps; i++)
        {
            double t = time - dt + (i + 1) * step;
            var (h, p, r) = Targets(waves, hull, ship, t);
            Heave = Oscillate(Heave, ref _heaveRate, h, HeavePeriod, HeaveDamping, step);
            Pitch = Oscillate(Pitch, ref _pitchRate, p, PitchPeriod, PitchDamping, step);
            Roll = StepRoll(r, Relief(waves, hull, ship, t), step);
        }
    }

    /// <summary>Equilibrium heave/pitch/roll the sea surface under the hull is asking for right now.</summary>
    public (double Heave, double Pitch, double Roll) Targets(WaveField waves, HullParticulars hull, ShipState ship, double time)
    {
        var (fe, fn) = SeaFrame.HeadingVector(ship.Heading);
        var (se, sn) = SeaFrame.HeadingVector(ship.Heading + Math.PI / 2);
        double hl = hull.Length * 0.4, hb = hull.Beam * 0.45;
        double H(double along, double across) =>
            waves.HeightAt(ship.East + fe * along + se * across, ship.North + fn * along + sn * across, time);

        double bow = H(hl, 0), stern = H(-hl, 0), stbd = H(0, hb), port = H(0, -hb), mid = H(0, 0);
        double heave = (bow + stern + stbd + port + mid) / 5;
        double pitch = Math.Atan2(bow - stern, 2 * hl);
        double roll = Math.Atan2(stbd - port, 2 * hb) * -1; // starboard side lifted = rolling to port
        // The wave slope under a 48 m beam understates what a resonant swell does; the oscillator's
        // low damping supplies the build-up. Scale the forcing a little so it shows.
        return (heave, pitch, roll * 1.5 + SteadyHeel);
    }

    /// <summary>
    /// Sea amidships minus the mean of the sea at the ends (m): positive with a crest amidships.
    /// Sampled where the hull's fullness changes most: the shoulders at ±0.4 L.
    /// </summary>
    public static double Relief(WaveField waves, HullParticulars hull, ShipState ship, double time)
    {
        var (fe, fn) = SeaFrame.HeadingVector(ship.Heading);
        double hl = hull.Length * 0.4;
        double mid = waves.HeightAt(ship.East, ship.North, time);
        double bow = waves.HeightAt(ship.East + fe * hl, ship.North + fn * hl, time);
        double stern = waves.HeightAt(ship.East - fe * hl, ship.North - fn * hl, time);
        return mid - (bow + stern) / 2;
    }

    /// <summary>
    /// Roll: φ'' = ω²·(target − (GM(t)/GM)·GZ(φ)) − 2ζω·φ' − q·φ'|φ'|, with GZ(φ) = sin φ·(1 + k·sin²φ).
    /// The wave slope (target) rocks her; the GM swing is what can make it run away.
    /// </summary>
    private double StepRoll(double target, double relief, double dt)
    {
        double gm = Math.Max(0.05, Gm);
        InstantGm = Math.Clamp(gm - GmSwing * relief, -0.5 * gm, 2.5 * gm);
        double w = 2 * Math.PI / RollPeriod;
        double sin = Math.Sin(Roll);
        double lever = sin * (1 + RollHardening * sin * sin);
        double a = w * w * (target - InstantGm / gm * lever)
                   - 2 * RollDamping * w * _rollRate
                   - RollQuadraticDamping * _rollRate * Math.Abs(_rollRate);
        RollAcceleration = a;
        _rollRate += a * dt;
        return Roll + _rollRate * dt;
    }

    private static double Oscillate(double x, ref double v, double target, double period, double zeta, double dt)
    {
        double w = 2 * Math.PI / period;
        double a = w * w * (target - x) - 2 * zeta * w * v;
        v += a * dt;          // semi-implicit Euler: stable for dt ≪ period
        return x + v * dt;
    }
}
