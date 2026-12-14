using Godot;

namespace DeepWater.Game;

/// <summary>
/// Development helper: deterministic screenshots from the command line, for reviewing changes
/// without a human at the keyboard (hello, whichever AI inherits this).
///
///   godot --path . -- --shot=out.png --view=bridge --frames=120 --time=13:30 --lock=0
///
/// Views: bridge, wing, deck, bow, stern, aft, haddock. Quits after the shot.
/// </summary>
public partial class DevShots : Node
{
    private string? _path;
    private int _frames = 120;
    private PlayerController _player = null!;
    private ShipController _ship = null!;

    public void Bind(ShipController ship, PlayerController player)
    {
        _ship = ship;
        _player = player;
    }

    public override void _Ready()
    {
        Name = "DevShots";
        var args = OS.GetCmdlineUserArgs().Select(a => a.Split('=', 2)).Where(a => a.Length == 2).ToDictionary(a => a[0], a => a[1]);
        if (!args.TryGetValue("--shot", out _path)) { SetProcess(false); return; }
        if (args.TryGetValue("--frames", out var f)) _frames = int.Parse(f);
        if (args.TryGetValue("--time", out var t))
        {
            var hm = t.Split(':');
            var now = _ship.Clock.Now;
            _ship.Clock.Restore(now.Date.AddHours(int.Parse(hm[0])).AddMinutes(int.Parse(hm[1])), 1);
        }
        if (args.TryGetValue("--lock", out var l)) _player.HorizonLock = float.Parse(l, System.Globalization.CultureInfo.InvariantCulture);
        string view = args.GetValueOrDefault("--view", "bridge");
        float bridge = ShipLayout.BridgeDeck, deck = ShipLayout.MainDeck;
        (Vector3 pos, float yaw, float pitch) = view switch
        {
            "wing" => (new Vector3(22, bridge, 111.8f), 0.25f, -0.3f),
            "deck" => (new Vector3(22.3f, deck, 60), 0f, 0.05f),
            "bow" => (new Vector3(0, deck, -138), Mathf.Pi, 0.12f),
            "stern" => (new Vector3(12, deck, 146), Mathf.Pi + 0.3f, 0.35f),
            "aft" => (new Vector3(-2, deck, 136), Mathf.Pi * 0.75f, -0.1f),
            "haddock" => (new Vector3(1.6f, deck, 139.6f), 2.55f, -0.45f),
            _ => (new Vector3(1.5f, bridge, 113.5f), 0f, -0.05f),
        };
        _player.LoadFrom(new DeepWater.Sim.PlayerSave(pos.X, pos.Y + 0.05, pos.Z, yaw, pitch, false));
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    public override void _Process(double delta)
    {
        if (--_frames > 0) return;
        var image = GetViewport().GetTexture().GetImage();
        image.SavePng(_path!);
        GD.Print($"DevShots: saved {_path}");
        GetTree().Quit();
    }
}
