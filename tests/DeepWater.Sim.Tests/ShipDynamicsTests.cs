using DeepWater.Sim;
using Xunit;
using Xunit.Abstractions;

namespace DeepWater.Sim.Tests;

/// <summary>
/// Handling targets for a ~300 m laden container ship. Ranges, not exact figures: the point is that
/// it feels like a ship, and that a tuning change that makes it feel like a speedboat fails here.
/// </summary>
public class ShipDynamicsTests(ITestOutputHelper log)
{
    [Fact]
    public void NavFullSettlesNearServiceSpeed()
    {
        var ship = Harness.LadenShip(order: TelegraphOrder.NavigationFull);
        Harness.Run(ship, 3600);
        log.WriteLine($"speed {ship.State.SpeedKnots:F1} kn");
        Assert.InRange(ship.State.SpeedKnots, 20, 23.5);
    }

    [Fact]
    public void GatheringWayTakesMinutes()
    {
        var ship = Harness.LadenShip();
        ship.State.Telegraph = TelegraphOrder.FullAhead;
        Harness.Run(ship, 60);
        log.WriteLine($"after 1 min {ship.State.SpeedKnots:F2} kn");
        Assert.True(ship.State.SpeedKnots < 3, "a laden ship does not leap forward");
        Harness.Run(ship, 540);
        log.WriteLine($"after 10 min {ship.State.SpeedKnots:F2} kn");
        Assert.InRange(ship.State.SpeedKnots, 8, 19);
    }

    [Fact]
    public void CrashStopTakesKilometres()
    {
        var ship = Harness.LadenShip(11.3 * 0.8, TelegraphOrder.FullAhead);
        Harness.Run(ship, 600); // settle
        double startN = ship.State.North;
        ship.State.Telegraph = TelegraphOrder.FullAstern;
        double t = 0;
        while (ship.State.Surge > 0 && t < 3600) { ship.Step(0.5); t += 0.5; }
        double distance = ship.State.North - startN;
        log.WriteLine($"stopped in {distance:F0} m ({distance / Harness.Hull.Length:F1} L), {t / 60:F1} min");
        Assert.InRange(distance / Harness.Hull.Length, 5, 18);
        Assert.InRange(t / 60, 4, 20);
    }

    [Fact]
    public void HardOverTurnHasRealisticTacticalDiameter()
    {
        var ship = Harness.LadenShip(11.3 * 0.8, TelegraphOrder.FullAhead);
        Harness.Run(ship, 300);
        ship.State.RudderOrder = SeaFrame.Rad(35);
        double minE = double.MaxValue, maxE = double.MinValue;
        double turned = 0, last = ship.State.Heading, t = 0;
        while (turned < 2 * Math.PI && t < 3600)
        {
            ship.Step(0.5); t += 0.5;
            turned += SeaFrame.WrapDelta(ship.State.Heading - last);
            last = ship.State.Heading;
            minE = Math.Min(minE, ship.State.East);
            maxE = Math.Max(maxE, ship.State.East);
        }
        double diameter = maxE - minE;
        log.WriteLine($"tactical diameter ≈ {diameter:F0} m = {diameter / Harness.Hull.Length:F2} L, full circle {t / 60:F1} min, speed in turn {ship.State.SpeedKnots:F1} kn, ROT {SeaFrame.Deg(ship.State.YawRate) * 60:F0}°/min");
        Assert.True(turned > 0, "starboard rudder must turn to starboard");
        Assert.InRange(diameter / Harness.Hull.Length, 2.5, 5.5);
        Assert.InRange(t / 60, 5, 20);
    }

    [Fact]
    public void KickAheadSteersAStoppedShip()
    {
        var ship = Harness.LadenShip();
        ship.State.RudderOrder = SeaFrame.Rad(35);
        ship.State.Rudder = SeaFrame.Rad(35);
        ship.State.Telegraph = TelegraphOrder.HalfAhead;
        Harness.Run(ship, 90);
        log.WriteLine($"after a 90 s kick: heading {SeaFrame.Deg(ship.State.Heading):F1}°, speed {ship.State.SpeedKnots:F2} kn");
        Assert.InRange(SeaFrame.Deg(ship.State.Heading), 2, 45);
    }

    [Fact]
    public void BowThrusterWorksStoppedButNotAtSea()
    {
        var stopped = Harness.LadenShip();
        stopped.State.BowThruster = 1;
        Harness.Run(stopped, 120);
        var fast = Harness.LadenShip(11, TelegraphOrder.NavigationFull);
        fast.State.BowThruster = 1;
        Harness.Run(fast, 120);
        double turnStopped = SeaFrame.Deg(stopped.State.Heading);
        double turnFast = SeaFrame.Deg(SeaFrame.WrapDelta(fast.State.Heading));
        log.WriteLine($"thruster 2 min: stopped {turnStopped:F2}°, at sea {turnFast:F3}°");
        Assert.InRange(turnStopped, 1, 30);
        Assert.InRange(Math.Abs(turnFast), 0, 0.01);
    }

    [Fact]
    public void BeamWindPushesAStoppedShipDownwind()
    {
        var ship = Harness.LadenShip();
        ship.Wind = new Wind(SeaFrame.Rad(270), 15); // westerly gale-ish: from the west, ship heading north
        Harness.Run(ship, 300);
        log.WriteLine($"drift {ship.State.East:F0} m east, sway {ship.State.Sway:F2} m/s");
        Assert.True(ship.State.East > 20, "wind from the west must push the ship east");
    }

    [Fact]
    public void AutopilotHoldsAndChangesCourse()
    {
        var ship = Harness.LadenShip(9, TelegraphOrder.FullAhead);
        ship.State.AutopilotOn = true;
        ship.State.AutopilotHeading = SeaFrame.Rad(30);
        Harness.Run(ship, 900);
        double err = SeaFrame.Deg(SeaFrame.WrapDelta(ship.State.Heading - ship.State.AutopilotHeading));
        log.WriteLine($"heading error after 15 min {err:F2}°, rudder {SeaFrame.Deg(ship.State.Rudder):F1}°");
        Assert.InRange(Math.Abs(err), 0, 1.0);
        Assert.InRange(Math.Abs(SeaFrame.Deg(ship.State.YawRate)), 0, 0.05);
    }

    [Fact]
    public void RudderAndEngineMoveAtFiniteRates()
    {
        var ship = Harness.LadenShip();
        ship.State.RudderOrder = SeaFrame.Rad(35);
        ship.State.Telegraph = TelegraphOrder.NavigationFull;
        ship.Step(5);
        Assert.InRange(SeaFrame.Deg(ship.State.Rudder), 12, 13);
        Assert.InRange(ship.State.Rpm, 0.05, 0.06);
    }
}
