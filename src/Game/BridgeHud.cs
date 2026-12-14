using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// The on-screen overlay. Kept slim: the instruments live on the bridge screens now.
/// By default it shows the clock and, at the helm, a one-line helm readout. F2 shows the full
/// text readout (handy for debugging, or for steering from the bow because you can).
/// </summary>
public partial class BridgeHud : CanvasLayer
{
    private ShipController _ship = null!;
    private PlayerController _player = null!;
    private Label _instruments = null!, _prompt = null!, _toast = null!, _help = null!;
    private float _toastTimer;
    private bool _fullReadout;

    private const string HelpText =
        "WASD walk · Shift sprint · Space jump · E use / read a screen · RMB zoom · H horn · J ???\n" +
        "At the helm: A/D wheel (or autopilot ±1°) · W/S telegraph · Space midships · P autopilot · Z/X bow thruster\n" +
        "Reading a screen: mouse wheel range/zoom · E or Esc step back\n" +
        "[ / ] time compression · F5 save · F9 load · F6 horizon comfort · F7 picture · F8 weather (test) · wipers: E on the console switch · F2 readout · Esc mouse · F1 hide help";

    public void Bind(ShipController ship, PlayerController player)
    {
        _ship = ship;
        _player = player;
    }

    public override void _Ready()
    {
        Name = "Hud";
        var small = new LabelSettings { FontSize = 16, OutlineSize = 5, OutlineColor = new Color(0, 0, 0, 0.8f), FontColor = new Color(0.85f, 0.95f, 0.9f) };
        var big = new LabelSettings { FontSize = 20, OutlineSize = 6, OutlineColor = new Color(0, 0, 0, 0.85f) };

        _instruments = new Label { LabelSettings = small, Position = new Vector2(16, 12) };
        _prompt = new Label { LabelSettings = big, HorizontalAlignment = HorizontalAlignment.Center };
        _toast = new Label { LabelSettings = big, HorizontalAlignment = HorizontalAlignment.Center, Modulate = new Color(1, 0.9f, 0.6f) };
        _help = new Label { LabelSettings = small, Text = HelpText };
        foreach (var l in new[] { _instruments, _prompt, _toast, _help }) AddChild(l);

        _prompt.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        _prompt.Position += new Vector2(0, 60);
        // Centred, 900 px wide, wrapping: a shipping forecast is a paragraph.
        _toast.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _toast.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _toast.OffsetLeft = -450;
        _toast.OffsetRight = 450;
        _toast.OffsetTop = 90;
        _help.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        _help.Position += new Vector2(16, -100);
        _help.GrowVertical = Control.GrowDirection.Begin;

        // A small crosshair dot.
        var dot = new ColorRect { Color = new Color(1, 1, 1, 0.6f), Size = new Vector2(4, 4) };
        AddChild(dot);
        dot.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);

