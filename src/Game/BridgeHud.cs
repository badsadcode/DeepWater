using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Placeholder instruments as text. The real ones belong on the bridge consoles (see docs/ARCHITECTURE.md);
/// until then this tells you everything a watchkeeper would glance at.
/// </summary>
public partial class BridgeHud : CanvasLayer
{
    private ShipController _ship = null!;
    private PlayerController _player = null!;
    private Label _instruments = null!, _prompt = null!, _toast = null!, _help = null!;
    private float _toastTimer;

    private const string HelpText =
        "WASD walk · Shift sprint · Space jump · E use · H horn · J ???\n" +
        "At the helm: A/D wheel (or autopilot ±1°) · W/S telegraph · Space midships · P autopilot · Z/X bow thruster\n" +
        "[ / ] time compression · F5 save · F9 load · F6 horizon comfort · Esc mouse · F1 hide help";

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
        _toast.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop);
        _toast.Position += new Vector2(0, 90);
        _help.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        _help.Position += new Vector2(16, -78);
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
        _toastTimer = 5;
    }

    public override void _Process(double delta)
    {
        if (Input.IsActionJustPressed(Controls.Help)) _help.Visible = !_help.Visible;
        _toastTimer -= (float)delta;
        _toast.Visible = _toastTimer > 0;
        _prompt.Text = _player.Focus?.Prompt ?? "";

        var s = _ship.State;
        var c = _ship.Condition;
        var pos = _ship.Position;
        var wind = _ship.Dynamics.Wind;
        var next = NextWaypoint(pos);
        string rate = _ship.Clock.SkipUntil is { } until ? $"skipping to {until:HH:mm}" : $"×{_ship.Clock.Rate:0}";
        _instruments.Text =
            $"{_ship.Clock.Now:ddd dd MMM  HH:mm:ss}   {rate}\n" +
            $"POS  {Lat(pos.Lat)}  {Lon(pos.Lon)}   {Geo.Ports[_ship.Route.From].Name} → {Geo.Ports[_ship.Route.To].Name}\n" +
            $"HDG  {Deg(s.Heading):000.0}°   COG {Deg(s.CourseOverGround):000.0}°   ROT {SeaFrame.Deg(s.YawRate) * 60:+0;-0;0}°/min\n" +
            $"SOG  {s.SpeedOverGround * SeaFrame.KnotsPerMetrePerSecond:0.0} kn   {Telegraph.Label(s.Telegraph)}   RPM {s.Rpm * 100:0}%\n" +
            $"RUDDER {Side(s.Rudder)}   WHEEL {Side(s.RudderOrder)}   {(s.AutopilotOn ? $"AUTOPILOT {Deg(s.AutopilotHeading):000}°" : "HAND STEERING")}" +
            $"{(Mathf.Abs((float)s.BowThruster) > 0.01f ? $"   BOW THRUSTER {(s.BowThruster > 0 ? "STBD" : "PORT")}" : "")}\n" +
            $"WIND {Deg(wind.From):000}° {wind.Speed * SeaFrame.KnotsPerMetrePerSecond:0} kn   SEA Hs {_ship.Waves.SignificantHeight:0.0} m   ROLL {SeaFrame.Deg(_ship.Motion.Roll):+0.0;-0.0}°  PITCH {SeaFrame.Deg(_ship.Motion.Pitch):+0.0;-0.0}°\n" +
            $"DRAFT {c.MeanDraft:0.0} m   TRIM {Math.Abs(c.Trim):0.00} m {(c.Trim >= 0 ? "by stern" : "by head")}   GM {c.GM:0.00} m   ROLL PERIOD {c.RollPeriod:0} s\n" +
            (next is { } wp ? $"NEXT WP {Geo.DistanceNm(pos, wp):0.0} nm  brg {Deg(Geo.InitialCourse(pos, wp)):000}°   " : "") +
            $"{_ship.Cargo.Count} boxes aboard" +
            (_player.AtHelm ? "\n— AT THE HELM —" : "");
    }

    private LatLon? NextWaypoint(LatLon pos)
    {
        // The first waypoint ahead of us along the route: the closest one whose bearing is within 90° of the course.
        var s = _ship.State;
        LatLon? best = null;
        double bestDist = double.MaxValue;
        foreach (var wp in _ship.Route.Waypoints)
        {
            double brg = Geo.InitialCourse(pos, wp);
            double d = Geo.DistanceNm(pos, wp);
            if (Math.Abs(SeaFrame.WrapDelta(brg - s.Heading)) < Math.PI / 2 && d > 0.5 && d < bestDist) { best = wp; bestDist = d; }
        }
        return best;
    }

    private static double Deg(double rad) => SeaFrame.Deg(SeaFrame.WrapHeading(rad));

    private static string Side(double rad) =>
        Math.Abs(rad) < SeaFrame.Rad(0.5) ? "MIDSHIPS" : $"{Math.Abs(SeaFrame.Deg(rad)):0}° {(rad > 0 ? "STBD" : "PORT")}";

    private static string Lat(double v) => $"{Math.Abs((int)v):00}°{Math.Abs(v % 1) * 60:00.0}'{(v >= 0 ? "N" : "S")}";

    private static string Lon(double v) => $"{Math.Abs((int)v):000}°{Math.Abs(v % 1) * 60:00.0}'{(v >= 0 ? "E" : "W")}";
}
