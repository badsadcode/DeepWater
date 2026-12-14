using System.Text;

namespace DeepWater.Sim;

/// <summary>
/// Shipping-forecast-style wording from the weather timeline: "Plymouth, Sole: Southwest 5 to 7,
/// occasionally gale 8 later. Rain, then squally showers. Moderate or poor. Rough or very rough."
/// Read out on the bridge four times a day, at the BBC's times.
/// </summary>
public static class Forecast
{
    /// <summary>Broadcast times (ship's clock), after the BBC Radio 4 schedule.</summary>
    public static readonly TimeSpan[] Broadcasts =
    {
        new(0, 48, 0), new(5, 20, 0), new(12, 1, 0), new(17, 54, 0),
    };

    // Upper bound (m/s) of each Beaufort force 0–11; 12 is everything above.
    private static readonly double[] BeaufortLimits = { 0.3, 1.6, 3.4, 5.5, 8.0, 10.8, 13.9, 17.2, 20.8, 24.5, 28.5, 32.7 };

    public static int Beaufort(double windSpeed)
    {
        for (int f = 0; f < BeaufortLimits.Length; f++)
            if (windSpeed < BeaufortLimits[f]) return f;
        return 12;
    }

    public static string Force(int f) => f switch
    {
        8 => "gale 8",
        9 => "severe gale 9",
        10 => "storm 10",
        11 => "violent storm 11",
        >= 12 => "hurricane force 12",
        _ => f.ToString(),
    };

    /// <summary>Eight-point compass word for where the wind blows from.</summary>
    public static string Compass(double from)
    {
        string[] names = { "North", "Northeast", "East", "Southeast", "South", "Southwest", "West", "Northwest" };
        int i = (int)Math.Round(SeaFrame.WrapHeading(from) / (Math.PI / 4)) % 8;
        return names[i];
    }

    /// <summary>Short compass word for screens: N, NE, ...</summary>
    public static string CompassShort(double from)
    {
        string[] names = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        return names[(int)Math.Round(SeaFrame.WrapHeading(from) / (Math.PI / 4)) % 8];
    }

    /// <summary>Douglas sea state word for a significant wave height.</summary>
    public static string SeaState(double hs) => hs switch
    {
        < 0.1 => "calm",
        < 0.5 => "smooth",
        < 1.25 => "slight",
        < 2.5 => "moderate",
        < 4 => "rough",
        < 6 => "very rough",
        < 9 => "high",
        < 14 => "very high",
        _ => "phenomenal",
    };

    /// <summary>Shipping forecast visibility words: good &gt; 5 nm, moderate 2–5, poor 1000 m–2 nm, very poor &lt; 1000 m.</summary>
    public static string Visibility(double metres) => metres switch
    {
        < 1000 => "very poor",
        < 2 * SeaFrame.MetresPerNauticalMile => "poor",
        <= 5 * SeaFrame.MetresPerNauticalMile => "moderate",
        _ => "good",
    };

    /// <summary>The sea area for a position: the real BBC areas around the British Isles, rough boxes elsewhere.</summary>
    public static string SeaArea(LatLon p)
    {
        foreach (var (name, s, n, w, e) in Areas)
            if (p.Lat >= s && p.Lat < n && p.Lon >= w && p.Lon < e) return name;
        if (p.Lon < -15 && p.Lon > -80 && p.Lat > 30) return "North Atlantic";
        return p.Lon > 90 ? "Western Pacific approaches" : "Open sea";
    }

    // (name, south, north, west, east). Simplified from the Met Office chart; first match wins.
    private static readonly (string Name, double S, double N, double W, double E)[] Areas =
    {
        ("German Bight", 53.5, 55.5, 4.0, 9.0),
        ("Humber", 52.8, 54.5, 0.5, 4.0),
        ("Thames", 51.3, 52.8, 1.0, 4.0),
        ("Dover", 50.6, 51.3, 0.5, 2.5),
        ("Wight", 50.0, 50.8, -2.0, 0.5),
        ("Portland", 49.4, 50.7, -3.5, -2.0),
        ("Plymouth", 48.5, 50.3, -6.25, -3.5),
        ("Fastnet", 50.3, 51.6, -10.0, -5.0),
        ("Sole", 48.5, 50.3, -15.0, -6.25),
        ("Shannon", 51.6, 55.0, -15.0, -10.0),
        ("Biscay", 43.5, 48.5, -10.0, -1.0),
        ("FitzRoy", 41.0, 48.5, -15.0, -10.0),
    };

