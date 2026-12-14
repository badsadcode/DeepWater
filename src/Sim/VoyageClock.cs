namespace DeepWater.Sim;

/// <summary>
/// Ship's time and time compression. Anything that needs the player's attention calls
/// <see cref="DropToNormal"/>: a course change, a close encounter, a fault, a port approach.
/// </summary>
public sealed class VoyageClock
{
    public static readonly double[] Rates = { 1, 2, 5, 10, 30, 60, 120, 300 };

    private int _rateIndex;

    public VoyageClock(DateTime start) => Now = start;

    /// <summary>Ship's time (local zone time of the voyage; one zone, no clock changes yet).</summary>
    public DateTime Now { get; private set; }

    public double Rate => Rates[_rateIndex];

    /// <summary>Seconds of simulated time since the epoch, for wave phases and similar maths.</summary>
    public double Seconds => (Now - DateTime.UnixEpoch).TotalSeconds;

    /// <summary>Set while sleeping or skipping: compression runs until this time, then stops.</summary>
    public DateTime? SkipUntil { get; private set; }

    public string? LastDropReason { get; private set; }

    public event Action<string>? DroppedToNormal;

    /// <summary>Advances by a real-time delta; returns the simulated delta that passed.</summary>
    public double Advance(double realSeconds)
    {
        double sim = realSeconds * Rate;
        if (SkipUntil is { } until && Now.AddSeconds(sim) >= until)
        {
            sim = (until - Now).TotalSeconds;
            SkipUntil = null;
            DropToNormal("Arrived at the chosen time");
        }
        Now = Now.AddSeconds(sim);
        return sim;
    }

    public void Faster() => _rateIndex = Math.Min(_rateIndex + 1, Rates.Length - 1);

    public void Slower() => _rateIndex = Math.Max(_rateIndex - 1, 0);

    public void SetRate(double rate)
    {
        int best = 0;
        for (int i = 0; i < Rates.Length; i++)
            if (Rates[i] <= rate) best = i;
        _rateIndex = best;
    }

    /// <summary>Sleep or skip to a chosen hour (today if still ahead, otherwise tomorrow) at max compression.</summary>
    public void SkipTo(int hour, int minute = 0)
    {
        var target = Now.Date.AddHours(hour).AddMinutes(minute);
        if (target <= Now) target = target.AddDays(1);
        SkipUntil = target;
        _rateIndex = Rates.Length - 1;
    }

    public void DropToNormal(string reason)
    {
        if (_rateIndex == 0 && SkipUntil is null) return;
        _rateIndex = 0;
        SkipUntil = null;
        LastDropReason = reason;
        DroppedToNormal?.Invoke(reason);
    }

    /// <summary>For saving and loading.</summary>
    public void Restore(DateTime now, double rate)
    {
        Now = now;
        SetRate(rate);
        SkipUntil = null;
    }
}

/// <summary>Where the sun (and a cooperative full moon) are. Simple astronomy, no ephemeris.</summary>
public static class Celestial
{
    /// <summary>Unit vector (east, up, north) towards the sun.</summary>
    public static (double East, double Up, double North) SunDirection(double latitudeDeg, DateTime time)
    {
        double lat = SeaFrame.Rad(latitudeDeg);
        double decl = SeaFrame.Rad(-23.44) * Math.Cos(2 * Math.PI * (time.DayOfYear + 10) / 365.0);
        double hourAngle = 2 * Math.PI * (time.TimeOfDay.TotalHours - 12) / 24;
        // Local horizon coordinates.
        double up = Math.Sin(lat) * Math.Sin(decl) + Math.Cos(lat) * Math.Cos(decl) * Math.Cos(hourAngle);
        double east = -Math.Cos(decl) * Math.Sin(hourAngle);
        double north = Math.Cos(lat) * Math.Sin(decl) - Math.Sin(lat) * Math.Cos(decl) * Math.Cos(hourAngle);
        double len = Math.Sqrt(up * up + east * east + north * north);
        return (east / len, up / len, north / len);
    }

    /// <summary>A full moon: roughly opposite the sun, which is astronomically lazy and visually lovely.</summary>
    public static (double East, double Up, double North) MoonDirection(double latitudeDeg, DateTime time) =>
        SunDirection(latitudeDeg, time.AddHours(12));
}
