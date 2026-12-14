using DeepWater.Sim;
using Godot;

namespace DeepWater.Game.Instruments;

/// <summary>
/// X-band radar, north-up, relative motion. A rotating sweep paints echoes that fade until it comes
/// round again; sea clutter near the centre grows with the waves; ARPA vectors show where targets
/// will be in six minutes. Mouse wheel changes range while you're looking at it.
/// </summary>
public partial class RadarDisplay : InstrumentDisplay
{
    private static readonly double[] Ranges = { 0.75, 1.5, 3, 6, 12, 24 }; // nm
    private const double SweepPeriod = 2.5;                                // s: 24 rpm antenna
    private const double VectorMinutes = 6;

    private int _rangeIndex = 3;
    private readonly Vector2 _centre = new(118, 128);
    private const float R = 106;

    public override string Title => "RADAR";
    protected override float RefreshRate => 30;

    public override void HandleInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true } b) return;
        if (b.ButtonIndex == MouseButton.WheelUp) _rangeIndex = Math.Max(0, _rangeIndex - 1);
        if (b.ButtonIndex == MouseButton.WheelDown) _rangeIndex = Math.Min(Ranges.Length - 1, _rangeIndex + 1);
    }

    public override void _Draw()
    {
        var s = Ship.State;
        double range = Ranges[_rangeIndex] * SeaFrame.MetresPerNauticalMile;
        float k = (float)(R / range);
        double sweep = RealTime / SweepPeriod % 1.0 * 2 * Math.PI;

        Background();
        DrawCircle(_centre, R, new Color(P.Echo.R * 0.05f, P.Echo.G * 0.05f, P.Echo.B * 0.04f));

        // Echo brightness: full when the sweep has just passed, fading over one revolution.
        float Glow(double bearing)
        {
            double age = SeaFrame.WrapHeading(sweep - bearing) / (2 * Math.PI);
            return (float)Math.Exp(-age * 2.2);
        }

        // Sea clutter: random each revolution, denser and further out in heavier seas.
        double hs = Ship.Waves.SignificantHeight;
        var rng = new SeededRandom((ulong)(RealTime / SweepPeriod) * 7919 + 13);
        int clutter = (int)(40 + hs * 70);
        float clutterReach = (float)Math.Min(0.45, 0.03 + hs * 0.06) * (float)(6 * 1852 / range);
        for (int i = 0; i < clutter; i++)
        {
            double b = rng.Range(0, 2 * Math.PI);
            float d = (float)(Math.Pow(rng.NextDouble(), 2.2) * clutterReach * R);
            if (d > R) continue;
            DrawRect(new Rect2(Polar(_centre, b, d), Vector2.One), Fade(P.Echo, Glow(b) * 0.7f));
        }

        // Rain clutter: soft speckled patches where the showers are. They sit on a 4 km grid in the
        // sea frame, drift downwind, and you sail through them.
        double rainNow = Ship.WeatherNow.Rain;
        if (rainNow > 0.05)
        {
            const double cell = 4000;
            var (we, wn) = SeaFrame.HeadingVector(Ship.WeatherNow.WindFrom + Math.PI);
            double drift = Ship.WeatherNow.WindSpeed * 0.8 * Ship.Clock.Seconds % 1e7;
            double ox = s.East - we * drift, oy = s.North - wn * drift; // grid moves with the wind
            int reach = (int)Math.Ceiling(range / cell) + 1;
            int gx0 = (int)Math.Floor(ox / cell), gy0 = (int)Math.Floor(oy / cell);
            var speckle = new SeededRandom((ulong)(RealTime / SweepPeriod) * 104729 + 7);
            for (int gx = gx0 - reach; gx <= gx0 + reach; gx++)
            for (int gy = gy0 - reach; gy <= gy0 + reach; gy++)
            {
                var h = new SeededRandom((ulong)(gx * 73856093L ^ gy * 19349663L) ^ Ship.SeaSeed);
                if (h.NextDouble() > rainNow * 0.7) continue;
                double cx = (gx + h.NextDouble()) * cell - ox, cy = (gy + h.NextDouble()) * cell - oy; // relative to us
                double radius = h.Range(900.0, 2200.0);
                int dots = (int)(radius * radius / range / range * 9000 * rainNow);
                for (int i = 0; i < Math.Min(dots, 400); i++)
                {
                    double a = speckle.Range(0, 2 * Math.PI), r = Math.Sqrt(speckle.NextDouble()) * radius;
                    double e = cx + Math.Sin(a) * r, n = cy + Math.Cos(a) * r;
                    if (e * e + n * n > range * range) continue;
                    var p = _centre + new Vector2((float)e, (float)-n) * k;
                    DrawRect(new Rect2(p, Vector2.One), Fade(P.Echo, Glow(Math.Atan2(e, n)) * 0.45f));
                }
            }
        }

        // Rings and bearing scale.
        for (int i = 1; i <= 4; i++) DrawArc(_centre, R * i / 4, 0, Mathf.Tau, 72, Fade(P.Dim, 0.8f), 1);
        for (int deg = 0; deg < 360; deg += 10)
        {
            double b = SeaFrame.Rad(deg);
            float len = deg % 30 == 0 ? 6 : 3;
            DrawLine(Polar(_centre, b, R), Polar(_centre, b, R - len), P.Dim);
        }
        foreach (int deg in new[] { 0, 90, 180, 270 })
        {
            var at = Polar(_centre, SeaFrame.Rad(deg), R - 14); // inside the ring: there's no room outside it
            Text(at.X - 10, at.Y + 4, $"{deg:000}", 8, P.Dim, HorizontalAlignment.Center, 20);
        }

        // Targets.
        Vessel? closest = null;
        Encounter closestE = default;
        foreach (var v in Ship.Traffic.Vessels)
        {
            var e = Collision.Assess(s, v);
            if (e.Range > range) continue;
            var p = _centre + new Vector2((float)(v.East - s.East), (float)-(v.North - s.North)) * k;
            float size = Mathf.Clamp((float)v.Length / 70f, 1.5f, 4f);
            DrawRect(new Rect2(p - Vector2.One * size / 2, Vector2.One * size), Fade(P.Echo, 0.25f + 0.75f * Glow(e.Bearing)));
            bool danger = Ship.Alarms.ContainsKey(v.Mmsi);
            var (ve, vn) = v.Velocity;
            var tip = p + new Vector2((float)ve, (float)-vn) * (float)(VectorMinutes * 60) * k;
            DrawLine(p, tip, danger ? P.Warn : P.Accent);
            if (danger && Blink) DrawRect(new Rect2(p - new Vector2(5, 5), new Vector2(10, 10)), P.Warn, false);
            if (closest is null || e.Cpa < closestE.Cpa) { closest = v; closestE = e; }
        }

        // Sweep with afterglow, heading line, own vector.
        for (int i = 0; i < 18; i++)
            DrawLine(_centre, Polar(_centre, sweep - i * 0.022, R), Fade(P.Echo, 0.22f * (1 - i / 18f)));
        DrawLine(_centre, Polar(_centre, s.Heading, R), P.Fg);
        var own = new Vector2((float)Math.Sin(s.CourseOverGround), -(float)Math.Cos(s.CourseOverGround)) * (float)(s.SpeedOverGround * VectorMinutes * 60) * k;
        DrawLine(_centre, _centre + own, P.Accent, 1);
        DrawCircle(_centre, 2, P.Fg);

        // Panel.
        Header($"{Ranges[_rangeIndex]:0.##} NM  RINGS {Ranges[_rangeIndex] / 4:0.###}");
        float x = 236, y = 32;
        void Row(string label, string value, Color? c = null)
        {
            Text(x, y, label, 9, P.Dim);
            Text(x, y + 11, value, 11, c ?? P.Fg);
            y += 25;
        }
        Row("HDG", $"{SeaFrame.Deg(s.Heading):000.0}°");
        Row("SOG", $"{s.SpeedOverGround * SeaFrame.KnotsPerMetrePerSecond:0.0} KN");
        Row("MODE", "N UP RM");
        Row("VECTOR", $"T {VectorMinutes:0} MIN");
        if (Ship.WeatherNow.Rain > 0.05) Row("RAIN", $"{Ship.WeatherNow.Rain * 100:0}%", P.Accent);
        if (closest is not null)
        {
            Text(x, y, "CLOSEST CPA", 9, P.Dim);
            var c = Ship.Alarms.ContainsKey(closest.Mmsi) ? P.Warn : P.Fg;
            Text(x, y + 11, closest.Name.Length > 13 ? closest.Name[..13] : closest.Name, 9, c);
            Text(x, y + 22, $"{Nm(closestE.Cpa)} NM", 11, c);
            Text(x, y + 33, closestE.Tcpa > 0 ? $"{closestE.Tcpa / 60:0} MIN" : "PASSED", 11, c);
        }
        if (Ship.Alarms.Count > 0 && Blink)
        {
            DrawRect(new Rect2(232, 214, 84, 16), P.Warn);
            Text(232, 226, "CPA ALARM", 11, P.Bg, HorizontalAlignment.Center, 84);
        }
    }
}
