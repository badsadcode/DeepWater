namespace DeepWater.Sim;

/// <summary>
/// Heave, pitch and roll of the hull in waves: each a damped oscillator chasing the attitude the
/// sea surface under the hull "wants". Long ships average short waves away; a swell near the roll
/// period builds up a slow, heavy roll. Roll period comes from GM, so the cargo you load is what
/// you feel at sea.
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
    public double RollDamping { get; set; } = 0.07;   // ships barely damp roll: that's why bilge keels exist

    /// <summary>Steady heel from wind and turning, added to the wave-driven roll target.</summary>
    public double SteadyHeel { get; set; }

    public void Step(double dt, WaveField waves, HullParticulars hull, ShipState ship, double time)
    {
        if (dt <= 0) return;
        // During heavy time compression the motion isn't worth integrating: settle on the target.
        if (dt > 2.0)
        {
            var (h, p, r) = Targets(waves, hull, ship, time);
            Heave = h; Pitch = p; Roll = r;
            _heaveRate = _pitchRate = _rollRate = 0;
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
            Roll = Oscillate(Roll, ref _rollRate, r, RollPeriod, RollDamping, step);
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

    private static double Oscillate(double x, ref double v, double target, double period, double zeta, double dt)
    {
        double w = 2 * Math.PI / period;
        double a = w * w * (target - x) - 2 * zeta * w * v;
        v += a * dt;          // semi-implicit Euler: stable for dt ≪ period
        return x + v * dt;
    }
}
