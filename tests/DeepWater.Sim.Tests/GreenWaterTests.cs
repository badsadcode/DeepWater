using DeepWater.Sim;
using Xunit;
using Xunit.Abstractions;

namespace DeepWater.Sim.Tests;

public class DeckWaterTests
{
    /// <summary>A walled box of deck: every cell deck, the rim solid.</summary>
    private static DeckWater Box(int w, int h)
    {
        var water = new DeckWater(w, h, 1);
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
                if (i == 0 || j == 0 || i == w - 1 || j == h - 1) water.Kind[water.Index(i, j)] = DeckWater.CellKind.Solid;
        return water;
    }

    [Fact]
    public void ClosedBoxKeepsItsWaterAndLevelsOut()
    {
        var water = Box(12, 12);
        water.Depth[water.Index(3, 3)] = 5;
        double before = water.Volume;
        for (int s = 0; s < 60 * 30; s++) water.Step(1 / 60.0, 0, 0);
        Assert.Equal(before, water.Volume + water.Lost, 6);
        // Spread out: no cell holds more than a few times the average.
        Assert.True(water.Depth.Max() < 0.2, $"max depth {water.Depth.Max():0.000} after 30 s");
    }

    [Fact]
    public void WaterRunsDownhill()
    {
        var water = Box(20, 6);
        for (int i = 1; i < 19; i++)
            for (int j = 1; j < 5; j++) water.Depth[water.Index(i, j)] = 0.2;
        // The deck rises towards +x (bow up, say): everything ends up at low x.
        for (int s = 0; s < 60 * 20; s++) water.Step(1 / 60.0, 0.05, 0);
        double low = 0, high = 0;
        for (int j = 1; j < 5; j++)
        {
            for (int i = 1; i < 10; i++) low += water.Depth[water.Index(i, j)];
            for (int i = 10; i < 19; i++) high += water.Depth[water.Index(i, j)];
        }
        Assert.True(low > high * 5, $"low end {low:0.00}, high end {high:0.00}");
    }

    [Fact]
    public void WallsStopIt()
    {
        var water = Box(12, 5);
        for (int j = 0; j < 5; j++) water.Kind[water.Index(6, j)] = DeckWater.CellKind.Solid;
        water.Depth[water.Index(2, 2)] = 3;
        for (int s = 0; s < 60 * 10; s++) water.Step(1 / 60.0, 0, 0);
        for (int i = 7; i < 11; i++)
            for (int j = 1; j < 4; j++) Assert.Equal(0, water.Depth[water.Index(i, j)]);
    }

    /// <summary>A strip of deck with sea along one side behind a sill.</summary>
    private static DeckWater Edge(double sill)
    {
        var water = Box(10, 6);
        for (int j = 1; j < 5; j++)
        {
            int c = water.Index(0, j);
            water.Kind[c] = DeckWater.CellKind.Sea;
            water.Sill[c] = sill;
        }
        return water;
    }

    private static void SetSea(DeckWater water, double level)
    {
        foreach (int c in water.EdgeSeaCells()) water.SeaLevel[c] = level;
    }

    [Fact]
    public void SeaBelowTheSillStaysOut()
    {
        var water = Edge(1.3);
        SetSea(water, 1.0);
        for (int s = 0; s < 60 * 5; s++) water.Step(1 / 60.0, 0, 0);
        Assert.Equal(0, water.Shipped);
    }

    [Fact]
    public void SeaOverTheSillComesAboardThenDrainsAway()
    {
        var water = Edge(1.3);
        SetSea(water, 2.3);
        for (int s = 0; s < 60 * 2; s++) water.Step(1 / 60.0, 0, 0);
        double shipped = water.Shipped;
        Assert.True(shipped > 5, $"shipped {shipped:0.0} m³ in 2 s with 1 m over the bulwark");
        Assert.True(water.Depth.Max() > 0.3);

        // The sea drops below the deck: freeing ports and the sill-top flow empty it again.
        SetSea(water, -3);
        for (int s = 0; s < 60 * 60; s++) water.Step(1 / 60.0, 0, 0);
        Assert.True(water.Volume < shipped * 0.05, $"still {water.Volume:0.0} m³ aboard after a minute");
        Assert.Equal(water.Shipped - water.Lost, water.Volume, 6);
    }

