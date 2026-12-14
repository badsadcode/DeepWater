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
    public const int MaxWaves = 8;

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
