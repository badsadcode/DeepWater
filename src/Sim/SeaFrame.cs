namespace DeepWater.Sim;

/// <summary>
/// Conventions shared by every simulation class. Read this before touching any maths.
///
/// Sea frame: x = east (m), y = north (m), up is up. Double precision: an Atlantic crossing
/// is millions of metres and floats stop being trustworthy long before New York.
///
/// Headings are nautical: radians clockwise from north (0 = N, π/2 = E).
///
/// Ship body frame: u = forward (surge), v = starboard (sway), r = yaw rate, positive when
/// the bow swings to starboard (heading increasing). Rudder angle positive = turning to starboard.
/// Roll positive = starboard side down. Pitch positive = bow up.
///
/// Godot mapping (see Game/Godot.cs helpers): Godot X = east, Godot Y = up, Godot Z = -north,
/// ship-local bow = -Z, starboard = +X.
/// </summary>
public static class SeaFrame
{
    public const double Gravity = 9.81;
    public const double WaterDensity = 1025.0;
    public const double AirDensity = 1.225;
    public const double MetresPerNauticalMile = 1852.0;
    public const double KnotsPerMetrePerSecond = 3600.0 / 1852.0;

    public static double Deg(double rad) => rad * 180.0 / Math.PI;
    public static double Rad(double deg) => deg * Math.PI / 180.0;

    /// <summary>Wraps an angle into [0, 2π).</summary>
    public static double WrapHeading(double rad)
    {
        double a = rad % (2 * Math.PI);
        return a < 0 ? a + 2 * Math.PI : a;
    }

    /// <summary>Wraps an angle difference into (-π, π].</summary>
    public static double WrapDelta(double rad)
    {
        double a = WrapHeading(rad);
        return a > Math.PI ? a - 2 * Math.PI : a;
    }

    /// <summary>Unit vector (east, north) a heading points along.</summary>
    public static (double East, double North) HeadingVector(double heading) => (Math.Sin(heading), Math.Cos(heading));
}

/// <summary>Small seeded RNG (SplitMix64): same seed, same sea, on every platform and runtime.</summary>
public sealed class SeededRandom
{
    private ulong _state;

    public SeededRandom(ulong seed) => _state = seed;

    public ulong NextULong()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Uniform in [0, 1).</summary>
    public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

    public double Range(double min, double max) => min + (max - min) * NextDouble();

    public int Range(int minInclusive, int maxExclusive) => minInclusive + (int)(NextDouble() * (maxExclusive - minInclusive));
}