    /// <summary>A walled channel 5 wide and 30 long with the sea over a low sill at its head (j = 0).</summary>
    private static double ChannelRunout(double seaVelocity)
    {
        var water = new DeckWater(5, 30, 1);
        for (int j = 0; j < 30; j++)
            for (int i = 0; i < 5; i++)
            {
                int c = water.Index(i, j);
                if (i == 0 || i == 4 || j == 29) water.Kind[c] = DeckWater.CellKind.Solid;
                else if (j == 0) { water.Kind[c] = DeckWater.CellKind.Sea; water.Sill[c] = 0.2; water.SeaLevel[c] = 1.5; }
            }
        water.SeaVelocityY = seaVelocity;
        for (int s = 0; s < 60; s++) water.Step(1 / 60.0, 0, 0);
        for (int i = 1; i < 4; i++) water.SeaLevel[water.Index(i, 0)] = -1; // the crest passes; the sill keeps the rest aboard
        for (int s = 0; s < 120; s++) water.Step(1 / 60.0, 0, 0);
        double sum = 0, moment = 0;
        for (int j = 1; j < 29; j++)
            for (int i = 1; i < 4; i++) { sum += water.Depth[water.Index(i, j)]; moment += water.Depth[water.Index(i, j)] * j; }
        return moment / sum;
    }

    [Fact]
    public void WaterComingAboardAtSpeedKeepsRunning()
    {
        double still = ChannelRunout(0), underWay = ChannelRunout(9);
        Assert.True(underWay > still + 3, $"centre of the water {still:0.0} m from the bow stopped, {underWay:0.0} m under way");
    }
}

public class BowSeaTests(ITestOutputHelper log)
{
    [Fact]
    public void StemWaveGrowsWithSpeedSquaredAndStaysAtTheBow()
    {
        double full = BowSea.StemWave(9, 150, 300), half = BowSea.StemWave(4.5, 150, 300);
        Assert.InRange(full, 2, 3);
        Assert.Equal(4, full / half, 2);
        Assert.True(BowSea.StemWave(9, 0, 300) < 0.01);
    }

    [Fact]
    public void SwellUpOnlyAtTheBowAndOnlyUnderWay()
    {
        Assert.Equal(1, BowSea.SwellUp(9, 0, 300));
        Assert.Equal(1, BowSea.SwellUp(0, 150, 300));
        Assert.InRange(BowSea.SwellUp(9, 150, 300), 1.3, 1.4);
    }

    /// <summary>
    /// Times per hour the sea tops the forecastle bulwark at the stem, heading into it at
    /// <paramref name="speed"/> m/s in a wind of <paramref name="wind"/> m/s.
    /// </summary>
    private static int GreenSeasPerHour(double wind, double speed)
    {
        var hull = new HullParticulars();
        var sea = new SeaState(3, new WeatherState(SeaFrame.Rad(270), wind, 1, 0, 20_000, 0));
        var heading = SeaFrame.Rad(270);
        var ship = new ShipState { Heading = heading, Surge = speed };
        var (fe, fn) = SeaFrame.HeadingVector(heading);
        var motion = new HullMotion { RollPeriod = 16 };
        const double dt = 1 / 10.0, sinkage = -1.6, trim = 1.0, deck = 12.5, bulwark = 1.3;
        int events = 0;
        bool over = false;
        for (double t = 0; t < 3900; t += dt)
        {
            ship.East += fe * speed * dt;
            ship.North += fn * speed * dt;
            motion.Step(dt, sea.Waves, hull, ship, t);
            if (t < 300) continue;
            var att = new HullAttitude(motion.Heave - sinkage, motion.Pitch + Math.Atan2(trim, hull.Length), motion.Roll);
            double level = BowSea.LevelAboveDeck(sea.Waves, hull, ship, att, t, hull.Length * 0.48, 0, deck);
            if (!over && level > bulwark) events++;
            over = level > bulwark - 0.3 && (over || level > bulwark);
        }
        return events;
    }

    [Fact]
    public void GreenWaterIsAStormAtSpeedThingAndSlowingDownStopsIt()
    {
        int gale = GreenSeasPerHour(21, 9), storm = GreenSeasPerHour(27, 9), stormSlow = GreenSeasPerHour(27, 4), force7 = GreenSeasPerHour(15, 9);
        log.WriteLine($"green seas per hour: force 7 at 17 kn {force7}, gale at 17 kn {gale}, storm at 17 kn {storm}, storm at 8 kn {stormSlow}");
        Assert.Equal(0, force7);
        Assert.True(storm >= 6, "a storm at full speed should be shipping water every few minutes");
        Assert.True(stormSlow * 3 < storm, "slowing down should mostly stop it");
        Assert.True(gale < storm);
    }
}
