namespace DeepWater.Sim;

/// <summary>What the sky is doing, broadly. Drives the forecast wording and the shape of each spell.</summary>
/// <summary>Kinds of spell. Storm (force 10) only ever grows out of a gale: rare, and the reason to slow down.</summary>
public enum WeatherKind { Fair, Cloudy, Rain, Showers, Gale, Thunder, Fog, Storm }

/// <summary>
/// The weather at one moment. Wind direction is where it blows FROM (nautical radians), speed is the
/// mean wind in m/s (gusts come on top, see <see cref="WeatherTimeline.Gust"/>). Cloud, rain and
/// thunder run 0..1. Visibility is metres to the point where a dark object just disappears.
/// </summary>
public readonly record struct WeatherState(double WindFrom, double WindSpeed, double Cloud, double Rain, double Visibility, double Thunder)
{
    public int Beaufort => Forecast.Beaufort(WindSpeed);

    /// <summary>Below 2 nm, COLREGS rule 19 applies: restricted visibility, safe speed, fog signals.</summary>
    public bool RestrictedVisibility => Visibility < 2 * SeaFrame.MetresPerNauticalMile;

    /// <summary>Blend two states; wind direction takes the short way round.</summary>
    public static WeatherState Lerp(WeatherState a, WeatherState b, double t) => new(
        SeaFrame.WrapHeading(a.WindFrom + SeaFrame.WrapDelta(b.WindFrom - a.WindFrom) * t),
        a.WindSpeed + (b.WindSpeed - a.WindSpeed) * t,
        a.Cloud + (b.Cloud - a.Cloud) * t,
        a.Rain + (b.Rain - a.Rain) * t,
        // Visibility spans 200 m to 40 km: blend in log space so fog thins out believably.
        Math.Exp(Math.Log(a.Visibility) + (Math.Log(b.Visibility) - Math.Log(a.Visibility)) * t),
        a.Thunder + (b.Thunder - a.Thunder) * t);
}

/// <summary>
/// The weather for a whole voyage, as a function of time: a chain of spells (fair, cloudy, a front's
/// rain, showers, a gale, thunderstorms, fog), each blending into the next over a few hours. Spells follow
/// a hand-tuned North Atlantic pattern: rain after cloud, gales after fronts, showers in the cold air
/// behind, fog only when the wind drops. The wind veers as fronts go through.
///
/// Fully deterministic: the same seed gives the same weather at the same moment on every machine,
/// so a save only needs the seed and the clock. Spells are generated forward from a fixed epoch.
/// </summary>
public sealed class WeatherTimeline
{
    public static readonly DateTime Epoch = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
    public static readonly double Prevailing = SeaFrame.Rad(245); // south-westerlies

    /// <summary>One spell of weather, starting at <see cref="Start"/> and blending in from the one before.</summary>
    public readonly record struct Spell(WeatherKind Kind, DateTime Start, TimeSpan Duration, WeatherState Target)
    {
        public DateTime End => Start + Duration;
        public TimeSpan Transition => TimeSpan.FromHours(Math.Min(3, Duration.TotalHours * 0.4));
    }

    private readonly ulong _seed;
    private readonly List<Spell> _spells = new();

    public WeatherTimeline(ulong seed)
    {
        _seed = seed;
        var rng = new SeededRandom(seed ^ 0x3EA7_4E12UL);
        _spells.Add(new Spell(WeatherKind.Fair, Epoch, TimeSpan.FromHours(12), Typical(WeatherKind.Fair, Prevailing, rng)));
    }

    public ulong Seed => _seed;

    /// <summary>The weather at a moment. Showers and thunderstorms come and go within their spell.</summary>
    public WeatherState At(DateTime time)
    {
        int i = IndexAt(time);
        var spell = _spells[i];
        var target = spell.Target;
        double into = (time - spell.Start).TotalSeconds;
        var state = target;
        if (i > 0 && into < spell.Transition.TotalSeconds)
        {
            double t = Smooth(into / spell.Transition.TotalSeconds);
            state = WeatherState.Lerp(_spells[i - 1].Target, target, t);
        }

        // Convective weather is patchy: individual shower cells pass over every hour or so, building over ~15 minutes.
        double cells = Cells(time, 45);
        double convective = Weight(i, time, k => k is WeatherKind.Showers or WeatherKind.Thunder);
        if (convective > 0)
        {
            double rain = state.Rain * (1 - convective + convective * cells);
            double cloud = state.Cloud * (1 - convective) + convective * (0.45 + 0.5 * cells);
            double thunder = state.Thunder * (1 - convective + convective * cells);
            state = state with { Rain = rain, Cloud = cloud, Thunder = thunder, WindSpeed = state.WindSpeed * (1 + 0.25 * convective * cells) };
        }

        // Even steady frontal rain comes in heavier and lighter bands.
        double bands = Cells(time.AddHours(1000), 70);
        state = state with { Rain = state.Rain * (0.65 + 0.45 * bands) };
        state = state with { Rain = Math.Min(1, state.Rain) };

        // Rain cuts visibility: heavy rain down to ~1.5 km, a drizzle barely at all.
        double rainVisibility = 30_000 / (1 + 18 * Math.Pow(state.Rain, 1.5));
        return state with { Visibility = Math.Min(state.Visibility, rainVisibility) };
    }

