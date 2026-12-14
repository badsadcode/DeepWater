using DeepWater.Sim;
using Xunit;
using Xunit.Abstractions;

namespace DeepWater.Sim.Tests;

public class LashingTests
{
    private readonly ITestOutputHelper log;
    public LashingTests(ITestOutputHelper log) => this.log = log;

    private static CargoPlan Cargo() => CargoPlan.Generate(Foredeck.Bays, Foredeck.Rows, Foredeck.HoldTiers, Foredeck.DeckTiers,
        new[] { "NLRTM", "DEHAM", "GBFXT", "BEANR" }, 0.72, 20260309, Foredeck.StackAllowed);

    [Fact]
    public void GeometryMatchesTheGameLayout()
    {
        var w = Foredeck.Water();
        // Stem: sea. Forecastle centreline ahead of the windlasses: deck. Breakwater tip: a 3 m ridge.
        Assert.Equal(DeckWater.CellKind.Sea, w.Kind[Foredeck.CellAt(0, -150.5)]);
        Assert.Equal(DeckWater.CellKind.Deck, w.Kind[Foredeck.CellAt(0, -142)]);
        Assert.Equal(3.0, w.Bed[Foredeck.CellAt(0, -131)]);
        Assert.Equal(DeckWater.CellKind.Solid, w.Kind[Foredeck.CellAt(0, Foredeck.BayCentreZ(0))]);
        Assert.Equal(-1, Foredeck.CellAt(0, 0));
    }

    [Fact]
    public void OnlyTheOuterStacksAndBayFrontsAreExposed()
    {
        var lashings = new Lashings(Foredeck.Water());
        Assert.NotEmpty(lashings.Stacks);
        Assert.Equal(Enumerable.Range(0, Foredeck.Bays).Sum(b => Enumerable.Range(0, Foredeck.Rows).Count(r => Foredeck.StackAllowed(b, r))), lashings.Stacks.Count);
        Assert.All(lashings.Stacks.Where(s => s.Faces.Count > 0), s => Assert.True(s.Bay <= 1, $"bay {s.Bay} is off the grid"));
        foreach (var bay in new[] { 0, 1 })
        {
            var rows = Enumerable.Range(0, Foredeck.Rows).Where(r => Foredeck.StackAllowed(bay, r)).ToList();
            var outer = lashings.Stacks.Single(s => s.Bay == bay && s.Row == rows.Max());
            Assert.Contains(outer.Faces, f => f.Nx > 0); // the walkway to starboard
            Assert.Contains(lashings.Stacks, s => s.Bay == bay && s.Row == rows.Min() && s.Faces.Any(f => f.Nx < 0));
            // A middle stack has no walkway beside it, only (maybe) a gap ahead.
            var middle = lashings.Stacks.FirstOrDefault(s => s.Bay == bay && s.Row == Foredeck.Rows / 2);
            Assert.True(middle is null || middle.Faces.All(f => f.Nz < 0));
        }
    }

    [Fact]
    public void StillWaterBelowTheHatchTopDoesNothingButRunningWaterClimbsTheBoxes()
    {
        double hatch = Foredeck.HatchAboveDeck;
        Assert.Equal(0, Lashings.FaceLoad(hatch - 0.01, 0));
        Assert.Equal(0, Lashings.FaceLoad(0.02, 15));                 // spray-thin film: nothing behind it
        Assert.True(Lashings.FaceLoad(1.0, 6) > 0, "a metre of water at 6 m/s piles up past the hatch cover");
        Assert.True(Lashings.FaceLoad(2.5, 0) > Lashings.FaceLoad(2.0, 0));
        Assert.True(Lashings.FaceLoad(2.0, 4) > 2 * Lashings.FaceLoad(2.0, 0));
    }

