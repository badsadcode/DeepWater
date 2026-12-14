using DeepWater.Sim;

namespace DeepWater.Sim.Tests;

internal static class Harness
{
    public static readonly HullParticulars Hull = new();

    public static ShipDynamics LadenShip(double speed = 0, TelegraphOrder order = TelegraphOrder.Stop)
    {
        var cargo = CargoPlan.Generate(17, 17, 8, 6, new[] { "NLRTM", "USNYC" }, 0.8, 42);
        return new ShipDynamics(Hull)
        {
            Condition = Hydrostatics.Evaluate(Hull, cargo),
            State = new ShipState { Surge = speed, Telegraph = order, Rpm = Telegraph.RpmFraction(order) },
        };
    }

    public static void Run(ShipDynamics ship, double seconds, double dt = 0.1)
    {
        for (double t = 0; t < seconds; t += dt) ship.Step(dt);
    }
}
