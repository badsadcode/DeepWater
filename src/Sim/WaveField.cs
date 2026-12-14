namespace DeepWater.Sim;

/// <summary>One sinusoidal wave train. Direction is where the wave travels TO (nautical radians).</summary>
public readonly record struct Wave(double Direction, double Wavelength, double Amplitude, double Steepness, double Phase)
{
    public double WaveNumber => 2 * Math.PI / Wavelength;

    /// <summary>Deep-water dispersion: ω = √(g·k).</summary>
    public double AngularFrequency => Math.Sqrt(SeaFrame.Gravity * WaveNumber);

    public double Period => 2 * Math.PI / AngularFrequency;
}

/// <summary>
/// The sea surface as a sum of wave trains. The same waves drive the ship's motion (here) and
/// the ocean shader (Game/OceanSurface), which receives each wave's phase pre-computed in double
/// precision so the picture and the physics agree at any distance from the origin.
///
/// Heights are sampled from the vertical component only; the shader adds Gerstner horizontal
/// displacement for sharper crests. The difference is small at ship scale and documented here so
/// nobody chases it as a bug.
/// </summary>
public sealed class WaveField
{
    public const int MaxWaves = 12; // two wind seas of 6 while one fades into the other (see SeaState)

    private readonly Wave[] _waves;

    public WaveField(IEnumerable<Wave> waves)
    {
        _waves = waves.Take(MaxWaves).ToArray();
    }

    public IReadOnlyList<Wave> Waves => _waves;

    public static WaveField Calm => new(Array.Empty<Wave>());

    /// <summary>Significant wave height implied by the wave set: Hs = 4·√(Σ A²/2).</summary>
    public double SignificantHeight => 4 * Math.Sqrt(_waves.Sum(w => w.Amplitude * w.Amplitude) / 2);

    /// <summary>Phase of wave <paramref name="i"/> at a sea-frame point and time, wrapped to [0, 2π).</summary>
    public double PhaseAt(int i, double east, double north, double time)
    {
        var w = _waves[i];
        var (dx, dy) = SeaFrame.HeadingVector(w.Direction);
        double k = w.WaveNumber;
        // Wrap each term separately: k·x can be ~10⁶ rad mid-ocean and ω·t grows forever.
        double spatial = (k * (dx * east + dy * north)) % (2 * Math.PI);
        double temporal = (w.AngularFrequency * time) % (2 * Math.PI);
        return SeaFrame.WrapHeading(spatial - temporal + w.Phase);
    }

    /// <summary>Surface elevation (m) above mean sea level.</summary>
    public double HeightAt(double east, double north, double time)
    {
        double h = 0;
        for (int i = 0; i < _waves.Length; i++)
            h += _waves[i].Amplitude * Math.Cos(PhaseAt(i, east, north, time));
        return h;
    }

    /// <summary>
    /// A deterministic wind sea for a given wind speed (m/s) blowing FROM <paramref name="windFrom"/>.
    /// Pierson–Moskowitz: Hs ≈ 0.21·U²/g, Tp ≈ 2π·U/(0.877·g).
    /// </summary>
    public static WaveField ForWind(double windSpeed, double windFrom, ulong seed, int count = 6)
    {
        if (windSpeed < 0.5) return Calm;
        var rng = new SeededRandom(seed);
        double hs = 0.21 * windSpeed * windSpeed / SeaFrame.Gravity;
        double tp = 2 * Math.PI * windSpeed / (0.877 * SeaFrame.Gravity);
        double peakLength = SeaFrame.Gravity * tp * tp / (2 * Math.PI);
        double travel = SeaFrame.WrapHeading(windFrom + Math.PI);

        // Distribute energy: Σ A² = Hs²/8, weighted towards the peak.
        var weights = new double[count];
        var lengths = new double[count];
        for (int i = 0; i < count; i++)
        {
            double f = count == 1 ? 0 : (double)i / (count - 1);           // 0..1
            lengths[i] = peakLength * (1.6 - 1.1 * f) * rng.Range(0.9, 1.1); // long to short
            weights[i] = Math.Exp(-Math.Pow((f - 0.3) / 0.35, 2));
        }
        double wsum = weights.Sum();

        var waves = new List<Wave>(count);
        for (int i = 0; i < count; i++)
        {
            double amp = Math.Sqrt(hs * hs / 8 * weights[i] / wsum);
            double dir = travel + SeaFrame.Rad(rng.Range(-35, 35));
            double k = 2 * Math.PI / lengths[i];
            double steep = Math.Min(0.8, 0.9 / (k * amp * count)); // keeps Σ Q·k·A < 1: no looping crests
            waves.Add(new Wave(SeaFrame.WrapHeading(dir), lengths[i], amp, steep, rng.Range(0, 2 * Math.PI)));
        }
        return new WaveField(waves);
    }
}

/// <summary>
/// A wind sea whose wave trains are fixed (lengths, directions, phases) while their heights follow the wind.
/// Changing amplitudes never makes the surface jump, so the sea can build and die down smoothly
/// under the ship. Energy is spread over the trains by the Pierson–Moskowitz spectrum for the wind.
/// </summary>
public sealed class WaveSpectrum
{
    public const int Count = 6;
    public const double ShortestWave = 15, LengthRatio = 2; // 15, 30, 60, 120, 240, 480 m

