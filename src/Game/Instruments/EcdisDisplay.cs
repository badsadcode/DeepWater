using DeepWater.Sim;
using Godot;

namespace DeepWater.Game.Instruments;

/// <summary>
/// Electronic chart: north-up around the ship, with graticule, the planned route and waypoints,
/// the past track, AIS targets and a 6-minute course-over-ground vector. No coastlines yet: the first
/// voyage starts past the Lizard, so the chart is honestly all sea. Mouse wheel zooms.
/// </summary>
public partial class EcdisDisplay : InstrumentDisplay
{
    private static readonly double[] HalfWidthsNm = { 1.5, 3, 6, 12, 24, 48, 96 };
    private int _zoom = 3;
    private const float MapTop = HeaderHeight, MapBottom = 214;
    private readonly Vector2 _centre = new(160, (HeaderHeight + 214) / 2f);

    public override string Title => "ECDIS";

    public override void HandleInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true } b) return;
        if (b.ButtonIndex == MouseButton.WheelUp) _zoom = Math.Max(0, _zoom - 1);
        if (b.ButtonIndex == MouseButton.WheelDown) _zoom = Math.Min(HalfWidthsNm.Length - 1, _zoom + 1);
    }

    /// <summary>Whole degrees in full, otherwise just the minutes: the full form doesn't fit between lines.</summary>
    private static string ShortLon(double lon)
    {
        double minutes = Math.Round(Math.Abs(lon % 1) * 60, 1);
        return minutes is < 0.05 or > 59.95 ? $"{Math.Abs(Math.Round(lon)):000}°{(lon >= 0 ? "E" : "W")}" : $"{minutes:00}'";
    }

    public override void _Draw()
    {
        var s = Ship.State;
        var pos = Ship.Position;
        double halfWidth = HalfWidthsNm[_zoom] * SeaFrame.MetresPerNauticalMile;
        float k = (float)(160 / halfWidth);
        Vector2 ToScreen(LatLon p)
        {
            var (e, n) = Geo.ToLocal(pos, p);
            return _centre + new Vector2((float)e, (float)-n) * k;
        }

        DrawRect(new Rect2(0, 0, Width, Height), P.Sea);

        // Graticule: pick a spacing that gives a handful of lines.
        double spanDeg = HalfWidthsNm[_zoom] * 2 / 60;
        double step = spanDeg <= 0.4 ? 1.0 / 12 : spanDeg <= 1 ? 1.0 / 6 : spanDeg <= 3 ? 0.5 : 1;
        var grid = Fade(P.Dim, 0.6f);
        double latSpan = spanDeg * 0.8, lonSpan = spanDeg / Math.Cos(SeaFrame.Rad(pos.Lat));
        for (double lat = Math.Floor((pos.Lat - latSpan) / step) * step; lat <= pos.Lat + latSpan; lat += step)
        {
            var a = ToScreen(new LatLon(lat, pos.Lon - lonSpan));
            var b = ToScreen(new LatLon(lat, pos.Lon + lonSpan));
            DrawLine(a, b, grid);
            Text(2, ToScreen(new LatLon(lat, pos.Lon)).Y - 2, Lat(lat), 8, P.Dim);
        }
        for (double lon = Math.Floor((pos.Lon - lonSpan) / step) * step; lon <= pos.Lon + lonSpan; lon += step)
        {
            var a = ToScreen(new LatLon(pos.Lat - latSpan, lon));
            var b = ToScreen(new LatLon(pos.Lat + latSpan, lon));
            DrawLine(a, b, grid);
            Text(ToScreen(new LatLon(pos.Lat, lon)).X + 2, MapBottom - 3, ShortLon(lon), 8, P.Dim);
        }

        // Route, waypoints, track.
        var route = Ship.Route;
        var routeColour = new Color(0.95f, 0.45f, 0.1f);
        for (int i = 1; i < route.Waypoints.Count; i++)
            DrawLine(ToScreen(route.Waypoints[i - 1]), ToScreen(route.Waypoints[i]), routeColour, 1);
        int next = Geo.NextWaypoint(route, pos, s.Heading);
        for (int i = 0; i < route.Waypoints.Count; i++)
        {
            var p = ToScreen(route.Waypoints[i]);
            if (p.X < -20 || p.X > Width + 20 || p.Y < -20 || p.Y > Height + 20) continue;
            DrawArc(p, 4, 0, Mathf.Tau, 16, routeColour, 1);
            Text(p.X + 6, p.Y - 4, $"WP{i}", 8, routeColour);
        }
        var track = Ship.Track;
        for (int i = 1; i < track.Count; i++) DrawLine(ToScreen(track[i - 1]), ToScreen(track[i]), P.Fg with { A = 0.5f });
        if (track.Count > 0) DrawLine(ToScreen(track[^1]), _centre, P.Fg with { A = 0.5f });

        // AIS targets: triangles pointing along their course.
        foreach (var v in Ship.Traffic.Vessels)
        {
            var p = _centre + new Vector2((float)(v.East - s.East), (float)-(v.North - s.North)) * k;
            var c = Ship.Alarms.ContainsKey(v.Mmsi) ? P.Warn : P.Accent;
            var f = new Vector2((float)Math.Sin(v.Course), -(float)Math.Cos(v.Course));
            var r = new Vector2(-f.Y, f.X);
            DrawColoredPolygon(new[] { p + f * 6, p - f * 3 + r * 3, p - f * 3 - r * 3 }, c);
            var (ve, vn) = v.Velocity;
            DrawLine(p, p + new Vector2((float)ve, (float)-vn) * 360 * k, c);
        }

        // Own ship: heading line, COG vector, symbol.
        DrawLine(_centre, Polar(_centre, s.Heading, 40), P.Fg);
        DrawLine(_centre, Polar(_centre, s.CourseOverGround, (float)(s.SpeedOverGround * 360 * k)), P.Good, 2);
        DrawArc(_centre, 5, 0, Mathf.Tau, 16, P.Fg, 1);
        DrawArc(_centre, 2, 0, Mathf.Tau, 8, P.Fg, 1);

        // Info bar.
        Header($"{HalfWidthsNm[_zoom] * 2:0.#} NM  N UP");
        DrawRect(new Rect2(0, MapBottom, Width, Height - MapBottom), P.Panel);
        double dtg = Geo.DistanceToGoNm(route, pos, next);
        double sogKn = s.SpeedOverGround * SeaFrame.KnotsPerMetrePerSecond;
        string eta = sogKn > 0.5 ? Ship.Clock.Now.AddHours(dtg / sogKn).ToString("dd MMM HH:mm") : "--";
        Text(3, MapBottom + 10, $"{Lat(pos.Lat)} {Lon(pos.Lon)}  COG {Deg3(s.CourseOverGround)} SOG {sogKn:0.0}", 9);
        Text(3, MapBottom + 21, $"WP{next} {Geo.DistanceNm(pos, route.Waypoints[next]):0.0}NM  DTG {dtg:0}  ETA {eta}", 9, P.Accent);
    }
}
