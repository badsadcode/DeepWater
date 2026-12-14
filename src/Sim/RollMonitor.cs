namespace DeepWater.Sim;

/// <summary>
/// What a parametric-roll alarm on a real bridge does: watch the roll and the waves along the hull,
/// and shout when the roll is big, building, and running at about twice the period of the GM swing.
/// The swing is read the way the loading computer could: from the draft sensors forward, amidships
/// and aft, as the sea amidships against the mean at the ends ("relief", see HullMotion.Relief).
/// A roll period that's double it is the signature of the GM being pumped twice per roll, rather
/// than of the waves rocking her directly. (Pitch would be the textbook signal, but in a mixed sea
/// it follows the longest waves, not the ones the length of the ship that do the pumping.)
///
/// Periods are measured between zero up-crossings; amplitudes are the peaks between crossings.
/// </summary>
public sealed class RollMonitor
{
    public const double AlarmRoll = 0.17;        // rad (~10°): below this, nobody's worried
    public const double HeavyRoll = 0.38;        // rad (~22°): heavy rolling, whatever the cause
    public const double MinRatio = 1.6, MaxRatio = 2.5;
    public const double MinRelief = 0.5;         // m: below this the GM barely swings, whatever its period

    private double _lastRoll, _lastRelief, _time;
    private double _rollUpAt = double.NaN, _reliefUpAt = double.NaN;
    private double _peak, _reliefPeak;
    private readonly Queue<double> _peaks = new();
    private readonly Queue<double> _swingPeriods = new();

    /// <summary>Recent roll period, s (0 until measured).</summary>
    public double RollPeriod { get; private set; }
    /// <summary>Recent period of the GM swing, s: the mean of the last few.</summary>
    public double SwingPeriod { get; private set; }
    /// <summary>Recent size of the relief, m (decays slowly).</summary>
    public double Relief { get; private set; }
    /// <summary>Largest roll in the last few swings, rad.</summary>
    public double Amplitude => _peaks.Count == 0 ? 0 : _peaks.Max();
    /// <summary>Roll period over the GM-swing period: about 2 when it's parametric.</summary>
    public double Ratio => SwingPeriod > 0 && RollPeriod > 0 ? RollPeriod / SwingPeriod : 0;

    /// <summary>Big, roughly twice the swing period, and the last swing bigger than the one before.</summary>
    public bool Parametric { get; private set; }
    public bool Heavy => Amplitude >= HeavyRoll;

    public void Reset()
    {
        _peaks.Clear();
        _swingPeriods.Clear();
        _rollUpAt = _reliefUpAt = double.NaN;
        _peak = _reliefPeak = 0;
        RollPeriod = SwingPeriod = Relief = 0;
        Parametric = false;
    }

    /// <param name="relief">Sea amidships minus the mean at the ends, m (HullMotion.Relief).</param>
    public void Step(double dt, double roll, double relief)
    {
        if (dt <= 0) return;
        if (dt > 1) { Reset(); _lastRoll = roll; _lastRelief = relief; return; } // time compression: no sense of period
        _time += dt;
        _reliefPeak = Math.Max(_reliefPeak * Math.Exp(-dt / 60), Math.Abs(relief));
        Relief = _reliefPeak;

        _peak = Math.Max(_peak, Math.Abs(roll));
        if (Math.Sign(roll) != Math.Sign(_lastRoll) && _lastRoll != 0)
        {
            // A swing ends at each zero crossing: its peak is one amplitude.
            _peaks.Enqueue(_peak);
            while (_peaks.Count > 4) _peaks.Dequeue();
            _peak = 0;
            if (roll > 0)
            {
                if (!double.IsNaN(_rollUpAt)) RollPeriod = _time - _rollUpAt;
                _rollUpAt = _time;
            }
            Evaluate();
        }
        if (relief > 0 && _lastRelief <= 0)
        {
            if (!double.IsNaN(_reliefUpAt))
            {
                _swingPeriods.Enqueue(_time - _reliefUpAt);
                while (_swingPeriods.Count > 6) _swingPeriods.Dequeue();
                SwingPeriod = _swingPeriods.Average();
            }
            _reliefUpAt = _time;
        }
        _lastRoll = roll;
        _lastRelief = relief;
    }

    private void Evaluate()
    {
        var peaks = _peaks.ToArray();
        double last = peaks[^1];
        bool tuned = Ratio >= MinRatio && Ratio <= MaxRatio && Relief >= MinRelief;
        bool building = peaks.Length >= 2 && last > peaks[^2] * 1.05;
        if (!Parametric) Parametric = last >= AlarmRoll && tuned && building;
        else Parametric = last >= AlarmRoll * 0.7 && tuned; // stays on while it lasts, building or not
    }
}
