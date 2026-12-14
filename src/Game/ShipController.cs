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
    public WaveField Waves => Sea.Waves;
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

    // ---- weather

    /// <summary>The voyage's weather, a deterministic function of <see cref="SeaSeed"/> and the clock.</summary>
    public WeatherTimeline Weather { get; private set; } = new(1947);

    /// <summary>The weather right now (mean wind; <see cref="ShipDynamics.Wind"/> carries the gusts).</summary>
    public WeatherState WeatherNow { get; private set; }

    /// <summary>The waves: they lag the wind, and swing round slowly when it shifts.</summary>
    public SeaState Sea { get; private set; } = null!;

    /// <summary>Debug/testing: hold one kind of weather instead of the timeline (F8 cycles). Not saved.</summary>
    public WeatherKind? WeatherOverride
    {
        get => _override;
        set
        {
            _override = value;
            WeatherNow = CurrentWeather();
            Sea.Reset(WeatherNow); // jump straight to the developed sea: it's a test switch, not weather
            Wetness = GlassWetness = WeatherNow.Rain > 0.1 ? 1 : 0;
            SettlePuddles();
        }
    }
    private WeatherKind? _override;

    /// <summary>How wet the decks are, 0..1. Rain wets them in minutes; they dry in about half an hour.</summary>
    public double Wetness { get; private set; }

    /// <summary>How wet the bridge windows are from rain, 0..1. Glass beads up in seconds, not minutes.</summary>
    public double GlassWetness { get; private set; }

    /// <summary>Rainwater standing on deck: fills in rain, drains and dries, runs to the low side as she rolls.</summary>
    public DeckPuddles Puddles { get; } = DeckPuddles.ForShip();

    /// <summary>Sunshine on deck, 0..1: the sun's height and the cloud (it dries the puddles).</summary>
    public double Sunshine
    {
        get
        {
            var sun = Celestial.SunDirection(Position.Lat, Clock.Now);
            return Math.Clamp(sun.Up / 0.3, 0, 1) * (1 - WeatherNow.Cloud);
        }
    }

    private void SettlePuddles() => Puddles.Settle(WeatherNow.Rain, WeatherNow.WindSpeed, Sunshine);

    /// <summary>Debug/testing: fill every puddle to this fraction of full.</summary>
    public void DebugPuddles(double fill)
    {
        for (int i = 0; i < Puddles.Sites.Length; i++) Puddles.Depth[i] = Puddles.Sites[i].MaxDepth * Math.Clamp(fill, 0, 1.2);
    }

    /// <summary>The latest shipping forecast (text) and when it was broadcast.</summary>
    public string LastForecast { get; private set; } = "";
    public DateTime LastForecastTime { get; private set; }
    private DateTime _nextForecast;
    private bool _restricted;

    /// <summary>A seed whose weather opens the game the way the design brief does: 03:47, rain, a fresh breeze.</summary>
    public static ulong OpeningSeed(DateTime start)
    {
        for (ulong seed = 1947; seed < 1947 + 500; seed++)
        {
            var w = new WeatherTimeline(seed).At(start);
            if (w.Rain > 0.45 && w.WindSpeed is > 10 and < 17 && w.Thunder < 0.1) return seed;
        }
        return 1947;
    }

    // ---- spray and wipers

    /// <summary>A slam at the bow threw spray, of this strength (0.15..1). Fired from the sim step.</summary>
    public event Action<double>? SprayBurst;

    /// <summary>The bridge window wipers: one switch, every front pane (see the console panel).</summary>
    public Wipers Wipers { get; } = new();

    /// <summary>Salt water sitting on the bridge windows, 0..1: blown spume in a gale, and the odd slam big enough to reach.</summary>
    public double WindowSalt { get; private set; }

    /// <summary>How fast water is landing on the windows right now, 0..1: rain, spume, spray arriving. Drives the wipers.</summary>
    public double WindowWater { get; private set; }

    /// <summary>Stem to bridge front, metres: how far spray has to fly to hit the windows.</summary>
    public static float BowToBridge => ShipLayout.HalfLength + ShipLayout.HouseFront;

    /// <summary>Spray-throwing slams at the bow since the voyage (session) began.</summary>
    public int Slams { get; private set; }

    // ---- green water

    /// <summary>The sea against the bow, water on the foredeck and the lashings of the stacks it reaches (see Sim.ForedeckSea).</summary>
    public ForedeckSea Foredeck { get; } = new();

    /// <summary>Water on the foredeck: a shallow-water grid over the forecastle and the first bays.</summary>
    public DeckWater DeckWater => Foredeck.Water;

    /// <summary>The sea just came over the bow as solid water: m³ per second at the start of the episode.</summary>
    public event Action<double>? GreenSea;

    /// <summary>A deck stack let go: the boxes that went over the side, with the slots they stood in.</summary>
    public event Action<IReadOnlyList<(Slot Slot, Box Box)>>? ContainersLost;

    /// <summary>Ship's attitude against the calm design waterline, static and dynamic together.</summary>
    public HullAttitude Attitude { get; private set; }

    /// <summary>Green seas shipped this session (episodes, not waves of water inside one).</summary>
    public int GreenSeas => Foredeck.GreenSeas;

    /// <summary>Containers lost overboard this voyage (saved).</summary>
    public int ContainersLostCount { get; private set; }

    private double _lastGreenWarning = double.NegativeInfinity;
    private double _lastLashingWarning = double.NegativeInfinity;
    private double _lastRollWarning = double.NegativeInfinity;
    private bool _parametric, _heavy;

    /// <summary>Roll period against the GM swing: the parametric-roll alarm.</summary>
    public RollMonitor RollMonitor { get; } = new();

    /// <summary>Testing: give her a roll of this many radians (DevShots --roll).</summary>
    public void DebugRoll(double radians) => Motion.Kick(radians);

    /// <summary>Testing: dump this much sea over the forecastle bulwark (DevShots --greenwater).</summary>
    public void DebugGreenWater(double metresOver) => Foredeck.Surge = metresOver;

    /// <summary>
    /// Testing: wear the lashings of the exposed stack carrying the most deck boxes by <paramref name="wear"/>
    /// (1 = part them now). DevShots --lashings.
    /// </summary>
    public void DebugLashings(double wear)
    {
        var stack = Foredeck.Lashings.Stacks
            .Where(s => s.State != LashingState.Parted && Cargo.Stack(s.Bay, s.Row).Count > Cargo.HoldTiers)
            .OrderByDescending(s => Cargo.Stack(s.Bay, s.Row).Count)
            .ThenByDescending(s => Math.Abs(s.Row - (Cargo.Rows - 1) / 2.0)) // outboard first: they go over the side
            .FirstOrDefault();
        if (stack is null) return;
        stack.Wear = Math.Min(1, stack.Wear + wear);
        _debugWorn = true; // the lashing model reports it next step, as if the sea had done it
    }
    private bool _debugWorn;

    /// <summary>Testing: throw spray as if the bow had just slammed (DevShots --spray).</summary>
    public void DebugSpray(double strength) => SprayBurst?.Invoke(strength);

    private readonly BowSpray _bowSpray = new();
    private readonly List<(double At, double Strength)> _sprayInFlight = new();
    private double _splash;

    /// <summary>Other shipping within radar range.</summary>
    public TrafficSim Traffic { get; private set; } = new(1);

    /// <summary>Targets currently breaking the CPA limits (CPA &lt; 1 nm within 12 min), by MMSI, with their assessment.</summary>
    public IReadOnlyDictionary<uint, Encounter> Alarms => _alarms;
    private readonly Dictionary<uint, Encounter> _alarms = new();
    private readonly HashSet<uint> _announced = new();

    /// <summary>Past positions for the chart display, one every <see cref="TrackInterval"/> sim-seconds.</summary>
    public IReadOnlyList<LatLon> Track => _track;
    private readonly List<LatLon> _track = new();
    private double _trackTimer;
    public const double TrackInterval = 30;
    public const int TrackLength = 720;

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
        StartWeather(OpeningSeed(start));
        StartTraffic();
        RefreshCondition();
    }

    private void StartTraffic()
    {
        Traffic = new TrafficSim(SeaSeed ^ 0x5EA5);
        Traffic.Populate(State, initial: true);
        _alarms.Clear();
        _announced.Clear();
        _track.Clear();
    }

    /// <summary>Weather and sea for this seed at the current clock time. The sea starts fully developed.</summary>
    public void StartWeather(ulong seed)
    {
        SeaSeed = seed;
        Weather = new WeatherTimeline(seed);
        WeatherNow = CurrentWeather();
        Sea = new SeaState(seed, WeatherNow);
        Dynamics.Wind = new Wind(WeatherNow.WindFrom, WeatherNow.WindSpeed);
        Wetness = GlassWetness = WeatherNow.Rain > 0.1 ? 1 : 0;
        SettlePuddles();
        _restricted = WeatherNow.RestrictedVisibility;
        _nextForecast = NextBroadcast(Clock.Now);
        LastForecast = Forecast.For(Weather, Position, Clock.Now);
        LastForecastTime = Clock.Now;
    }

    private WeatherState CurrentWeather()
    {
        var w = Weather.At(Clock.Now);
        return _override is { } kind ? WeatherTimeline.Typical(kind, w.WindFrom) : w;
    }

    /// <summary>Wind, sea, wet decks, the visibility alarm and the forecast. Sim time, so it all speeds up with compression.</summary>
    private void StepWeather(double sim)
    {
        WeatherNow = CurrentWeather();
        Sea.Step(sim, WeatherNow);
        double gust = Weather.Gust(Clock.Seconds, WeatherNow.WindSpeed);
        Dynamics.Wind = new Wind(WeatherNow.WindFrom, WeatherNow.WindSpeed * gust);

        Wetness = WeatherNow.Rain > 0.05
            ? Math.Min(1, Wetness + sim * WeatherNow.Rain / 90)
            : Math.Max(0, Wetness - sim / 1800);
        GlassWetness = WeatherNow.Rain > 0.03
            ? Math.Min(1, GlassWetness + sim * (0.05 + WeatherNow.Rain * 0.25))
            : Math.Max(0, GlassWetness - sim / 900);

        if (WeatherNow.RestrictedVisibility != _restricted)
        {
            _restricted = WeatherNow.RestrictedVisibility;
            if (_restricted)
            {
                Clock.DropToNormal($"Restricted visibility, {WeatherNow.Visibility / SeaFrame.MetresPerNauticalMile:0.0} nm");
                Notifications.Post("Restricted visibility: safe speed, radar watch, and one prolonged blast at least every 2 minutes (hold H).");
            }
            else Notifications.Post("Visibility improving.");
        }

        if (Clock.Now >= _nextForecast)
        {
            LastForecast = Forecast.For(Weather, Position, _nextForecast);
            LastForecastTime = _nextForecast;
            _nextForecast = NextBroadcast(Clock.Now);
            Notifications.Post($"Shipping forecast, {LastForecastTime:HH:mm}. {LastForecast}");
        }
    }

    private static DateTime NextBroadcast(DateTime now)
    {
        for (int day = 0; day < 2; day++)
            foreach (var t in Forecast.Broadcasts)
            {
                var at = now.Date.AddDays(day) + t;
                if (at > now) return at;
            }
        return now.AddHours(6);
    }

    /// <summary>Call after any container moves: draft, trim, GM, roll period and windage follow the cargo.</summary>
    public void RefreshCondition()
    {
        Condition = Hydrostatics.Evaluate(Hull, Cargo);
        Dynamics.Condition = Condition;
        Motion.RollPeriod = Math.Clamp(Condition.RollPeriod, 8, 60);
        Motion.Gm = Condition.GM;
        CargoChanged?.Invoke();
    }

    public override void _Process(double delta)
    {
        double sim = Clock.Advance(delta);
        StepWeather(sim);
        Dynamics.Step(sim);
        Traffic.Step(sim, State);
        WatchTraffic();
        _trackTimer += sim;
        if (_trackTimer >= TrackInterval)
        {
            _trackTimer = 0;
            _track.Add(Position);
            if (_track.Count > TrackLength) _track.RemoveAt(0);
        }

        // Steady heel from the beam wind: heeling moment / (Δ·g·GM).
        var (_, windY, _) = Dynamics.WindForces(State);
        double lever = Condition.LateralWindage > 0 ? 12.0 : 0; // m above the centre of lateral resistance, roughly
        Motion.SteadyHeel = Condition.GM > 0.05
            ? Math.Clamp(windY * lever / (Condition.DisplacementTonnes * 1000 * SeaFrame.Gravity * Condition.GM), -0.2, 0.2)
            : 0;
        Motion.Step(sim, Waves, Hull, State, Clock.Seconds);
        WatchRoll(sim);

        double pitch = Motion.Pitch + Math.Atan2(Condition.Trim, Hull.Length);
        double heave = Motion.Heave - Condition.Sinkage(Hull);
        Pose = new Transform3D(GodotSea.Attitude(State.Heading, pitch, Motion.Roll), new Vector3(0, (float)heave, 0));
        Attitude = new HullAttitude(heave, pitch, Motion.Roll);

        StepSpray(delta, sim);
        StepGreenWater(sim);
        Puddles.Step(sim, WeatherNow.Rain, Dynamics.Wind.Speed, Sunshine, Motion.Roll, pitch);
        Puddles.Flood(DeckWater);
    }

    /// <summary>
    /// The sea against the forecastle, water on deck, the lashings it works at, and the warnings.
    /// Sim time, but only at up to ×5: beyond that a step jumps whole waves, so the deck just drains.
    /// (DeckWater sub-steps internally, so a long frame at ×1 is fine.)
    /// </summary>
    private void StepGreenWater(double sim)
    {
        if (sim <= 0) return;
        // Ask the clock, not the frame time: a slow machine at ×1 still gets green water.
        if (Clock.Rate > 5 || sim > 0.5)
        {
            Foredeck.Clear();
            // The roll still works the lashings (HullMotion integrates it at these rates).
            HandleCargo(Foredeck.Lashings.Step(null, Cargo, Motion.Roll, Motion.RollAcceleration, sim));
            return;
        }

        var outcome = Foredeck.Step(Waves, Hull, State, Attitude, Motion.RollAcceleration, Clock.Seconds, sim, Cargo);
        if (_debugWorn)
        {
            // A forced failure: let the lashing model look again (the deck may be dry, when it doesn't),
            // so it reports and collapses the stack as usual.
            _debugWorn = false;
            outcome.Cargo.AddRange(Foredeck.Lashings.Step(DeckWater, Cargo, Attitude.Roll, 0, 1e-9));
        }

        if (outcome.GreenSeaRate > 0)
        {
            GreenSea?.Invoke(outcome.GreenSeaRate);
            if (Clock.Seconds - _lastGreenWarning > 1200)
            {
                _lastGreenWarning = Clock.Seconds;
                Clock.DropToNormal("Green water over the bow");
                Notifications.Post("Shipping green water over the bow. Reduce speed, or bring the sea fine on the bow. Keep off the foredeck.");
            }
        }

        HandleCargo(outcome.Cargo);
    }

    /// <summary>Warnings and consequences for lashings working loose and stacks going over the side.</summary>
    private void HandleCargo(List<LashingEvent> events)
    {
        if (events.Count == 0) return;
        static string Where(LashingEvent e) => $"bay {e.Bay + 1:D2}, row {e.Row + 1:D2} {SideOf(e.Row)}";

        var working = events.Where(e => e.State == LashingState.Working).ToList();
        if (working.Count > 0 && Clock.Seconds - _lastLashingWarning > 300)
        {
            _lastLashingWarning = Clock.Seconds;
            bool water = working.Any(e => Foredeck.Lashings.Stacks.Any(s => s.Bay == e.Bay && s.Row == e.Row && s.Load > 0));
            string what = working.Count == 1 ? Where(working[0]) : $"{working.Count} stacks, {Where(working[0])} the worst";
            Clock.DropToNormal("Lashings working loose");
            Notifications.Post(water
                ? $"Bosun Vertex: “Lashings are working on {what}. The water's getting at the forward stacks. Ease her down, Captain, or we'll be paying for a lot of trainers.”"
                : $"Bosun Vertex: “Lashings are working on {what}. She's rolling the stacks loose. Change course or speed, Captain, before they go.”");
        }

        var parted = events.Where(e => e.State == LashingState.Parted && e.Lost.Count > 0).ToList();
        if (parted.Count == 0) return;
        int boxes = parted.Sum(e => e.Lost.Count);
        ContainersLostCount += boxes;
        Clock.DropToNormal("Containers lost overboard");
        string from = parted.Count == 1 ? Where(parted[0]) : $"{parted.Count} stacks ({string.Join("; ", parted.Take(3).Select(Where))}{(parted.Count > 3 ? "; …" : "")})";
        Notifications.Post($"CONTAINERS OVERBOARD: {boxes} {(boxes == 1 ? "box" : "boxes")} from {from}. Log the position, warn shipping, and slow down.");
        RefreshCondition();
        foreach (var e in parted) ContainersLost?.Invoke(e.Lost);
    }

    /// <summary>
    /// The bridge's roll monitor: parametric roll (big, building, at twice the period of the GM swing)
    /// and plain heavy rolling. Each warns at most every ten minutes.
    /// </summary>
    private void WatchRoll(double sim)
    {
        RollMonitor.Step(sim, Motion.Roll, HullMotion.Relief(Waves, Hull, State, Clock.Seconds));
        double deg = SeaFrame.Deg(RollMonitor.Amplitude);
        if (RollMonitor.Parametric && !_parametric && Clock.Seconds - _lastRollWarning > 600)
        {
            _lastRollWarning = Clock.Seconds;
            Clock.DropToNormal("Parametric roll");
            Notifications.Post($"PARAMETRIC ROLL: {deg:0}° and building, one roll for every two waves along her. " +
                "Change speed by a third or alter 30° or more, now. Don't wait for it to die down.");
        }
        else if (RollMonitor.Heavy && !_heavy && !RollMonitor.Parametric && Clock.Seconds - _lastRollWarning > 600)
        {
            _lastRollWarning = Clock.Seconds;
            Clock.DropToNormal("Heavy rolling");
            Notifications.Post($"Heavy rolling, {deg:0}°. The stacks won't take much of this: bring the sea off the beam or ease her down.");
        }
        _parametric = RollMonitor.Parametric;
        _heavy = RollMonitor.Heavy;
    }

    /// <summary>"port", "starboard" or "centre" for a row, the way the bosun would say it.</summary>
    public static string SideOf(int row) => row < ShipLayout.Rows / 2 ? "port" : row > ShipLayout.Rows / 2 ? "starboard" : "centre";

    /// <summary>Water depth (m) and its flow (ship-local x/z, m/s) at a point on the foredeck; zero elsewhere.</summary>
    public (float Depth, Vector2 Flow) DeckWaterAt(Vector3 shipLocal)
    {
        int c = ShipLayout.WaterCellAt(shipLocal);
        if (c < 0) return (0, Vector2.Zero);
        return ((float)DeckWater.Depth[c], new Vector2((float)DeckWater.FlowX[c], (float)DeckWater.FlowY[c]));
    }

    /// <summary>
    /// Slams at the bow, the spray that (rarely) flies far enough to hit the bridge windows, spume in
    /// a gale, and the wipers that deal with all of it. Slams run on sim time; the glass and the wipers
    /// on real time, so the blades don't go cartoon-fast under time compression.
    /// </summary>
    private void StepSpray(double real, double sim)
    {
        double headwind = Dynamics.Wind.HeadwindOver(State);
        double burst = _bowSpray.Step(sim, BowSpray.RelativeWater(Waves, Hull, State, Motion, Clock.Seconds));
        if (burst > 0)
        {
            Slams++;
            SprayBurst?.Invoke(burst);
            if (BowSpray.FlightTime(burst, headwind, BowToBridge) is { } flight) _sprayInFlight.Add((Clock.Seconds + flight, burst));
        }

        double landed = 0;
        for (int i = _sprayInFlight.Count - 1; i >= 0; i--)
        {
            if (Clock.Seconds < _sprayInFlight[i].At) continue;
            landed = Math.Max(landed, _sprayInFlight[i].Strength);
            _sprayInFlight.RemoveAt(i);
        }
        _splash = Math.Max(_splash * Math.Exp(-real / 1.2), landed);

        // Force 9 and up, steaming into it: the wind tears the tops off the crests and salt flies everywhere.
        double spume = Math.Clamp((WeatherNow.WindSpeed - 18) / 8, 0, 1) * Math.Clamp((headwind - 15) / 15, 0, 1);
        WindowWater = Math.Clamp(WeatherNow.Rain + spume * 0.5 + _splash, 0, 1);
        // Salt stays until it's wiped or washed: it only fades slowly (rain rinses it into the general wet).
        WindowSalt = Math.Clamp(Math.Max(WindowSalt - real / 600, Math.Max(spume * 0.8, landed)), 0, 1);

        Wipers.Step(real, WindowWater);
    }

    /// <summary>Raises CPA alarms; the first time a target turns dangerous, time compression drops to ×1.</summary>
    private void WatchTraffic()
    {
        _alarms.Clear();
        foreach (var v in Traffic.Vessels)
        {
            var e = Collision.Assess(State, v);
            if (e.IsDangerous())
            {
                _alarms[v.Mmsi] = e;
                if (_announced.Add(v.Mmsi))
                    Clock.DropToNormal($"CPA {e.Cpa / SeaFrame.MetresPerNauticalMile:0.0} nm with {v.Name} in {e.Tcpa / 60:0} min");
            }
            else if (e.Tcpa < 0)
            {
                _announced.Remove(v.Mmsi);
            }
        }
    }

    public void LoadFrom(VoyageSave save)
    {
        Route = Geo.Routes.FirstOrDefault(r => r.Id == save.RouteId) ?? Route;
        Origin = save.Origin;
        Clock.Restore(save.ShipTime, save.TimeRate);
        Dynamics.State = save.Ship;
        Cargo = save.Cargo.ToPlan();
        _override = null;
        StartWeather(save.SeaSeed); // weather is a function of seed and time: nothing else to restore
        StartTraffic(); // traffic isn't saved: a fresh set of ships is generated around wherever you are
        Foredeck.Clear();
        Foredeck.Lashings.Relash();
        RollMonitor.Reset();
        ContainersLostCount = save.ContainersLost;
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
        WindFrom = WeatherNow.WindFrom,   // informational: the weather is recomputed from the seed on load
        WindSpeed = WeatherNow.WindSpeed,
        SeaSeed = SeaSeed,
        ContainersLost = ContainersLostCount,
    };
}