    public WeatherKind KindAt(DateTime time) => _spells[IndexAt(time)].Kind;

    /// <summary>The spells overlapping a window, for forecasts.</summary>
    public IEnumerable<Spell> SpellsBetween(DateTime from, DateTime to)
    {
        int i = IndexAt(from);
        IndexAt(to);
        for (; i < _spells.Count && _spells[i].Start <= to; i++) yield return _spells[i];
    }

    /// <summary>
    /// Gust factor on the mean wind (≈0.75–1.4): a few overlapping periods, stronger in strong wind.
    /// Real-time-ish scale (seconds), so it's sampled with the ship clock in seconds.
    /// </summary>
    public double Gust(double seconds, double windSpeed)
    {
        double a = 0.08 + 0.12 * Math.Min(1, windSpeed / 20);
        var rng = new SeededRandom(_seed ^ 0x6057UL);
        double p1 = rng.Range(0, 6.3), p2 = rng.Range(0, 6.3), p3 = rng.Range(0, 6.3);
        double g = 0.5 * Math.Sin(seconds * 2 * Math.PI / 41 + p1)
                 + 0.3 * Math.Sin(seconds * 2 * Math.PI / 13.7 + p2)
                 + 0.2 * Math.Sin(seconds * 2 * Math.PI / 5.3 + p3);
        // Skew it: gusts are sharper peaks than the lulls are troughs.
        return 1 + a * (g > 0 ? g * 1.6 : g);
    }

