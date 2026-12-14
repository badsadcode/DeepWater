using DeepWater.Game.Instruments;
using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Builds the first playable: a laden container ship in the Western Approaches at 03:47, on autopilot
/// for New York, with a crew of five and one cat. Everything is assembled in code so the scene file
/// stays trivial and the wiring is readable in one place.
///
/// Scene graph:
///   Main (Node)
///   ├─ ShipController             simulation (runs first)
///   ├─ RetroView                  low-res picture: the 3D world renders in here (F7 cycles modes)
///   │   └─ World (SubViewport)
///   │       └─ Scene
///   │           ├─ WorldEnvironment
///   │           ├─ Rain                   falling streaks around the camera (not indoors)
///   │           ├─ World (WorldAnchor)    inverse ship pose: sea, sky lights, traffic, everything not aboard
///   │           │   ├─ SkyAndSun, Ocean, Traffic
///   │           │   └─ LostContainers         boxes the sea took off the foredeck, adrift
///   │           └─ Ship (ShipBuilder)     static, at the origin: hull, house, bridge, cargo
///   │               ├─ HelmStation, Horn, Instruments (5 screens)
///   │               ├─ Wipers (blades + console switch), BowSpray, DeckWater (green water)
///   │               ├─ RainSplashes (drops landing around you), Puddles (rain standing on deck)
///   │               ├─ crew…, Haddock
///   │               └─ Player
///   ├─ WeatherAudio               wind, rain, thunder (muffled indoors)
///   ├─ Hud
///   ├─ SaveSystem
///   └─ DevShots
///
/// Input reaches the player through Main (see <see cref="_UnhandledInput"/>), not viewport propagation.
/// </summary>
public partial class Main : Node
{
    private const string Crew = "res://assets/generated/crew/";

    public override void _Ready()
    {
        Controls.Register();

        var ship = new ShipController();
        AddChild(ship);
        _retro = new RetroView();
        AddChild(_retro);
        var scene = _retro.Scene;

        var world = new WorldAnchor();
        world.Bind(ship);
        var sky = new SkyAndSun();
        sky.Bind(ship, world);
        var ocean = new OceanSurface();
        ocean.Bind(ship);
        scene.AddChild(new WorldEnvironment { Environment = sky.Environment });
        scene.AddChild(world);
        world.AddChild(sky);
        world.AddChild(ocean);
        var traffic = new TrafficView();
        traffic.Bind(ship);
        world.AddChild(traffic);

        var model = new ShipBuilder();
        scene.AddChild(model);
        _model = model;
        model.BuildCargo(ship.Cargo);
        model.AddChild(new HelmStation { Name = "Helm" });
        model.AddChild(new ShipHorn());
        var wipers = new BridgeWipers();
        wipers.Bind(ship, model.WindowGlass);
        model.AddChild(wipers);
        var spray = new SprayView();
        spray.Bind(ship, sky);
        model.AddChild(spray);
        var lostBoxes = new LostContainersView();
        lostBoxes.Bind(ship, model);
        world.AddChild(lostBoxes);
        ship.ContainersLost += _ => model.BuildCargo(ship.Cargo);
        var deckWater = new DeckWaterView();
        deckWater.Bind(ship);
        model.AddChild(deckWater);
        var instruments = new BridgeInstruments();
        instruments.Bind(ship, sky);
        model.AddChild(instruments);

        var player = new PlayerController();
        player.Bind(ship);
        model.AddChild(player);
        player.Position = ShipLayout.HelmPosition + new Vector3(2, 0.1f, 2.5f);

        float deck = ShipLayout.MainDeck, bridge = ShipLayout.BridgeDeck;
        model.AddChild(new CrewMember(Crew + "004_deck-officer-skinner.glb", "Officer Skinner", "Idle",
            new[] { new Vector3(-4, bridge, 109.6f) }, Mathf.Pi,
            "Steady on two-six-five. Coffee's in the pantry.", "Radar's quiet. Too quiet. No, it's just quiet.",
            "If the cat gets on the chart table again, it's your watch."));
        model.AddChild(new CrewMember(Crew + "003_bosun-vertex.glb", "Bosun Vertex", "Hammer",
            new[] { new Vector3(22.4f, deck, 100), new Vector3(22.4f, deck, 40), new Vector3(22.4f, deck, -20), new Vector3(22.4f, deck, -60) }, Mathf.Pi,
            "Lashings are fine. Mostly.", "Mind the rust on bay nine. I'm getting to it.", "That cat has been in every hold on this ship."));
        model.AddChild(new CrewMember(Crew + "001_able-seaman-mesh.glb", "AB Mesh", "Hammer",
            new[] { new Vector3(-6, deck, -133.5f) }, -Mathf.Pi / 2,
            "Chipping rust. Forever. It's a lifestyle.", "You can see dolphins from up here sometimes."));
        model.AddChild(new CrewMember(Crew + "002_engineer-bonebridge.glb", "Engineer Bonebridge", "Weld",
            new[] { new Vector3(10, deck, 142.4f) }, 0,
            "Mooring winch brake. Don't ask.", "Engine room's twelve degrees warmer than your cabin. You're welcome to visit."));
        model.AddChild(new CrewMember(Crew + "005_cook-lowpoly.glb", "Cook Lowpoly", "Drink",
            new[] { new Vector3(-5, deck, 139) }, 0,
            "Fish on Friday. If someone catches one.", "Haddock gets the scraps. Haddock is not a fish, before you ask."));
        // Deck work stops in a gale: everyone on the main deck goes inside until it blows through.
        foreach (var crew in model.GetChildren().OfType<CrewMember>().Where(c => c.Position.Y < bridge - 1))
            crew.OffDeck = () => _ship.WeatherNow.Beaufort >= 8;

        var rain = new RainView();
        rain.Bind(ship, sky);
        scene.AddChild(rain);
        var weatherAudio = new WeatherAudio();
        weatherAudio.Bind(ship, player, sky);
        AddChild(weatherAudio);
        var splashes = new RainSplashView();
        splashes.Bind(ship, sky, player);
        model.AddChild(splashes);
        var puddles = new PuddleView();
        puddles.Bind(ship, player, splashes, weatherAudio);
        model.AddChild(puddles);

        var haddock = new Haddock();
        haddock.Bind(player);
        model.AddChild(haddock);

        var hud = new BridgeHud();
        hud.Bind(ship, player);
        AddChild(hud);

        var saves = new SaveSystem();
        saves.Bind(ship, player, model);
        AddChild(saves);

        var shots = new DevShots();
        shots.Bind(ship, player, instruments, _retro);
        AddChild(shots);

        var c = ship.Condition;
        GD.Print($"Deep Water: {Geo.Ports[ship.Route.From].Name} → {Geo.Ports[ship.Route.To].Name}, {ship.Route.DistanceNm:0} nm. " +
                 $"{ship.Cargo.Count} boxes, draft {c.MeanDraft:0.0} m, GM {c.GM:0.00} m, roll period {c.RollPeriod:0} s. Haddock is aboard.");
        var wx = ship.WeatherNow;
        GD.Print($"Weather (seed {ship.SeaSeed}): {ship.Weather.KindAt(ship.Clock.Now)}, {Forecast.Compass(wx.WindFrom)} force {wx.Beaufort}, " +
                 $"rain {wx.Rain:0.00}, visibility {wx.Visibility / SeaFrame.MetresPerNauticalMile:0.0} nm, Hs {ship.Waves.SignificantHeight:0.0} m. " +
                 $"Forecast: {ship.LastForecast}");

        _player = player;
        _ship = ship;
    }