    private readonly double[] _lengths = new double[Count];
    private readonly double[] _directions = new double[Count];
    private readonly double[] _phases = new double[Count];

    /// <param name="travel">Mean direction the waves travel TO (nautical radians).</param>
    public WaveSpectrum(double travel, ulong seed)
    {
        Travel = travel;
        var rng = new SeededRandom(seed);
        for (int i = 0; i < Count; i++)
        {
            _lengths[i] = ShortestWave * Math.Pow(LengthRatio, i) * rng.Range(0.92, 1.08);
            _directions[i] = SeaFrame.WrapHeading(travel + SeaFrame.Rad(rng.Range(-30, 30)));
            _phases[i] = rng.Range(0, 2 * Math.PI);
        }
    }

    public double Travel { get; }

    /// <summary>The trains for a fully developed sea in this wind (m/s), scaled by an energy weight 0..1.</summary>
    public IEnumerable<Wave> For(double windSpeed, double energy = 1)
    {
        double hs = SignificantHeight(windSpeed);
        double wp = 0.877 * SeaFrame.Gravity / windSpeed;               // peak angular frequency
        double dLog = Math.Log(Math.Sqrt(LengthRatio));                  // ω spacing (log) between trains
        var weights = new double[Count];
        for (int i = 0; i < Count; i++)
        {
            double w = Math.Sqrt(SeaFrame.Gravity * 2 * Math.PI / _lengths[i]);
            double s = Math.Pow(w, -5) * Math.Exp(-1.25 * Math.Pow(wp / w, 4));
            weights[i] = s * w * dLog;                                   // S(ω)·Δω with log spacing
        }
        double sum = weights.Sum();
        for (int i = 0; i < Count; i++)
        {
            double amp = Math.Sqrt(hs * hs / 8 * weights[i] / sum * energy);
            yield return new Wave(_directions[i], _lengths[i], amp, 0, _phases[i]);
        }
    }

    /// <summary>Fully developed Pierson–Moskowitz sea: Hs ≈ 0.21·U²/g.</summary>
    public static double SignificantHeight(double windSpeed) => 0.21 * windSpeed * windSpeed / SeaFrame.Gravity;
}

/// <summary>
/// The sea the ship is in, evolving with the weather. The sea lags the wind (it takes hours to build),
/// and when the wind swings far enough a new wind sea grows in the new direction while the old one
/// fades out as swell. Feed it the weather every step; read <see cref="Waves"/>.
/// </summary>
public sealed class SeaState
{
    public const double BuildTime = 3600;          // s: e-folding time for the sea to catch up with the wind
    public const double FadeTime = 1800;           // s: old sea → new sea after a big wind shift
    public static readonly double ShiftThreshold = SeaFrame.Rad(40);
    public const double MinimumWind = 4.5;         // the sea is never a mirror: there's always a little swell

    private readonly ulong _seed;
    private int _generation;
    private WaveSpectrum _current = null!;
    private WaveSpectrum? _fading;
    private double _fade;                          // 0 = old sea only … 1 = new sea only

    public SeaState(ulong seed, WeatherState weather)
    {
        _seed = seed;
        Reset(weather);
    }

    /// <summary>The sea's own wind speed: what the waves have had time to grow to.</summary>
    public double EffectiveWind { get; private set; }

    public WaveField Waves { get; private set; } = WaveField.Calm;

    /// <summary>Start fully developed for this weather (new voyage, loaded game, debug override).</summary>
    public void Reset(WeatherState weather)
    {
        _current = new WaveSpectrum(Travel(weather), _seed + (ulong)_generation++);
        _fading = null;
        _fade = 1;
        EffectiveWind = weather.WindSpeed;
        Build();
    }

    public void Step(double dt, WeatherState weather)
    {
        if (dt <= 0) return;
        EffectiveWind += (weather.WindSpeed - EffectiveWind) * (1 - Math.Exp(-dt / BuildTime));
        if (_fading is null && Math.Abs(SeaFrame.WrapDelta(Travel(weather) - _current.Travel)) > ShiftThreshold)
        {
            _fading = _current;
            _current = new WaveSpectrum(Travel(weather), _seed + (ulong)_generation++);
            _fade = 0;
        }
        if (_fading is not null)
        {
            _fade = Math.Min(1, _fade + dt / FadeTime);
            if (_fade >= 1) _fading = null;
        }
        Build();
    }

    private void Build()
    {
        double u = Math.Max(MinimumWind, EffectiveWind);
        var waves = _current.For(u, _fade).ToList();
        if (_fading is not null) waves.AddRange(_fading.For(u, 1 - _fade));
        waves.RemoveAll(w => w.Amplitude < 0.002);
        // Gerstner steepness: keep Σ Q·k·A < 1 so crests never loop over themselves.
        int n = Math.Max(1, waves.Count);
        Waves = new WaveField(waves.Select(w => w with { Steepness = Math.Min(0.8, 0.9 / (w.WaveNumber * Math.Max(w.Amplitude, 1e-6) * n)) }));
    }

    private static double Travel(WeatherState w) => SeaFrame.WrapHeading(w.WindFrom + Math.PI);
}

