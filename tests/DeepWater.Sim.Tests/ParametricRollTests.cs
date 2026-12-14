using DeepWater.Sim;
using Xunit;
using Xunit.Abstractions;

namespace DeepWater.Sim.Tests;

public class ParametricRollTests
{
    private readonly ITestOutputHelper log;
    public ParametricRollTests(ITestOutputHelper log) => this.log = log;

    private const double Gm = 5.15, Length = 240, Speed = 9; // the game's opening load; a wave about the ship's length

    /// <summary>Encounter period of a <see cref="Length"/> wave met head-on at <see cref="Speed"/>.</summary>
    private static double HeadEncounterPeriod()
    {
        var w = new Wave(0, Length, 1, 0, 0);
        return 2 * Math.PI / (w.AngularFrequency + w.WaveNumber * Speed);
    }

    /// <summary>
    /// A regular wave train from <paramref name="from"/> degrees relative to the bow, plus a little
    /// short cross sea to start her rolling. Returns the largest roll (rad) and whether the monitor called it.
    /// </summary>
    private static (double MaxRoll, bool Flagged, double Ratio) Run(double amplitude, double rollPeriod, double from = 0, double seconds = 600)
    {
        var hull = new HullParticulars();
        var heading = SeaFrame.Rad(270);
        var waves = new WaveField(new[]
        {
            new Wave(SeaFrame.WrapHeading(heading + Math.PI + SeaFrame.Rad(from)), Length, amplitude, 0, 0),
            new Wave(SeaFrame.Rad(0), 60, 0.3, 0, 1),
        });
        var ship = new ShipState { Heading = heading, Surge = Speed };
        var (fe, fn) = SeaFrame.HeadingVector(heading);
        var motion = new HullMotion { RollPeriod = rollPeriod, Gm = Gm };
        var monitor = new RollMonitor();
        double dt = 0.05, max = 0, ratio = 0;
        bool flagged = false;
        for (double t = 0; t < seconds; t += dt)
        {
            ship.East += fe * Speed * dt;
            ship.North += fn * Speed * dt;
            motion.Step(dt, waves, hull, ship, t);
            monitor.Step(dt, motion.Roll, HullMotion.Relief(waves, hull, ship, t));
            max = Math.Max(max, Math.Abs(motion.Roll));
            if (monitor.Parametric && !flagged) { flagged = true; ratio = monitor.Ratio; }
        }
        return (max, flagged, ratio);
    }

    [Fact]
    public void HalfTheRollPeriodHeadOnPumpsTheRollUp()
    {
        double te = HeadEncounterPeriod();
        var tuned = Run(3, 2 * te);
        log.WriteLine($"encounter {te:0.0} s, roll period {2 * te:0.0} s: max roll {SeaFrame.Deg(tuned.MaxRoll):0.0}°, alarm {tuned.Flagged} at ratio {tuned.Ratio:0.00}");
        Assert.True(tuned.MaxRoll > SeaFrame.Rad(20), "a tuned head sea should build a parametric roll past 20°");
        Assert.True(tuned.MaxRoll < SeaFrame.Rad(45), "damping and the stiffening righting lever should cap it");
        Assert.True(tuned.Flagged);
        Assert.InRange(tuned.Ratio, RollMonitor.MinRatio, RollMonitor.MaxRatio);
    }

    [Fact]
    public void DetunedOrSmallWavesDoNothing()
    {
        double te = HeadEncounterPeriod();
        var detuned = Run(3, 3 * te);
        var small = Run(0.6, 2 * te);
        log.WriteLine($"detuned: {SeaFrame.Deg(detuned.MaxRoll):0.0}°, small waves: {SeaFrame.Deg(small.MaxRoll):0.0}°");
        Assert.True(detuned.MaxRoll < SeaFrame.Rad(5));
        Assert.True(small.MaxRoll < SeaFrame.Rad(5), "the GM swing has to beat the damping");
        Assert.False(detuned.Flagged || small.Flagged);
    }