    [Fact]
    public void ASustainedOverloadPartsTheLashingsAndTheUpperTiersGo()
    {
        var water = Foredeck.Water();
        var lashings = new Lashings(water);
        var cargo = Cargo();
        var outer = lashings.Stacks.First(s => s.Faces.Any(f => f.Nx > 0) && cargo.Stack(s.Bay, s.Row).Count - cargo.HoldTiers >= 1);
        int before = cargo.Count, tiers = cargo.Stack(outer.Bay, outer.Row).Count;
        var cell = outer.Faces.First(f => f.Nx > 0).Cell;

        var events = new List<LashingEvent>();
        for (int i = 0; i < 400 && outer.State != LashingState.Parted; i++)
        {
            water.Depth[cell] = 3.0;          // a wall of water a metre and a half up the boxes...
            water.FlowX[cell] = -4;           // ...running inboard into them
            events.AddRange(lashings.Step(water, cargo, 0.1, 0, 0.1));
        }
        Assert.Equal(LashingState.Parted, outer.State);
        Assert.Equal(new[] { LashingState.Working, LashingState.Parted }, events.Where(e => e.Row == outer.Row && e.Bay == outer.Bay).Select(e => e.State));
        var lost = events.Last().Lost;
        Assert.Equal(tiers - cargo.HoldTiers, lost.Count);
        Assert.Equal(before - lost.Count, cargo.Count);
        Assert.Equal(cargo.HoldTiers, cargo.Stack(outer.Bay, outer.Row).Count); // the whole deck stack, down to the hatch cover
        Assert.Equal(lost.Count, lashings.BoxesLost);
    }

    /// <summary>
    /// An hour into a head sea, running the full chain the game runs. Returns boxes lost, stacks
    /// working loose, green seas shipped and the worst load seen.
    /// </summary>
    private (int Lost, int Working, int GreenSeas, double MaxLoad) Hour(double wind, double speed, double minutes = 60)
    {
        var hull = new HullParticulars();
        var sea = new SeaState(3, new WeatherState(SeaFrame.Rad(270), wind, 1, 0, 20_000, 0));
        var heading = SeaFrame.Rad(270);
        var ship = new ShipState { Heading = heading, Surge = speed };
        var (fe, fn) = SeaFrame.HeadingVector(heading);
        var motion = new HullMotion { RollPeriod = 16, Gm = 5.15 }; // the game's opening load
        var deck = new ForedeckSea();
        var cargo = Cargo();
        const double dt = 1 / 20.0, sinkage = -1.6, trim = 1.0;
        double maxLoad = 0;
        for (double t = 0; t < 300 + minutes * 60; t += dt)
        {
            ship.East += fe * speed * dt;
            ship.North += fn * speed * dt;
            motion.Step(dt, sea.Waves, hull, ship, t);
            if (t < 300) continue;
            var att = new HullAttitude(motion.Heave - sinkage, motion.Pitch + Math.Atan2(trim, hull.Length), motion.Roll);
            deck.Step(sea.Waves, hull, ship, att, motion.RollAcceleration, t, dt, cargo);
            foreach (var s in deck.Lashings.Stacks) maxLoad = Math.Max(maxLoad, s.Load);
        }
        int working = deck.Lashings.Stacks.Count(s => s.State == LashingState.Working);
        return (deck.Lashings.BoxesLost, working, deck.GreenSeas, maxLoad);
    }

    [Fact]
    public void AStormAtFullSpeedCostsBoxesAndSlowingDownSavesThem()
    {
        var storm = Hour(27, 9);
        var slow = Hour(27, 4);
        var gale = Hour(21, 9, 20);
        log.WriteLine($"storm 17 kn: {storm}");
        log.WriteLine($"storm  8 kn: {slow}");
        log.WriteLine($"gale  17 kn: {gale}");
        Assert.True(storm.Lost > 0, "an hour of a storm on the nose at sea speed should cost boxes");
        Assert.Equal(0, slow.Lost);
        Assert.Equal(0, gale.Lost);
        Assert.Equal(0, gale.Working);
    }
}