        Notifications.Posted += Toast;
        _ship.Clock.DroppedToNormal += reason => Toast($"Time compression off: {reason}");
    }

    public override void _ExitTree() => Notifications.Posted -= Toast;

    private void Toast(string message)
    {
        _toast.Text = message;
        _toastTimer = 4 + message.Length / 18f; // long enough to read a shipping forecast
    }

    public override void _Process(double delta)
    {
        if (Input.IsActionJustPressed(Controls.Help)) _help.Visible = !_help.Visible;
        if (Input.IsActionJustPressed(Controls.DebugReadout)) _fullReadout = !_fullReadout;
        _toastTimer -= (float)delta;
        _toast.Visible = _toastTimer > 0;
        _prompt.Text = _player.Examining is not null ? "" : _player.Focus?.Prompt ?? "";
        _help.Modulate = new Color(1, 1, 1, _player.Examining is not null ? 0 : 1); // don't print over the screen being read

        var s = _ship.State;
        var c = _ship.Condition;
        var pos = _ship.Position;
        var wind = _ship.Dynamics.Wind;
        string rate = _ship.Clock.SkipUntil is { } until ? $"skipping to {until:HH:mm}" : $"×{_ship.Clock.Rate:0}";
        if (!_fullReadout)
        {
            _instruments.Text = $"{_ship.Clock.Now:HH:mm}   {rate}" +
                (_player.AtHelm
                    ? $"\nAT THE HELM   HDG {Deg(s.Heading):000}°   {Telegraph.Label(s.Telegraph)}   " +
                      (s.AutopilotOn ? $"AUTO {Deg(s.AutopilotHeading):000}°" : $"RUDDER {Side(s.Rudder)}")
                    : "");
            return;
        }
        var next = _ship.Route.Waypoints[Geo.NextWaypoint(_ship.Route, pos, s.Heading)];
        _instruments.Text =
            $"{_ship.Clock.Now:ddd dd MMM  HH:mm:ss}   {rate}\n" +
            $"POS  {Lat(pos.Lat)}  {Lon(pos.Lon)}   {Geo.Ports[_ship.Route.From].Name} → {Geo.Ports[_ship.Route.To].Name}\n" +
            $"HDG  {Deg(s.Heading):000.0}°   COG {Deg(s.CourseOverGround):000.0}°   ROT {SeaFrame.Deg(s.YawRate) * 60:+0;-0;0}°/min\n" +
            $"SOG  {s.SpeedOverGround * SeaFrame.KnotsPerMetrePerSecond:0.0} kn   {Telegraph.Label(s.Telegraph)}   RPM {s.Rpm * 100:0}%\n" +
            $"RUDDER {Side(s.Rudder)}   WHEEL {Side(s.RudderOrder)}   {(s.AutopilotOn ? $"AUTOPILOT {Deg(s.AutopilotHeading):000}°" : "HAND STEERING")}" +
            $"{(Mathf.Abs((float)s.BowThruster) > 0.01f ? $"   BOW THRUSTER {(s.BowThruster > 0 ? "STBD" : "PORT")}" : "")}\n" +
            $"WIND {Deg(wind.From):000}° {wind.Speed * SeaFrame.KnotsPerMetrePerSecond:0} kn   SEA Hs {_ship.Waves.SignificantHeight:0.0} m   ROLL {SeaFrame.Deg(_ship.Motion.Roll):+0.0;-0.0}°  PITCH {SeaFrame.Deg(_ship.Motion.Pitch):+0.0;-0.0}°\n" +
            $"DRAFT {c.MeanDraft:0.0} m   TRIM {Math.Abs(c.Trim):0.00} m {(c.Trim >= 0 ? "by stern" : "by head")}   GM {c.GM:0.00} m   ROLL PERIOD {c.RollPeriod:0} s\n" +
            $"NEXT WP {Geo.DistanceNm(pos, next):0.0} nm  brg {Deg(Geo.InitialCourse(pos, next)):000}°   " +
            $"{_ship.Cargo.Count} boxes aboard{(_ship.ContainersLostCount > 0 ? $", {_ship.ContainersLostCount} LOST OVERBOARD" : "")}{LashingNote()}\n" +
            $"WEATHER {_ship.Weather.KindAt(_ship.Clock.Now)}{(_ship.WeatherOverride is null ? "" : " (held)")}   " +
            $"{Forecast.Compass(_ship.WeatherNow.WindFrom)} {_ship.WeatherNow.Beaufort}   cloud {_ship.WeatherNow.Cloud * 100:0}%   " +
            $"rain {_ship.WeatherNow.Rain * 100:0}%   vis {_ship.WeatherNow.Visibility / SeaFrame.MetresPerNauticalMile:0.0} nm   wet {_ship.Wetness * 100:0}%\n" +
            $"WIPERS {Wipers.Describe(_ship.Wipers.Mode).ToUpperInvariant()}{(_ship.Wipers.Mode == WiperMode.Auto ? $" ({Wipers.Describe(_ship.Wipers.Running)})" : "")}   " +
            $"glass: water {_ship.WindowWater * 100:0}%  salt {_ship.WindowSalt * 100:0}%   bow slams {_ship.Slams}   green seas {_ship.GreenSeas}" +
            (_player.AtHelm ? "\n— AT THE HELM —" : "");
    }

    private string LashingNote()
    {
        int working = _ship.Foredeck.Lashings.Stacks.Count(s => s.State == LashingState.Working);
        return working > 0 ? $"   LASHINGS WORKING: {working} {(working == 1 ? "stack" : "stacks")}" : "";
    }

    private static double Deg(double rad) => SeaFrame.Deg(SeaFrame.WrapHeading(rad));

    private static string Side(double rad) =>
        Math.Abs(rad) < SeaFrame.Rad(0.5) ? "MIDSHIPS" : $"{Math.Abs(SeaFrame.Deg(rad)):0}° {(rad > 0 ? "STBD" : "PORT")}";

    private static string Lat(double v) => $"{Math.Abs((int)v):00}°{Math.Abs(v % 1) * 60:00.0}'{(v >= 0 ? "N" : "S")}";

    private static string Lon(double v) => $"{Math.Abs((int)v):000}°{Math.Abs(v % 1) * 60:00.0}'{(v >= 0 ? "E" : "W")}";
}