    [Fact]
    public void BeamSeaRollingIsHeavyButNotParametric()
    {
        // Beam on, the encounter period is the wave period; tune the roll to it (synchronous rolling).
        var w = new Wave(0, Length, 1, 0, 0);
        var beam = Run(3, w.Period, from: 90);
        log.WriteLine($"beam sea, synchronous: {SeaFrame.Deg(beam.MaxRoll):0.0}°, alarm {beam.Flagged}");
        Assert.True(beam.MaxRoll > SeaFrame.Rad(10));
        Assert.False(beam.Flagged, "rolling with the waves isn't parametric");
    }

    /// <summary>Half an hour in an irregular head sea in the game's sea model, with the game's load.</summary>
    private (double MaxRoll, bool Flagged, int Lost, int Working) Irregular(double wind, double speed, double relative = 0, double minutes = 30)
    {
        var hull = new HullParticulars();
        var sea = new SeaState(3, new WeatherState(SeaFrame.Rad(270), wind, 1, 0, 20_000, 0));
        var heading = SeaFrame.Rad(270 + relative);
        var ship = new ShipState { Heading = heading, Surge = speed };
        var (fe, fn) = SeaFrame.HeadingVector(heading);
        var motion = new HullMotion { RollPeriod = 16, Gm = Gm };
        var monitor = new RollMonitor();
        var cargo = CargoPlan.Generate(Foredeck.Bays, Foredeck.Rows, Foredeck.HoldTiers, Foredeck.DeckTiers,
            new[] { "NLRTM", "USNYC" }, 0.72, 20260309, Foredeck.StackAllowed);
        var lashings = new Lashings(Foredeck.Water());
        double dt = 0.05, max = 0, firstLoss = double.NaN;
        bool flagged = false;
        for (double t = 0; t < 120 + minutes * 60; t += dt)
        {
            ship.East += fe * speed * dt;
            ship.North += fn * speed * dt;
            motion.Step(dt, sea.Waves, hull, ship, t);
            if (t < 120) continue;
            monitor.Step(dt, motion.Roll, HullMotion.Relief(sea.Waves, hull, ship, t));
            lashings.Step(null, cargo, motion.Roll, motion.RollAcceleration, dt); // the roll alone, no green water
            if (lashings.BoxesLost > 0 && double.IsNaN(firstLoss)) firstLoss = (t - 120) / 60;
            max = Math.Max(max, Math.Abs(motion.Roll));
            flagged |= monitor.Parametric;
        }
        if (lashings.BoxesLost > 0) log.WriteLine($"  first box lost after {firstLoss:0.0} min");
        return (max, flagged, lashings.BoxesLost, lashings.Stacks.Count(s => s.State == LashingState.Working));
    }

    [Fact]
    public void AStormOnTheNoseAtFullSpeedRollsBoxesOffAndSlowingDownStopsIt()
    {
        var storm = Irregular(27, 9);
        var slow = Irregular(27, 5);
        var gale = Irregular(21, 9);
        var beam = Irregular(21, 9, 90);
        log.WriteLine($"storm 17 kn: {SeaFrame.Deg(storm.MaxRoll):0.0}° alarm {storm.Flagged}, lost {storm.Lost}, working {storm.Working}");
        log.WriteLine($"storm 10 kn: {SeaFrame.Deg(slow.MaxRoll):0.0}° alarm {slow.Flagged}, lost {slow.Lost}, working {slow.Working}");
        log.WriteLine($"gale 17 kn: {SeaFrame.Deg(gale.MaxRoll):0.0}° alarm {gale.Flagged}, lost {gale.Lost}, working {gale.Working}");
        log.WriteLine($"gale abeam: {SeaFrame.Deg(beam.MaxRoll):0.0}° alarm {beam.Flagged}, lost {beam.Lost}, working {beam.Working}");
        Assert.True(storm.MaxRoll > SeaFrame.Rad(22));
        Assert.True(storm.Flagged);
        Assert.True(storm.Lost > 0, "half an hour of parametric rolling past 25° should cost boxes");
        Assert.True(slow.MaxRoll < SeaFrame.Rad(15));
        Assert.Equal(0, slow.Lost);
        Assert.Equal(0, gale.Lost);
        Assert.Equal(0, beam.Lost);
    }
}
