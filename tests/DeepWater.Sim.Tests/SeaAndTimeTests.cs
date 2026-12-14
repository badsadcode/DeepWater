using DeepWater.Sim;
using Xunit;
using Xunit.Abstractions;

namespace DeepWater.Sim.Tests;

public class WaveTests(ITestOutputHelper log)
{
    [Fact]
    public void WindSeaMatchesPiersonMoskowitzHeight()
    {
        var sea = WaveField.ForWind(12, SeaFrame.Rad(240), 3);
        double expected = 0.21 * 12 * 12 / 9.81;
        log.WriteLine($"Hs {sea.SignificantHeight:F2} m (expected {expected:F2}), periods {string.Join(", ", sea.Waves.Select(w => w.Period.ToString("F1")))}");
        Assert.InRange(sea.SignificantHeight, expected * 0.99, expected * 1.01);
        Assert.All(sea.Waves, w => Assert.True(w.Steepness * w.WaveNumber * w.Amplitude * sea.Waves.Count < 1.0));
    }

    [Fact]
    public void PhaseStaysPreciseFarFromTheOrigin()
    {
        var sea = new WaveField(new[] { new Wave(0, 100, 1, 0.5, 0) });
        // A wave travelling north, 100 m long: 3,000 km north is a whole number of wavelengths.
        double near = sea.HeightAt(0, 0, 0);
        double far = sea.HeightAt(0, 3_000_000, 0);
        Assert.Equal(near, far, 6);
    }

    [Fact]
    public void WavesTravelTheWayTheyClaim()
    {
        var w = new Wave(SeaFrame.Rad(90), 100, 1, 0.5, 0);       // travelling east
        var sea = new WaveField(new[] { w });
        double dt = 1.0;
        double shift = w.AngularFrequency / w.WaveNumber * dt;    // phase speed
        Assert.Equal(sea.HeightAt(0, 0, 0), sea.HeightAt(shift, 0, dt), 9);
    }

    [Fact]
    public void LongShipIgnoresShortChop()
    {
        var hull = new HullParticulars();
        var ship = new ShipState();
        var chop = new WaveField(new[] { new Wave(0, 20, 0.5, 0.5, 0) });
        var swell = new WaveField(new[] { new Wave(0, 600, 0.5, 0.2, 0) });
        var m = new HullMotion();
        double chopPitch = 0, swellPitch = 0;
        for (double t = 0; t < 60; t += 0.5)
        {
            chopPitch = Math.Max(chopPitch, Math.Abs(m.Targets(chop, hull, ship, t).Pitch));
            swellPitch = Math.Max(swellPitch, Math.Abs(m.Targets(swell, hull, ship, t).Pitch));
        }
        Assert.True(swellPitch > chopPitch * 3, $"swell {swellPitch}, chop {chopPitch}");
    }

    [Fact]
    public void BeamSwellNearRollPeriodBuildsARoll()
    {
        var hull = new HullParticulars();
        var ship = new ShipState { Heading = 0 };
        // Swell from the west with a ~25 s period hits the beam of a north-bound ship.
        double k = Math.Pow(2 * Math.PI / 25, 2) / SeaFrame.Gravity;
        var swell = new WaveField(new[] { new Wave(SeaFrame.Rad(90), 2 * Math.PI / k, 1.5, 0.1, 0) });
        var m = new HullMotion { RollPeriod = 25 };
        double maxRoll = 0;
        for (double t = 0; t < 600; t += 0.1)
        {
            m.Step(0.1, swell, hull, ship, t);
            maxRoll = Math.Max(maxRoll, Math.Abs(m.Roll));
        }
        log.WriteLine($"max roll {SeaFrame.Deg(maxRoll):F1}°");
        Assert.InRange(SeaFrame.Deg(maxRoll), 2, 40);
    }
}

public class ClockTests
{
    [Fact]
    public void CompressionAndDrop()
    {
        var clock = new VoyageClock(new DateTime(2026, 3, 1, 3, 47, 0));
        clock.Faster(); clock.Faster();
        Assert.Equal(5, clock.Rate);
        Assert.Equal(10, clock.Advance(2));
        string? reason = null;
        clock.DroppedToNormal += r => reason = r;
        clock.DropToNormal("Vessel closing, CPA 0.4 nm");
        Assert.Equal(1, clock.Rate);
        Assert.Equal("Vessel closing, CPA 0.4 nm", reason);
    }

