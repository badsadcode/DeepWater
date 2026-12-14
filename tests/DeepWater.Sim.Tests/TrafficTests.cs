using DeepWater.Sim;
using Xunit;

namespace DeepWater.Sim.Tests;

public class TrafficTests
{
    private static Vessel Target(double e, double n, double courseDeg, double speed) => new()
    {
        Mmsi = 1, Name = "T", Type = VesselType.Tanker, Length = 200, East = e, North = n, Course = SeaFrame.Rad(courseDeg), Speed = speed,
    };

    [Fact]
    public void HeadOnIsACollisionCourse()
    {
        // We head north at 10 m/s; target 10 km north heading south at 5 m/s.
        var e = Collision.Assess(0, 0, 0, 10, Target(0, 10_000, 180, 5));
        Assert.Equal(10_000, e.Range, 3);
        Assert.Equal(0, e.Cpa, 3);
        Assert.Equal(10_000 / 15.0, e.Tcpa, 3);
        Assert.True(e.IsDangerous(tcpaLimit: 20 * 60));
    }

    [Fact]
    public void ParallelOvertakerHasCpaEqualToBeamDistance()
    {
        var e = Collision.Assess(0, 0, 0, 5, Target(1000, -3000, 0, 8));
        Assert.Equal(1000, e.Cpa, 3);
        Assert.Equal(1000, e.Tcpa, 3);
        Assert.Equal(SeaFrame.Rad(180 - 18.4349), e.Bearing, 3);
    }

    [Fact]
    public void PassedTargetsHaveNegativeTcpa()
    {
        var e = Collision.Assess(0, 0, 0, 10, Target(500, -2000, 180, 5));
        Assert.True(e.Tcpa < 0);
        Assert.False(e.IsDangerous());
    }

    [Fact]
    public void TrafficStaysPopulatedAndInRangeAsWeSail()
    {
        var own = new ShipState { Surge = 10 };
        var traffic = new TrafficSim(5, 7);
        traffic.Populate(own, initial: true);
        Assert.Equal(7, traffic.Vessels.Count);
        for (int i = 0; i < 6 * 360; i++) // six hours, 10 s steps
        {
            own.North += 10 * 10;
            traffic.Step(10, own);
            Assert.Equal(7, traffic.Vessels.Count);
            Assert.All(traffic.Vessels, v => Assert.True(Math.Sqrt(Math.Pow(v.East - own.East, 2) + Math.Pow(v.North - own.North, 2)) <= TrafficSim.DespawnRange));
        }
        Assert.Equal(traffic.Vessels.Count, traffic.Vessels.Select(v => v.Mmsi).Distinct().Count());
    }

    [Fact]
    public void SameSeedSameShips()
    {
        var a = new TrafficSim(9); a.Populate(new ShipState(), true);
        var b = new TrafficSim(9); b.Populate(new ShipState(), true);
        Assert.Equal(a.Vessels.Select(v => (v.Name, v.East, v.Course)), b.Vessels.Select(v => (v.Name, v.East, v.Course)));
    }
}

public class RouteProgressTests
{
    [Fact]
    public void NextWaypointIsAheadAndDistanceToGoShrinks()
    {
        var route = Geo.Routes.Single(r => r.Id == "rotterdam-newyork");
        var atLizard = route.Waypoints[4];
        var outbound = Geo.InitialCourse(atLizard, route.Waypoints[5]);
        int next = Geo.NextWaypoint(route, atLizard, outbound);
        Assert.Equal(5, next);
        double dtg = Geo.DistanceToGoNm(route, atLizard, next);
        Assert.InRange(dtg, 2700, 3200);
        var later = Geo.FromLocal(atLizard, Math.Sin(outbound) * 100_000, Math.Cos(outbound) * 100_000);
        Assert.True(Geo.DistanceToGoNm(route, later, Geo.NextWaypoint(route, later, outbound)) < dtg - 50);
    }
}