    private PlayerController _player = null!;
    private RetroView _retro = null!;
    private ShipController _ship = null!;
    private ShipBuilder _model = null!;
    private bool _crewInside;

    private static readonly WeatherKind?[] WeatherCycle =
        { null, WeatherKind.Fair, WeatherKind.Cloudy, WeatherKind.Rain, WeatherKind.Showers, WeatherKind.Gale, WeatherKind.Storm, WeatherKind.Thunder, WeatherKind.Fog };

    public override void _UnhandledInput(InputEvent e) => _player.HandleInput(e);

    public override void _Process(double delta)
    {
        if (Input.IsActionJustPressed(Controls.ComfortCycle))
        {
            _player.HorizonLock = _player.HorizonLock switch { < 0.25f => 0.5f, < 0.75f => 1f, _ => 0f };
            Notifications.Post($"Horizon comfort: {_player.HorizonLock * 100:0}% (0 = horizon moves, 100 = horizon level)");
        }
        if (Input.IsActionJustPressed(Controls.RetroCycle)) _retro.Cycle();
        if (Input.IsActionJustPressed(Controls.WeatherCycle))
        {
            int i = Array.IndexOf(WeatherCycle, _ship.WeatherOverride);
            _ship.WeatherOverride = WeatherCycle[(i + 1) % WeatherCycle.Length];
            Notifications.Post(_ship.WeatherOverride is { } k ? $"Weather held: {k} (F8 to change, test only)" : "Weather: following the forecast");
        }
        _model.SetWeather((float)_ship.Wetness);
        bool heavy = _ship.WeatherNow.Beaufort >= 8;
        if (heavy != _crewInside)
        {
            _crewInside = heavy;
            Notifications.Post(heavy
                ? "Bosun Vertex: “Right, everyone off the deck till this blows through. Lashings can wait. So can the rust.”"
                : "Bosun Vertex: “Weather's easing. Back to it, lads.”");
        }
        if (Input.IsActionJustPressed(Controls.TimeFaster)) _ship.Clock.Faster();
        if (Input.IsActionJustPressed(Controls.TimeSlower)) _ship.Clock.Slower();
    }
}