    /// <summary>The forecast for the next 24 hours from <paramref name="now"/>.</summary>
    public static string For(WeatherTimeline timeline, LatLon position, DateTime now)
    {
        // Sample hourly; the wording is about ranges and sequences, like the real thing.
        var samples = Enumerable.Range(0, 25).Select(h => timeline.At(now.AddHours(h))).ToList();
        var first = samples.Take(12).ToList();
        var later = samples.Skip(12).ToList();

        var sb = new StringBuilder();
        sb.Append(SeaArea(position)).Append(": ");

        // Wind: "Southwest 5 to 7, veering west later, occasionally gale 8 later."
        int lo = first.Min(s => s.Beaufort), hi = first.Max(s => s.Beaufort);
        int laterHi = later.Max(s => s.Beaufort);
        sb.Append(Compass(samples[0].WindFrom)).Append(' ');
        sb.Append(lo == hi ? Force(lo) : $"{lo} to {Force(hi)}");
        double turn = SeaFrame.WrapDelta(samples[^1].WindFrom - samples[0].WindFrom);
        if (Math.Abs(turn) > SeaFrame.Rad(30) && Compass(samples[^1].WindFrom) != Compass(samples[0].WindFrom))
            sb.Append(turn > 0 ? ", veering " : ", backing ").Append(Compass(samples[^1].WindFrom).ToLowerInvariant()).Append(" later");
        if (laterHi > hi) sb.Append(laterHi >= 8 && hi < 8 ? $", occasionally {Force(laterHi)} later" : $", increasing {laterHi} later");
        else if (later.Max(s => s.Beaufort) < lo - 1) sb.Append($", decreasing {later.Max(s => s.Beaufort)} later");
        sb.Append(". ");

        // Weather: the sequence of spells, in forecast words.
        var words = new List<string>();
        foreach (var spell in timeline.SpellsBetween(now, now.AddHours(24)))
            if (words.Count == 0 || words[^1] != Words(spell.Kind)) words.Add(Words(spell.Kind)); // "rain, then fair", not "rain, then rain"
        sb.Append(words.Count switch
        {
            0 => "Fair",
            1 => Capitalise(words[0]),
            _ => Capitalise(words[0]) + ", then " + string.Join(", then ", words.Skip(1)),
        }).Append(". ");

        // Visibility: "Good, occasionally poor."
        string usual = Visibility(Median(samples.Select(s => s.Visibility)));
        string worst = Visibility(samples.Min(s => s.Visibility));
        sb.Append(Capitalise(usual)).Append(worst == usual ? "" : $", occasionally {worst}").Append(". ");

        // Sea state from the strongest wind, as a developed sea.
        double hs = WaveSpectrum.SignificantHeight(samples.Max(s => s.WindSpeed) * 0.85);
        double hsNow = WaveSpectrum.SignificantHeight(samples[0].WindSpeed * 0.85);
        string a = SeaState(hsNow), b = SeaState(hs);
        sb.Append(Capitalise(a == b ? a : $"{a} or {b}")).Append('.');
        return sb.ToString();
    }

    private static string Words(WeatherKind kind) => kind switch
    {
        WeatherKind.Rain => "rain",
        WeatherKind.Showers => "squally showers",
        WeatherKind.Gale => "rain or squally showers",
        WeatherKind.Storm => "rain, squally showers",
        WeatherKind.Thunder => "thundery showers",
        WeatherKind.Fog => "fog patches",
        WeatherKind.Cloudy => "fair",
        _ => "fair",
    };

    private static double Median(IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToList();
        return v[v.Count / 2];
    }

    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
