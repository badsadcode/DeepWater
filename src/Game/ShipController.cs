using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Owns the voyage simulation: clock, ship dynamics, hull motion, sea, cargo. Runs first each frame
/// (negative process priority) so everything else reads a consistent state.
/// Godot-facing glue only: the maths lives in DeepWater.Sim and is unit-tested there.
/// </summary>
public partial class ShipController : Node
{
    public HullParticulars Hull { get; } = ShipLayout.Hull;
    public ShipDynamics Dynamics { get; private set; } = null!;
    public HullMotion Motion { get; } = new();
    public VoyageClock Clock { get; private set; } = null!;
    public CargoPlan Cargo { get; private set; } = null!;
    public FloatingCondition Condition { get; private set; }
    public WaveField Waves { get; private set; } = WaveField.Calm;
    public Route Route { get; private set; } = Geo.Routes[1];
    public IReadOnlyList<string> Itinerary => new[] { Route.From, Route.To };

    /// <summary>Lat/lon of the sea frame's origin. The sim runs in metres from here.</summary>
    public LatLon Origin { get; private set; }
    public ulong SeaSeed { get; private set; } = 1947;

    public ShipState State => Dynamics.State;
    public LatLon Position => Geo.FromLocal(Origin, State.East, State.North);

    /// <summary>Ship's attitude and vertical offset relative to the calm design waterline: everything the world anchor needs.</summary>
    public Transform3D Pose { get; private set; } = Transform3D.Identity;

    public event Action? CargoChanged;

    public override void _Ready()
    {
        Name = "ShipController";
        ProcessPriority = -100;
        NewVoyage(Geo.Routes[1], new DateTime(2026, 3, 9, 3, 47, 0));
    }

    /// <summary>Starts at sea on the given route, a few hours out, on autopilot along the first ocean leg.</summary>
    public void NewVoyage(Route route, DateTime start)
    {
        Route = route;
        // Rotterdam → New York: start in the Western Approaches, past the Lizard, heading out into the Atlantic.
        int leg = Math.Min(4, route.Waypoints.Count - 2);
        var a = route.Waypoints[leg];
        var b = route.Waypoints[leg + 1];
        Origin = a;            // the ship starts at the sea frame's origin
        double e = 0, n = 0;
        double course = Geo.InitialCourse(a, b);

        Clock = new VoyageClock(start);
        Cargo = CargoPlan.Generate(ShipLayout.Bays, ShipLayout.Rows, ShipLayout.HoldTiers, ShipLayout.DeckTiers,
            Itinerary, 0.72, 20260309, ShipLayout.StackAllowed);
        Dynamics = new ShipDynamics(Hull)
        {
            State = new ShipState
            {
                East = e, North = n, Heading = course, Surge = 9.0,
                Telegraph = TelegraphOrder.FullAhead, Rpm = Telegraph.RpmFraction(TelegraphOrder.FullAhead),
                AutopilotOn = true, AutopilotHeading = course,
            },
        };
        SetWeather(new Wind(SeaFrame.Rad(245), 11), SeaSeed);
        RefreshCondition();
    }

    public void SetWeather(Wind wind, ulong seed)
    {
        SeaSeed = seed;
        Dynamics.Wind = wind;
        Waves = WaveField.ForWind(wind.Speed, wind.From, seed);
    }

    /// <summary>Call after any container moves: draft, trim, GM, roll period and windage follow the cargo.</summary>
    public void RefreshCondition()
    {
        Condition = Hydrostatics.Evaluate(Hull, Cargo);
        Dynamics.Condition = Condition;
        Motion.RollPeriod = Math.Clamp(Condition.RollPeriod, 8, 60);
        CargoChanged?.Invoke();
    }

    public override void _Process(double delta)
    {
        double sim = Clock.Advance(delta);
        Dynamics.Step(sim);

        // Steady heel from the beam wind: heeling moment / (Δ·g·GM).
        var (_, windY, _) = Dynamics.WindForces(State);
        double lever = Condition.LateralWindage > 0 ? 12.0 : 0; // m above the centre of lateral resistance, roughly
        Motion.SteadyHeel = Condition.GM > 0.05
            ? Math.Clamp(windY * lever / (Condition.DisplacementTonnes * 1000 * SeaFrame.Gravity * Condition.GM), -0.2, 0.2)
            : 0;
        Motion.Step(sim, Waves, Hull, State, Clock.Seconds);

        double pitch = Motion.Pitch + Math.Atan2(Condition.Trim, Hull.Length);
        double heave = Motion.Heave - Condition.Sinkage(Hull);
        Pose = new Transform3D(GodotSea.Attitude(State.Heading, pitch, Motion.Roll), new Vector3(0, (float)heave, 0));
    }

    public void LoadFrom(VoyageSave save)
    {
        Route = Geo.Routes.FirstOrDefault(r => r.Id == save.RouteId) ?? Route;
        Origin = save.Origin;
        Clock.Restore(save.ShipTime, save.TimeRate);
        Dynamics.State = save.Ship;
        Cargo = save.Cargo.ToPlan();
        SetWeather(new Wind(save.WindFrom, save.WindSpeed), save.SeaSeed);
        RefreshCondition();
    }

    public VoyageSave ToSave(PlayerSave player) => new()
    {
        RouteId = Route.Id,
        ShipTime = Clock.Now,
        TimeRate = Clock.Rate,
        Origin = Origin,
        Ship = State.Clone(),
        Player = player,
        Cargo = CargoSave.From(Cargo),
        WindFrom = Dynamics.Wind.From,
        WindSpeed = Dynamics.Wind.Speed,
        SeaSeed = SeaSeed,
    };
}
