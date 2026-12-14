using DeepWater.Game.Instruments;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Development helper: deterministic screenshots from the command line, for reviewing changes
/// without a human at the keyboard (hello, whichever AI inherits this).
///
///   godot --path . -- --shot=out.png --view=bridge --frames=120 --time=13:30 --lock=0
///
/// Views: bridge, wing, deck, bow, fore, windlass, breakwater, stern, aft, haddock, helm. Quits after the shot.
///   --examine=radar|ecdis|conning|ais|load   lean in to read that bridge screen
///   --retro=off|crisp|ps1|chunky             picture mode (default: the game's default)
///   --size=1280x720                          window size
///   --weather=fair|cloudy|rain|showers|gale|thunder|fog   hold that weather (default: the timeline)
///   --wipers=auto|off|intermittent|slow|fast  wiper switch
///   --spray=0.9 [--sprayat=12]               throw a bow spray burst of that strength, N frames before the shot
///   --greenwater=2 [--greenat=40]            dump a sea that many metres over the forecastle bulwark, N frames before the shot
///   --roll=25 [--rollat=60]                   heel her that many degrees N frames before the shot, and let her roll
///   --lashings=1 [--lashat=20]               wear the lashings of the tallest exposed stack that much (1 = it goes), N frames before the shot
///   --at=x,y,z,yaw,pitch                     stand there instead (ship-local metres, radians)
///   --puddles=0.8                            hold every deck puddle at that fill (0..1) for the shot
/// </summary>
public partial class DevShots : Node
{
    private string? _path;
    private int _frames = 120;
    private PlayerController _player = null!;
    private ShipController _ship = null!;
    private BridgeInstruments _instruments = null!;
    private RetroView _retro = null!;
    private string? _examine;
    private double _spray;
    private int _sprayAt = 12;
    private double _green;
    private int _greenAt = 40;
    private double _lash;
    private double _puddles = -1;
    private double _roll;
    private int _rollAt = 60;
    private int _lashAt = 20;

    public void Bind(ShipController ship, PlayerController player, BridgeInstruments instruments, RetroView retro)
    {
        _ship = ship;
        _player = player;
        _instruments = instruments;
        _retro = retro;
    }