    [Fact]
    public void SleepUntilStopsExactlyOnTime()
    {
        var clock = new VoyageClock(new DateTime(2026, 3, 1, 3, 47, 0));
        clock.SkipTo(7);
        while (clock.SkipUntil is not null) clock.Advance(1);
        Assert.Equal(new DateTime(2026, 3, 1, 7, 0, 0), clock.Now);
        Assert.Equal(1, clock.Rate);
    }

    [Fact]
    public void SunRisesInTheEastAndIsSouthAtNoonInEurope()
    {
        var morning = Celestial.SunDirection(52, new DateTime(2026, 3, 21, 7, 0, 0));
        var noon = Celestial.SunDirection(52, new DateTime(2026, 3, 21, 12, 0, 0));
        var night = Celestial.SunDirection(52, new DateTime(2026, 3, 21, 3, 47, 0));
        Assert.True(morning.East > 0.5);
        Assert.True(noon.North < 0 && noon.Up > 0.4);
        Assert.True(night.Up < 0);
    }
}

public class GeoTests(ITestOutputHelper log)
{
    [Theory]
    [InlineData("gdansk-rotterdam", 850, 1000)] // round Skagen: too big for the Kiel Canal
    [InlineData("rotterdam-newyork", 3200, 3700)]
    [InlineData("singapore-shanghai", 1950, 2400)]
    [InlineData("yokohama-vancouver", 4050, 4600)]
    public void RoutesHaveRealisticLengths(string id, double min, double max)
    {
        var route = Geo.Routes.Single(r => r.Id == id);
        log.WriteLine($"{id}: {route.DistanceNm:F0} nm");
        Assert.InRange(route.DistanceNm, min, max);
        Assert.Equal(Geo.Ports[route.From].Position, route.Waypoints[0]);
        Assert.Equal(Geo.Ports[route.To].Position, route.Waypoints[^1]);
    }

    [Fact]
    public void LocalPlaneRoundTrips()
    {
        var origin = Geo.Ports["NLRTM"].Position;
        var p = new LatLon(52.3, 3.1);
        var (e, n) = Geo.ToLocal(origin, p);
        var back = Geo.FromLocal(origin, e, n);
        Assert.Equal(p.Lat, back.Lat, 4);
        Assert.Equal(p.Lon, back.Lon, 4);
    }
}

public class SaveTests
{
    [Fact]
    public void VoyageRoundTripsThroughJson()
    {
        var plan = CargoPlan.Generate(6, 5, 2, 3, new[] { "NLRTM", "USNYC" }, 0.7, 9);
        var save = new VoyageSave
        {
            RouteId = "rotterdam-newyork",
            ShipTime = new DateTime(2026, 3, 1, 3, 47, 0),
            TimeRate = 30,
            Origin = Geo.Ports["NLRTM"].Position,
            Ship = new ShipState { East = 1234.5, North = -99, Heading = 4.2, Surge = 9.1, Telegraph = TelegraphOrder.HalfAhead, AutopilotOn = true },
            Player = new PlayerSave(22.1, 11, -64.2, 1.2, -0.1, false), // halfway along the deck, in the rain
            Cargo = CargoSave.From(plan),
            SeaSeed = 77,
        };
        var back = SaveSerializer.FromJson(SaveSerializer.ToJson(save));
        Assert.Equal(save.Player, back.Player);
        Assert.Equal(TelegraphOrder.HalfAhead, back.Ship.Telegraph);
        Assert.Equal(save.Ship.East, back.Ship.East);
        Assert.Equal(plan.All().Select(x => (x.Slot, x.Box)), back.Cargo.ToPlan().All().Select(x => (x.Slot, x.Box)));
    }

    [Fact]
    public void RefusesSavesFromTheFuture()
    {
        var json = SaveSerializer.ToJson(new VoyageSave
        {
            Ship = new ShipState(), Player = new PlayerSave(0, 0, 0, 0, 0, false), Cargo = CargoSave.From(new CargoPlan(1, 1, 1, 1)),
        }).Replace("\"Version\": 1", "\"Version\": 99");
        Assert.Throws<InvalidDataException>(() => SaveSerializer.FromJson(json));
    }
}
