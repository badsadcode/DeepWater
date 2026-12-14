using DeepWater.Sim;
using Xunit;
using Xunit.Abstractions;

namespace DeepWater.Sim.Tests;

public class CargoTests(ITestOutputHelper log)
{
    private static readonly string[] Itinerary = { "PLGDN", "NLRTM", "USNYC" };

    [Fact]
    public void BuryingARotterdamBoxUnderNewYorkBoxesIsFlaggedBeforeAndAfter()
    {
        var plan = new CargoPlan(4, 4, 2, 4);
        var rtm = new Box("RTM0001", "NLRTM", 20);
        plan.Place(rtm, 1, 1);

        var nyc = new Box("NYC0001", "USNYC", 18);
        var buried = plan.PreviewBuried(nyc, 1, 1, Itinerary);
        Assert.Equal(new[] { rtm }, buried);            // the cargo plan warns before the lift

        plan.Place(nyc, 1, 1);
        plan.Place(new Box("NYC0002", "USNYC", 18), 1, 1);
        plan.Place(new Box("NYC0003", "USNYC", 18), 1, 1);

        var (due, restows) = plan.DischargeList("NLRTM", Itinerary);
        Assert.Single(due);
        Assert.Equal(3, restows);                       // you'll meet those three again in Rotterdam
    }

    [Fact]
    public void WellPlannedStackHasNoOverstows()
    {
        var plan = new CargoPlan(2, 2, 1, 3);
        plan.Place(new Box("A", "USNYC", 20), 0, 0);
        plan.Place(new Box("B", "NLRTM", 20), 0, 0);
        Assert.Empty(plan.FindOverstows(Itinerary));
        Assert.Empty(plan.PreviewBuried(new Box("C", "NLRTM", 10), 0, 0, Itinerary));
    }

    [Fact]
    public void GeneratedLoadIsReproducibleAndClean()
    {
        var a = CargoPlan.Generate(17, 17, 8, 6, Itinerary, 0.8, 7);
        var b = CargoPlan.Generate(17, 17, 8, 6, Itinerary, 0.8, 7);
        Assert.Equal(a.All().Select(x => x.Box), b.All().Select(x => x.Box));
        Assert.Empty(a.FindOverstows(Itinerary));
        log.WriteLine($"{a.Count} boxes");
        Assert.InRange(a.Count, 1500, 3300);
    }

    [Fact]
    public void ContainersOnlyComeOffTheTop()
    {
        var plan = new CargoPlan(1, 1, 1, 2);
        plan.Place(new Box("LOW", "NLRTM", 20), 0, 0);
        plan.Place(new Box("TOP", "NLRTM", 20), 0, 0);
        Assert.Equal("TOP", plan.LiftTop(0, 0)!.Id);
        Assert.Equal("LOW", plan.LiftTop(0, 0)!.Id);
        Assert.Null(plan.LiftTop(0, 0));
    }

    [Fact]
    public void TheSameBoxCannotBeAboardTwice()
    {
        var plan = new CargoPlan(2, 1, 1, 2);
        var box = new Box("DUP", "NLRTM", 20);
        plan.Place(box, 0, 0);
        Assert.Throws<InvalidOperationException>(() => plan.Place(box, 1, 0));
    }
}

public class HydrostaticsTests(ITestOutputHelper log)
{
    private static readonly HullParticulars Hull = new();

    [Fact]
    public void TypicalLoadFloatsSensibly()
    {
        var c = Hydrostatics.Evaluate(Hull, CargoPlan.Generate(17, 17, 8, 6, new[] { "NLRTM" }, 0.8, 1));
        log.WriteLine($"Δ {c.DisplacementTonnes:F0} t, draft {c.MeanDraft:F2} m, trim {c.Trim:F2} m, KG {c.KG:F2}, GM {c.GM:F2} m, roll {c.RollPeriod:F1} s, windage {c.LateralWindage:F0} m² @ {c.WindageCentre:F0} m");
        Assert.InRange(c.MeanDraft, 9.5, 15);
        Assert.InRange(c.GM, 0.8, 5);
        Assert.InRange(c.RollPeriod, 15, 40);
        Assert.InRange(Math.Abs(c.Trim), 0, 3);
    }

    [Fact]
    public void MoreCargoSitsDeeper()
    {
        var light = Hydrostatics.Evaluate(Hull, CargoPlan.Generate(17, 17, 8, 6, new[] { "NLRTM" }, 0.3, 1));
        var full = Hydrostatics.Evaluate(Hull, CargoPlan.Generate(17, 17, 8, 6, new[] { "NLRTM" }, 0.9, 1));
        Assert.True(full.MeanDraft > light.MeanDraft + 1);
        Assert.True(full.LateralWindage > light.LateralWindage, "taller stacks catch more wind");
    }

    [Fact]
    public void HeavyBoxesHighMakeTheShipTender()
    {
        var plan = CargoPlan.Generate(17, 17, 8, 6, new[] { "NLRTM" }, 0.6, 1);
        var before = Hydrostatics.Evaluate(Hull, plan);
        int n = 0;
        for (int b = 0; b < plan.Bays; b++)
            for (int r = 0; r < plan.Rows; r++)
                while (plan.CanPlace(b, r)) plan.Place(new Box($"HEAVY{n++}", "NLRTM", 30), b, r);
        var after = Hydrostatics.Evaluate(Hull, plan);
        log.WriteLine($"GM {before.GM:F2} → {after.GM:F2}, roll period {before.RollPeriod:F1} → {after.RollPeriod:F1} s");
        Assert.True(after.GM < before.GM);
        Assert.True(after.RollPeriod > before.RollPeriod, "a tender ship rolls slowly");
    }

    [Fact]
    public void LoadingTheBowTrimsByTheHead()
    {
        var plan = new CargoPlan(17, 17, 8, 6);
        var even = Hydrostatics.Evaluate(Hull, plan);
        for (int r = 0; r < plan.Rows; r++)
            for (int t = 0; t < plan.MaxTiers; t++)
                plan.Place(new Box($"BOW{r}-{t}", "NLRTM", 28), 0, r);
        var bowHeavy = Hydrostatics.Evaluate(Hull, plan);
        log.WriteLine($"trim {even.Trim:F2} → {bowHeavy.Trim:F2} m");
        Assert.True(bowHeavy.Trim < even.Trim, "weight forward = trim by the head (more negative)");
    }
}
