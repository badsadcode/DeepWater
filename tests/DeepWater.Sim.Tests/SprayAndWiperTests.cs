using DeepWater.Sim;
using Xunit;
using Xunit.Abstractions;

namespace DeepWater.Sim.Tests;

public class BowSprayTests(ITestOutputHelper log)
{
    [Fact]
    public void GentleRiseThrowsNothing()
    {
        var spray = new BowSpray();
        for (double t = 0; t < 120; t += 1 / 60.0)
            Assert.Equal(0, spray.Step(1 / 60.0, 0.5 * Math.Sin(t * 2 * Math.PI / 8)));
    }

    [Fact]
    public void SteepEncounterThrowsOneBurstPerWave()
    {
        var spray = new BowSpray();
        const double period = 6;
        int bursts = 0;
        for (double t = 0; t < period * 20; t += 1 / 60.0)
            if (spray.Step(1 / 60.0, 3 * Math.Sin(t * 2 * Math.PI / period)) > 0) bursts++;
        Assert.InRange(bursts, 19, 21); // 20 waves, give or take the loop's floating-point end
    }

    [Fact]
    public void TimeCompressionResetsInsteadOfSpraying()
    {
        var spray = new BowSpray();
        spray.Step(1 / 60.0, -3);
        Assert.Equal(0, spray.Step(5, 3));   // a big jump over a long step is not a slam
        Assert.Equal(0, spray.Step(1 / 60.0, 3));
    }

    /// <summary>Bursts in ten minutes at full sea speed, with the wind (and sea) from <paramref name="windFrom"/>.</summary>
    private static int BurstsIn10Minutes(double windSpeed, double windFromDeg, double headingDeg = 270)
    {
        var hull = new HullParticulars();
        var sea = new SeaState(3, new WeatherState(SeaFrame.Rad(windFromDeg), windSpeed, 0.8, 0, 20_000, 0));
        var heading = SeaFrame.Rad(headingDeg);
        var ship = new ShipState { Heading = heading };
        var (fe, fn) = SeaFrame.HeadingVector(heading);
        var motion = new HullMotion();
        var spray = new BowSpray();
        int bursts = 0;
        const double dt = 1 / 30.0, speed = 9;
        // Let the hull settle into the sea first.
        for (double t = 0; t < 900; t += dt)
        {
            ship.East += fe * speed * dt;
            ship.North += fn * speed * dt;
            motion.Step(dt, sea.Waves, hull, ship, t);
            double strength = spray.Step(dt, BowSpray.RelativeWater(sea.Waves, hull, ship, motion, t));
            if (t > 300 && strength > 0) bursts++;
        }
        return bursts;
    }

    [Fact]
    public void HeadSeasAndWindMakeSpray()
    {
        int calm = BurstsIn10Minutes(3, 270);
        int fresh = BurstsIn10Minutes(12, 270);
        int gale = BurstsIn10Minutes(19, 270);
        int following = BurstsIn10Minutes(12, 90);
        log.WriteLine($"bursts per 10 min: calm {calm}, force 6 ahead {fresh}, gale ahead {gale}, force 6 astern {following}");
        Assert.Equal(0, calm);
        Assert.True(fresh > 0, "a force 6 head sea at sea speed should throw some spray");
        Assert.True(gale > fresh, "a gale should throw more than a force 6");
        Assert.True(following < fresh, "running before the sea is drier than steaming into it");
    }

    [Fact]
    public void OnlyBigSlamsInAGaleReachTheBridge()
    {
        const double bridge = 258; // stem to bridge front, m
        Assert.Null(BowSpray.FlightTime(1, 10, bridge));   // force 5 from ahead: no
        Assert.Null(BowSpray.FlightTime(0.3, 30, bridge)); // a small slam: no
        var t = BowSpray.FlightTime(0.9, 26, bridge);
        Assert.NotNull(t);
        Assert.InRange(t!.Value, 8, 16);
    }
}

public class WiperTests
{
    [Theory]
    [InlineData(0.0, WiperMode.Off)]
    [InlineData(0.1, WiperMode.Intermittent)]
    [InlineData(0.5, WiperMode.Slow)]
    [InlineData(0.9, WiperMode.Fast)]
    public void AutoFollowsTheRain(double water, WiperMode expected)
    {
        var w = new Wipers();
        w.Step(0.02, water);
        Assert.Equal(expected, w.Running);
    }

    [Fact]
    public void FastIsFasterThanSlowIsFasterThanIntermittent()
    {
        int Strokes(WiperMode mode)
        {
            var w = new Wipers { Mode = mode };
            for (int i = 0; i < 60 * 60; i++) w.Step(1 / 60.0, 0.5);
            return w.Strokes;
        }
        int fast = Strokes(WiperMode.Fast), slow = Strokes(WiperMode.Slow), intermittent = Strokes(WiperMode.Intermittent);
        Assert.True(fast > slow && slow > intermittent, $"fast {fast}, slow {slow}, int {intermittent}");
        Assert.Equal(0, Strokes(WiperMode.Off));
    }

    [Fact]
    public void SwitchingOffMidStrokeFinishesAndParks()
    {
        var w = new Wipers { Mode = WiperMode.Fast };
        for (int i = 0; i < 40; i++) w.Step(1 / 60.0, 0.5);
        Assert.True(w.Moving);
        w.Mode = WiperMode.Off;
        for (int i = 0; i < 200; i++) w.Step(1 / 60.0, 0.5);
        Assert.False(w.Moving);
        Assert.Equal(0, w.Position);
    }

    [Fact]
    public void BladeClearsTheGlassAndRainRefillsIt()
    {
        var w = new Wipers { Mode = WiperMode.Slow };
        double t = 0;
        while (!w.Turned || w.Position < 1) { w.Step(1 / 60.0, 0.5); t += 1 / 60.0; Assert.True(t < 5); }
        Assert.All(w.Clear, c => Assert.True(c > 0.5));   // everything just wiped on the way out
        w.Mode = WiperMode.Off;
        for (int i = 0; i < 60 * 5; i++) w.Step(1 / 60.0, 0.5);
        Assert.All(w.Clear, c => Assert.Equal(0, c));    // five seconds of rain later: wet again
    }

    [Fact]
    public void CycleVisitsEveryModeAndComesBack()
    {
        var w = new Wipers();
        var seen = new HashSet<WiperMode>();
        for (int i = 0; i < 5; i++) seen.Add(w.Cycle());
        Assert.Equal(5, seen.Count);
        Assert.Equal(WiperMode.Auto, w.Mode);
    }
}
