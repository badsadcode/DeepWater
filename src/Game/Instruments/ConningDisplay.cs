using DeepWater.Sim;
using Godot;

namespace DeepWater.Game.Instruments;

/// <summary>
/// The conning display: the one screen a pilot actually watches. Heading tape, rudder (order vs actual),
/// engine rpm against the telegraph, speed and rate of turn, relative wind, autopilot.
/// </summary>
public partial class ConningDisplay : InstrumentDisplay
{
    public override string Title => "CONNING";
    protected override float RefreshRate => 20;

    public override void _Draw()
    {
        var s = Ship.State;
        Background();
        Header(s.AutopilotOn ? $"AUTO {Deg3(s.AutopilotHeading)}°" : "HAND STEERING");

        // Heading tape: 60° wide, ticks every 5°.
        double hdg = SeaFrame.Deg(s.Heading);
        const float tapeY = 22, tapeH = 22, pxPerDeg = 5;
        DrawRect(new Rect2(0, tapeY, Width, tapeH), P.Panel);
        for (int d = (int)Math.Floor(hdg - 34); d <= hdg + 34; d++)
        {
            if (d % 5 != 0) continue;
            float x = Width / 2f + (float)(d - hdg) * pxPerDeg;
            bool major = d % 10 == 0;
            DrawLine(new Vector2(x, tapeY), new Vector2(x, tapeY + (major ? 8 : 4)), P.Dim);
            if (major)
            {
                int label = ((d % 360) + 360) % 360;
                string text = label switch { 0 => "N", 90 => "E", 180 => "S", 270 => "W", _ => $"{label:000}" };
                Text(x - 15, tapeY + 19, text, 9, P.Fg, HorizontalAlignment.Center, 30);
            }
        }
        if (s.AutopilotOn)
        {
            float x = Width / 2f + (float)SeaFrame.Deg(SeaFrame.WrapDelta(s.AutopilotHeading - s.Heading)) * pxPerDeg;
            x = Mathf.Clamp(x, 2, Width - 2);
            DrawColoredPolygon(new[] { new Vector2(x, tapeY + tapeH), new Vector2(x - 4, tapeY + tapeH - 6), new Vector2(x + 4, tapeY + tapeH - 6) }, P.Good);
        }
        DrawLine(new Vector2(Width / 2f, tapeY - 2), new Vector2(Width / 2f, tapeY + tapeH), P.Accent, 2);

        // Big heading.
        Text(0, 74, $"{hdg:000.0}°", 26, P.Fg, HorizontalAlignment.Center, Width);
        Text(0, 86, $"COG {Deg3(s.CourseOverGround)}°", 9, P.Dim, HorizontalAlignment.Center, Width);

        // Rudder bar: ±35°, actual fills, order is a marker.
        const float rudY = 100, rudHalf = 140;
        float scale = rudHalf / 35f;
        DrawRect(new Rect2(Width / 2f - rudHalf, rudY, rudHalf * 2, 10), P.Panel);
        float act = (float)SeaFrame.Deg(s.Rudder) * scale;
        var rudderColour = act >= 0 ? P.Good : P.Warn; // starboard green, port red
        DrawRect(new Rect2(Width / 2f + Math.Min(0, act), rudY, Math.Abs(act), 10), rudderColour);
        float ord = (float)SeaFrame.Deg(s.RudderOrder) * scale;
        DrawLine(new Vector2(Width / 2f + ord, rudY - 3), new Vector2(Width / 2f + ord, rudY + 13), P.Fg, 2);
        DrawLine(new Vector2(Width / 2f, rudY - 2), new Vector2(Width / 2f, rudY + 12), P.Dim);
        for (int deg = -30; deg <= 30; deg += 10)
            Text(Width / 2f + deg * scale - 10, rudY + 21, $"{Math.Abs(deg)}", 8, P.Dim, HorizontalAlignment.Center, 20);
        string rudderSide = Math.Abs(SeaFrame.Deg(s.Rudder)) < 0.5 ? "MID" : s.Rudder > 0 ? "STBD" : "PORT";
        Text(0, rudY + 32, $"RUDDER {Math.Abs(SeaFrame.Deg(s.Rudder)):0} {rudderSide}", 8, P.Fg, HorizontalAlignment.Center, Width);

        // RPM arc: -80%..100% over a 240° sweep.
        var gauge = new Vector2(62, 178);
        const float gr = 40;
        double Angle(double frac) => SeaFrame.Rad(-120 + (frac + 0.8) / 1.8 * 240);
        DrawArc(gauge, gr, (float)(Angle(-0.8) - Math.PI / 2), (float)(Angle(1.0) - Math.PI / 2), 40, P.Dim, 3);
        DrawLine(gauge, Polar(gauge, Angle(0), gr + 4), P.Dim);
        double ordered = Telegraph.RpmFraction(s.Telegraph);
        DrawLine(Polar(gauge, Angle(ordered), gr - 6), Polar(gauge, Angle(ordered), gr + 6), P.Good, 3);
        DrawLine(gauge, Polar(gauge, Angle(s.Rpm), gr - 4), P.Fg, 2);
        DrawCircle(gauge, 3, P.Fg);
        Text(gauge.X - 40, gauge.Y + 20, $"{s.Rpm * 84:0} RPM", 10, P.Fg, HorizontalAlignment.Center, 80);
        Text(gauge.X - 50, gauge.Y + 32, Telegraph.Label(s.Telegraph), 8, P.Good, HorizontalAlignment.Center, 100);

        // Speed and ROT.
        double rot = SeaFrame.Deg(s.YawRate) * 60;
        Text(122, 142, "SOG", 9, P.Dim);
        Text(122, 160, $"{s.SpeedOverGround * SeaFrame.KnotsPerMetrePerSecond:0.0}", 18, P.Fg);
        Text(176, 160, "KN", 9, P.Dim);
        Text(122, 180, "ROT", 9, P.Dim);
        Text(122, 198, $"{Math.Abs(rot):0}", 18, Math.Abs(rot) < 0.5 ? P.Fg : rot > 0 ? P.Good : P.Warn);
        Text(166, 198, Math.Abs(rot) < 0.5 ? "°/MIN" : rot > 0 ? "°/M S" : "°/M P", 9, P.Dim);

        // Relative wind dial.
        var wc = new Vector2(262, 176);
        const float wr = 34;
        var wind = Ship.Dynamics.Wind;
        DrawArc(wc, wr, 0, Mathf.Tau, 40, P.Dim, 1);
        // Hull outline pointing up.
        DrawColoredPolygon(new[] { wc + new Vector2(0, -14), wc + new Vector2(5, -6), wc + new Vector2(5, 12), wc + new Vector2(-5, 12), wc + new Vector2(-5, -6) }, P.Panel);
        double rel = SeaFrame.WrapHeading(wind.From - s.Heading);
        var tail = Polar(wc, rel, wr);
        DrawLine(tail, Polar(wc, rel, wr - 18), P.Accent, 2);
        DrawColoredPolygon(new[] { Polar(wc, rel, wr - 22), Polar(wc, rel - 0.15, wr - 14), Polar(wc, rel + 0.15, wr - 14) }, P.Accent);
        double relDeg = SeaFrame.Deg(rel);
        string side = relDeg > 180 ? "P" : "S";
        double off = relDeg > 180 ? 360 - relDeg : relDeg;
        Text(wc.X - 40, wc.Y + 48, $"WIND {off:0}°{side} {wind.Speed * SeaFrame.KnotsPerMetrePerSecond:0}KN", 8, P.Fg, HorizontalAlignment.Center, 80);
    }
}
