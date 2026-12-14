using DeepWater.Sim;
using Xunit;
using Xunit.Abstractions;

namespace DeepWater.Sim.Tests;

public class DeckPuddleTests(ITestOutputHelper log)
{
    private static double MeanFill(DeckPuddles p) => Enumerable.Range(0, p.Sites.Length).Average(p.Fill);

    private static void Run(DeckPuddles p, double seconds, double rain, double wind = 8, double sun = 0, double roll = 0, double pitch = 0)
    {
        for (double t = 0; t < seconds; t += 1) p.Step(1, rain, wind, sun, roll, pitch);
    }

    [Fact]
    public void LayoutPutsPuddlesOnDeckNotInTheSea()
    {
        var sites = DeckPuddles.Layout();
        Assert.InRange(sites.Length, 30, 60);
        foreach (var s in sites)
        {
            Assert.True(Math.Abs(s.X) + s.Radius < Math.Min(Foredeck.HalfWidthAt(s.Z - s.Radius), Foredeck.HalfWidthAt(s.Z + s.Radius)) + 0.01, $"site at {s.X:0.0},{s.Z:0.0} hangs over the side");
            Assert.InRange(s.Z, -Foredeck.HalfLength, Foredeck.HalfLength);
        }
        // The foredeck ones know their green-water cell, so the sea can fill them.
        Assert.Contains(sites, s => s.Z < Foredeck.ForecastleAft && s.Cell >= 0);
        // Same puddles every voyage.
        Assert.Equal(sites, DeckPuddles.Layout());
    }

    [Fact]
    public void DownpourFillsThemAndTheyDrainAfter()
    {
        var p = DeckPuddles.ForShip();
        Run(p, 20 * 60, rain: 1);
        double full = MeanFill(p);
        log.WriteLine($"after 20 min of downpour: {full:P0} full, {p.Litres:0} litres");
        Assert.True(full > 0.7, $"a downpour should leave the deck awash, got {full:P0}");

        Run(p, 60 * 60, rain: 0, sun: 0.6);
        double after = MeanFill(p);
        log.WriteLine($"an hour after it stopped: {after:P0}");
        Assert.True(after < 0.08, $"an hour of breeze and sun should dry the deck, got {after:P0}");
    }

    [Fact]
    public void DrizzleLeavesShallowPuddles()
    {
        var p = DeckPuddles.ForShip();
        Run(p, 90 * 60, rain: 0.15);
        double fill = MeanFill(p);
        log.WriteLine($"drizzle steady state: {fill:P0}");
        Assert.InRange(fill, 0.1, 0.6);
    }

    [Fact]
    public void SettleMatchesALongRun()
    {
        var run = DeckPuddles.ForShip();
        Run(run, 3 * 3600, rain: 0.4, wind: 10, sun: 0.2);
        var settled = DeckPuddles.ForShip();
        settled.Settle(0.4, 10, 0.2);
        Assert.Equal(MeanFill(run), MeanFill(settled), 2);
    }

    [Fact]
    public void WaterRunsToTheLowSide()
    {
        var p = DeckPuddles.ForShip();
        p.Settle(1, 5, 0);
        Run(p, 10, rain: 1, roll: SeaFrame.Rad(2));   // starboard down a little
        Assert.All(p.OffsetX, x => Assert.True(x > 0.3));
        Run(p, 10, rain: 1, roll: SeaFrame.Rad(-2));  // and back to port
        Assert.All(p.OffsetX, x => Assert.True(x < -0.3));
        Run(p, 10, rain: 1, pitch: SeaFrame.Rad(2));  // bow up: aft
        Assert.All(p.OffsetZ, z => Assert.True(z > 0.3));
    }

    [Fact]
    public void HeavyRollingSheetsItOverTheSide()
    {
        var calm = DeckPuddles.ForShip();
        var rolling = DeckPuddles.ForShip();
        calm.Settle(1, 5, 0);
        rolling.Settle(1, 5, 0);
        // A minute of steady rain, one at 1°, one rolling ±15° on a 16 s period.
        for (double t = 0; t < 60; t += 0.05)
        {
            calm.Step(0.05, 1, 5, 0, SeaFrame.Rad(1), 0);
            rolling.Step(0.05, 1, 5, 0, SeaFrame.Rad(15) * Math.Sin(2 * Math.PI * t / 16), 0);
        }
        log.WriteLine($"calm {MeanFill(calm):P0}, rolling {MeanFill(rolling):P0}");
        Assert.True(MeanFill(calm) > 0.7);
        Assert.True(MeanFill(rolling) < 0.5 * MeanFill(calm));
    }

    [Fact]
    public void GreenWaterFillsTheForedeckOnly()
    {
        var p = DeckPuddles.ForShip();
        var water = Foredeck.Water();
        Array.Fill(water.Depth, 0.3);
        p.Flood(water);
        for (int i = 0; i < p.Sites.Length; i++)
            Assert.Equal(p.Sites[i].Cell >= 0 ? 1 : 0, p.Fill(i));
    }

    [Fact]
    public void LongStepsStayStable()
    {
        var p = DeckPuddles.ForShip();
        p.Step(600, 1, 10, 0, SeaFrame.Rad(3), 0);  // ten minutes at ×100 in one frame
        for (int i = 0; i < p.Sites.Length; i++)
        {
            Assert.InRange(p.Fill(i), 0, 1);
            Assert.InRange(p.OffsetX[i], -1, 1);
        }
    }
}