    /// <summary>Typical conditions for a kind of spell, with some variety.</summary>
    public static WeatherState Typical(WeatherKind kind, double windFrom, SeededRandom rng) => kind switch
    {
        WeatherKind.Fair => new(windFrom, rng.Range(4.0, 9.0), rng.Range(0.1, 0.35), 0, rng.Range(25_000, 40_000), 0),
        WeatherKind.Cloudy => new(windFrom, rng.Range(6.0, 12.0), rng.Range(0.65, 0.9), 0, rng.Range(14_000, 25_000), 0),
        WeatherKind.Rain => new(windFrom, rng.Range(11.0, 17.0), 1, rng.Range(0.45, 0.8), 12_000, 0),
        WeatherKind.Showers => new(windFrom, rng.Range(9.0, 15.0), 0.6, rng.Range(0.6, 0.9), 25_000, 0),
        WeatherKind.Gale => new(windFrom, rng.Range(17.5, 24.0), 0.95, rng.Range(0.3, 0.6), 10_000, 0),
        WeatherKind.Thunder => new(windFrom, rng.Range(10.0, 17.0), 0.85, rng.Range(0.8, 1.0), 15_000, rng.Range(0.5, 1.0)),
        WeatherKind.Fog => new(windFrom, rng.Range(1.0, 4.5), 0.6, 0, rng.Range(200, 900), 0),
        // Spume and driving rain: visibility goes to a few kilometres even without fog.
        WeatherKind.Storm => new(windFrom, rng.Range(24.5, 28.5), 1, rng.Range(0.5, 0.8), 5_000, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>A fixed state for a kind (debug override, screenshots): the middle of its range.</summary>
    public static WeatherState Typical(WeatherKind kind, double windFrom) => Typical(kind, windFrom, new SeededRandom(7));

    // ---- generation

    private static readonly Dictionary<WeatherKind, (WeatherKind Next, double Weight)[]> Next = new()
    {
        [WeatherKind.Fair] = new[] { (WeatherKind.Fair, 1.0), (WeatherKind.Cloudy, 3.0), (WeatherKind.Fog, 1.0) },
        [WeatherKind.Cloudy] = new[] { (WeatherKind.Fair, 2.0), (WeatherKind.Rain, 3.0), (WeatherKind.Showers, 1.0), (WeatherKind.Fog, 0.5) },
        [WeatherKind.Rain] = new[] { (WeatherKind.Showers, 2.0), (WeatherKind.Gale, 1.5), (WeatherKind.Cloudy, 1.0) },
        [WeatherKind.Gale] = new[] { (WeatherKind.Showers, 2.0), (WeatherKind.Rain, 1.0), (WeatherKind.Storm, 0.5) },
        [WeatherKind.Storm] = new[] { (WeatherKind.Gale, 2.0), (WeatherKind.Showers, 1.0) },
        [WeatherKind.Showers] = new[] { (WeatherKind.Fair, 2.0), (WeatherKind.Cloudy, 2.0), (WeatherKind.Thunder, 0.7), (WeatherKind.Rain, 0.8) },
        [WeatherKind.Thunder] = new[] { (WeatherKind.Showers, 2.0), (WeatherKind.Cloudy, 1.0) },
        [WeatherKind.Fog] = new[] { (WeatherKind.Fair, 1.5), (WeatherKind.Cloudy, 1.5) },
    };

    private static (double Min, double Max) Hours(WeatherKind kind) => kind switch
    {
        WeatherKind.Fair => (8, 30),
        WeatherKind.Cloudy => (6, 18),
        WeatherKind.Rain => (5, 14),
        WeatherKind.Gale => (6, 20),
        WeatherKind.Storm => (3, 10),
        WeatherKind.Showers => (6, 20),
        WeatherKind.Thunder => (2, 6),
        WeatherKind.Fog => (3, 10),
        _ => (6, 12),
    };

    private int IndexAt(DateTime time)
    {
        if (time < Epoch) return 0;
        while (_spells[^1].End <= time) Grow();
        // Binary search: spells are contiguous and sorted.
        int lo = 0, hi = _spells.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (_spells[mid].Start <= time) lo = mid;
            else hi = mid - 1;
        }
        return lo;
    }

    private void Grow()
    {
        var last = _spells[^1];
        var rng = new SeededRandom(_seed * 0x9E3779B97F4A7C15UL + (ulong)_spells.Count);
        var options = Next[last.Kind];
        double pick = rng.Range(0, options.Sum(o => o.Weight));
        var kind = options[^1].Next;
        foreach (var (k, w) in options)
        {
            if (pick < w) { kind = k; break; }
            pick -= w;
        }

        // Wind direction: fronts veer it (SW → W → NW behind the rain); otherwise it wanders,
        // always drifting back towards the prevailing south-westerly.
        double veer = last.Kind is WeatherKind.Rain or WeatherKind.Gale ? rng.Range(25, 70) : rng.Range(-25, 25);
        double from = last.Target.WindFrom + SeaFrame.Rad(veer);
        from += SeaFrame.WrapDelta(Prevailing - from) * 0.2;

        var (min, max) = Hours(kind);
        _spells.Add(new Spell(kind, last.End, TimeSpan.FromHours(rng.Range(min, max)), Typical(kind, SeaFrame.WrapHeading(from), rng)));
    }

    /// <summary>How strongly the spells matching <paramref name="test"/> apply at this moment (handles the blend).</summary>
    private double Weight(int i, DateTime time, Func<WeatherKind, bool> test)
    {
        var spell = _spells[i];
        double into = (time - spell.Start).TotalSeconds;
        double t = i > 0 && into < spell.Transition.TotalSeconds ? Smooth(into / spell.Transition.TotalSeconds) : 1;
        double now = test(spell.Kind) ? 1 : 0;
        double before = i > 0 && test(_spells[i - 1].Kind) ? 1 : 0;
        return before + (now - before) * t;
    }

    /// <summary>Shower cells: smooth value noise over time, 0 between cells and 1 under one.</summary>
    private double Cells(DateTime time, double minutes)
    {
        double x = (time - Epoch).TotalMinutes / minutes;
        long cell = (long)Math.Floor(x);
        double f = Smooth(x - cell);
        double a = Hash(cell), b = Hash(cell + 1);
        double v = a + (b - a) * f;
        return Smooth(Math.Clamp((v - 0.3) / 0.5, 0, 1));
    }

    private double Hash(long cell) => new SeededRandom(_seed ^ ((ulong)cell * 0xD6E8FEB86659FD93UL)).NextDouble();

    private static double Smooth(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
