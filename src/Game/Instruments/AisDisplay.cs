using DeepWater.Sim;
using Godot;

namespace DeepWater.Game.Instruments;

/// <summary>AIS target list, nearest first, with CPA/TCPA. The ship's clock and the weather sit at the bottom.</summary>
public partial class AisDisplay : InstrumentDisplay
{
    public override string Title => "AIS";

    public override void _Draw()
    {
        var s = Ship.State;
        Background();
        Header($"{Ship.Traffic.Vessels.Count} TARGETS");

        float y = 28;
        Text(4, y, "NAME", 8, P.Dim);
        Text(122, y, "BRG", 8, P.Dim);
        Text(152, y, "RNG", 8, P.Dim);
        Text(190, y, "CPA", 8, P.Dim);
        Text(228, y, "TCPA", 8, P.Dim);
        Text(266, y, "SOG", 8, P.Dim);
        DrawLine(new Vector2(2, y + 3), new Vector2(Width - 2, y + 3), P.Dim);
        y += 15;

        var rows = Ship.Traffic.Vessels
            .Select(v => (v, e: Collision.Assess(s, v)))
            .OrderBy(t => t.e.Range)
            .Take(9);
        foreach (var (v, e) in rows)
        {
            bool danger = Ship.Alarms.ContainsKey(v.Mmsi);
            var c = danger ? P.Warn : P.Fg;
            if (danger && Blink) DrawRect(new Rect2(1, y - 10, Width - 2, 13), Fade(P.Warn, 0.25f));
            Text(4, y, v.Name.Length > 18 ? v.Name[..18] : v.Name, 9, c);
            Text(122, y, Deg3(e.Bearing), 9, c);
            Text(152, y, Nm(e.Range), 9, c);
            Text(190, y, e.Tcpa > 0 ? Nm(e.Cpa) : "--", 9, c);
            Text(228, y, e.Tcpa > 0 ? $"{e.Tcpa / 60:0.0}" : "--", 9, c);
            Text(266, y, $"{v.Speed * SeaFrame.KnotsPerMetrePerSecond:0.0}", 9, c);
            y += 14;
        }

        // Alarm banner, or the latest shipping forecast scrolling past.
        if (Ship.Alarms.Count > 0)
        {
            DrawRect(new Rect2(0, 178, Width, 16), Blink ? P.Warn : Fade(P.Warn, 0.4f));
            Text(0, 190, $"CPA/TCPA ALARM  {Ship.Alarms.Count} TARGET{(Ship.Alarms.Count > 1 ? "S" : "")}", 10, P.Bg, HorizontalAlignment.Center, Width);
        }
        else if (Ship.LastForecast.Length > 0)
        {
            string text = $"FCST {Ship.LastForecastTime:HH:mm}  {Ship.LastForecast}   ";
            float w = PixelFont.Measure(text, 1) + 6;
            float x = Width - (float)(RealTime * 28 % (w + Width));
            DrawLine(new Vector2(0, 177), new Vector2(Width, 177), P.Dim);
            Text(x, 190, text, 9, P.Accent);
        }

        // Clock and weather.
        DrawRect(new Rect2(0, 198, Width, Height - 198), P.Panel);
        var wx = Ship.WeatherNow;
        Text(4, 212, Ship.Clock.Now.ToString("ddd dd MMM yyyy  HH:mm:ss") + " UTC", 10, P.Fg);
        string rate = Ship.Clock.Rate > 1 ? $" x{Ship.Clock.Rate:0}" : "";
        string vis = wx.Visibility < 10 * SeaFrame.MetresPerNauticalMile ? $"{wx.Visibility / SeaFrame.MetresPerNauticalMile:0.0}" : "10+";
        Text(4, 228, $"{Forecast.CompassShort(wx.WindFrom)} {wx.Beaufort}  {wx.WindSpeed * SeaFrame.KnotsPerMetrePerSecond:0}KN  VIS {vis}NM  HS {Ship.Waves.SignificantHeight:0.0}M{rate}",
            9, wx.RestrictedVisibility ? P.Warn : rate.Length > 0 ? P.Accent : P.Dim);
    }
}