    public override void _Ready()
    {
        Name = "DevShots";
        var args = OS.GetCmdlineUserArgs().Select(a => a.Split('=', 2)).Where(a => a.Length == 2)
            .GroupBy(a => a[0]).ToDictionary(g => g.Key, g => g.Last()[1]); // a later flag overrides an earlier one
        if (!args.TryGetValue("--shot", out _path)) { SetProcess(false); return; }
        if (args.TryGetValue("--frames", out var f)) _frames = int.Parse(f);
        if (args.TryGetValue("--time", out var t))
        {
            var hm = t.Split(':');
            var now = _ship.Clock.Now;
            _ship.Clock.Restore(now.Date.AddHours(int.Parse(hm[0])).AddMinutes(int.Parse(hm[1])), 1);
            _ship.StartWeather(_ship.SeaSeed); // weather, sea and wet decks for the new time, not the old one
        }
        if (args.TryGetValue("--lock", out var l)) _player.HorizonLock = float.Parse(l, System.Globalization.CultureInfo.InvariantCulture);
        string view = args.GetValueOrDefault("--view", "bridge");
        float bridge = ShipLayout.BridgeDeck, deck = ShipLayout.MainDeck;
        (Vector3 pos, float yaw, float pitch) = view switch
        {
            "wing" => (new Vector3(22, bridge, 111.8f), 0.25f, -0.3f),
            "portwing" => (new Vector3(-22, bridge, 111.8f), 2.65f, -0.6f),
            "deck" => (new Vector3(22.3f, deck, 60), 0f, 0.05f),
            "bow" => (new Vector3(0, deck, -138), Mathf.Pi, 0.12f),
            "fore" => (new Vector3(-21.5f, deck + 1.5f, -95), -0.45f, 0.15f),
            "windlass" => (new Vector3(-4, deck + 1.6f, -137.5f), -0.35f, -0.38f),
            "breakwater" => (new Vector3(-4, deck + 1.6f, -138.5f), Mathf.Pi + 0.25f, -0.3f),
            "stern" => (new Vector3(12, deck, 146), Mathf.Pi + 0.3f, 0.35f),
            "aft" => (new Vector3(-2, deck, 136), Mathf.Pi * 0.75f, -0.1f),
            "haddock" => (new Vector3(1.6f, deck, 139.6f), 2.55f, -0.45f),
            "helm" => (ShipLayout.HelmPosition + new Vector3(0, 0, 0.75f), 0f, -0.32f),
            _ => (new Vector3(1.5f, bridge, 113.5f), 0f, -0.05f),
        };
        if (args.TryGetValue("--at", out var at))
        {
            var n = at.Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            (pos, yaw, pitch) = (new Vector3(n[0], n[1], n[2]), n[3], n[4]);
        }
        _player.LoadFrom(new DeepWater.Sim.PlayerSave(pos.X, pos.Y + 0.05, pos.Z, yaw, pitch, false));
        Input.MouseMode = Input.MouseModeEnum.Visible;

        if (args.TryGetValue("--size", out var size))
        {
            var wh = size.Split('x');
            GetWindow().Size = new Vector2I(int.Parse(wh[0]), int.Parse(wh[1]));
        }
        if (args.TryGetValue("--retro", out var retro))
            _retro.Current = retro switch
            {
                "off" => RetroView.Mode.Off,
                "crisp" => RetroView.Mode.Crisp,
                "chunky" => RetroView.Mode.Chunky,
                _ => RetroView.Mode.Ps1,
            };
        args.TryGetValue("--examine", out _examine);
        if (args.TryGetValue("--weather", out var wx) && Enum.TryParse<DeepWater.Sim.WeatherKind>(wx, true, out var kind))
            _ship.WeatherOverride = kind;
        if (args.TryGetValue("--wipers", out var wp) && Enum.TryParse<DeepWater.Sim.WiperMode>(wp, true, out var mode))
            _ship.Wipers.Mode = mode;
        if (args.TryGetValue("--spray", out var sp)) _spray = double.Parse(sp, System.Globalization.CultureInfo.InvariantCulture);
        if (args.TryGetValue("--sprayat", out var sa)) _sprayAt = int.Parse(sa);
        if (args.TryGetValue("--greenwater", out var gw)) _green = double.Parse(gw, System.Globalization.CultureInfo.InvariantCulture);
        if (args.TryGetValue("--greenat", out var ga)) _greenAt = int.Parse(ga);
        if (args.TryGetValue("--roll", out var rl)) _roll = double.Parse(rl, System.Globalization.CultureInfo.InvariantCulture);
        if (args.TryGetValue("--rollat", out var ra)) _rollAt = int.Parse(ra);
        if (args.TryGetValue("--lashings", out var ls)) _lash = double.Parse(ls, System.Globalization.CultureInfo.InvariantCulture);
        if (args.TryGetValue("--lashat", out var la)) _lashAt = int.Parse(la);
        if (args.TryGetValue("--puddles", out var pd)) _puddles = double.Parse(pd, System.Globalization.CultureInfo.InvariantCulture);
    }

    public override void _Process(double delta)
    {
        // Lean in a little after start, once the screens exist and have drawn.
        if (_examine is not null && _frames == 60 && _instruments.Find(_examine) is { } screen) _player.Examine(screen);
        if (_spray > 0 && _frames == _sprayAt) { _ship.DebugSpray(_spray); GD.Print($"DevShots: spray at frame delta {delta:0.000} s"); }
        if (_green > 0 && _frames == _greenAt) _ship.DebugGreenWater(_green);
        if (_green > 0 && _frames == 1) GD.Print($"DevShots: deck water {_ship.DeckWater.Volume:0} m³, shipped {_ship.DeckWater.Shipped:0} m³");
        if (_roll != 0 && _frames == _rollAt) _ship.DebugRoll(DeepWater.Sim.SeaFrame.Rad(_roll));
        if (_roll != 0 && _frames == 1) GD.Print($"DevShots: roll {DeepWater.Sim.SeaFrame.Deg(_ship.Motion.Roll):0.0}°");
        if (_lash > 0 && _frames == _lashAt) { _ship.DebugLashings(_lash); GD.Print($"DevShots: lashings worn {_lash}"); }
        if (_lash > 0 && _frames == 1) GD.Print($"DevShots: {_ship.ContainersLostCount} boxes lost, {_ship.Cargo.Count} aboard");
        if (_puddles >= 0) _ship.DebugPuddles(_puddles); // held every frame: the shot is of this level
        if (_puddles >= 0 && _frames == 1) GD.Print($"DevShots: puddles {_ship.Puddles.Litres:0} litres, rain {_ship.WeatherNow.Rain:0.00}");
        if (--_frames > 0) return;
        var image = GetViewport().GetTexture().GetImage();
        image.SavePng(_path!);
        GD.Print($"DevShots: saved {_path}");
        GetTree().Quit();
    }
}
