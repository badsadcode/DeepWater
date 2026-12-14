namespace DeepWater.Sim;

public enum WiperMode { Auto, Off, Intermittent, Slow, Fast }

/// <summary>
/// The bridge's straight-line wipers: on a ship they aren't the car kind on an arm, but a vertical
/// blade that slides along a rail across the whole pane and back. Every front pane has one; they all
/// run together off one switch.
///
/// Besides the blade position this keeps a strip of "how recently wiped" across a pane
/// (<see cref="Clear"/>, 1 = just wiped, 0 = as wet as the weather makes it), which the glass shader
/// uses to clear the water behind the blade and let it bead up again as rain lands.
/// Runs in real time, not sim time: wipers at ×60 would be a cartoon.
/// </summary>
public sealed class Wipers
{
    public const int Bins = 32;

    private enum Phase { Parked, Out, Back }

    private Phase _phase = Phase.Parked;
    private double _parkedFor = double.MaxValue;

    /// <summary>The switch.</summary>
    public WiperMode Mode { get; set; } = WiperMode.Auto;

    /// <summary>What the wipers are actually doing: <see cref="Mode"/>, or Auto's choice.</summary>
    public WiperMode Running { get; private set; } = WiperMode.Off;

    /// <summary>Blade position across the pane: 0 = parked at the left, 1 = the far side.</summary>
    public double Position { get; private set; }

    public bool Moving => _phase != Phase.Parked;

    /// <summary>True on the frame the blade turns round or parks: the thunk in the audio.</summary>
    public bool Turned { get; private set; }

    /// <summary>Strokes completed (out and back) since the start. For tests and curiosity.</summary>
    public int Strokes { get; private set; }

    /// <summary>How recently each strip of the pane was wiped, 1 = just now. Index 0 is the parked side.</summary>
    public double[] Clear { get; } = new double[Bins];

    /// <summary>One way across the pane, seconds.</summary>
    public static double SweepTime(WiperMode mode) => mode == WiperMode.Fast ? 0.8 : 1.5;

    /// <summary>Rest between strokes, seconds.</summary>
    public static double PauseTime(WiperMode mode) => mode switch
    {
        WiperMode.Intermittent => 6,
        WiperMode.Slow => 0.6,
        _ => 0,
    };

    /// <summary>What a watchkeeper would pick for this much water landing on the glass (0..1).</summary>
    public static WiperMode AutoFor(double water) => water switch
    {
        < 0.04 => WiperMode.Off,
        < 0.3 => WiperMode.Intermittent,
        < 0.65 => WiperMode.Slow,
        _ => WiperMode.Fast,
    };

    public static string Describe(WiperMode mode) => mode switch
    {
        WiperMode.Intermittent => "intermittent",
        _ => mode.ToString().ToLowerInvariant(),
    };

    /// <summary>Switch to the next mode: Auto → Off → Intermittent → Slow → Fast → Auto.</summary>
    public WiperMode Cycle() => Mode = (WiperMode)(((int)Mode + 1) % 5);

    /// <summary>
    /// Advance by <paramref name="dt"/> real seconds. <paramref name="water"/> is how fast water is
    /// landing on the glass, 0..1 (rain, plus any spray): it drives Auto and refills wiped glass.
    /// </summary>
    public void Step(double dt, double water)
    {
        Turned = false;
        if (dt <= 0) return;
        dt = Math.Min(dt, 0.1); // a hitch shouldn't teleport the blade across unwiped glass
        water = Math.Clamp(water, 0, 1);
        Running = Mode == WiperMode.Auto ? AutoFor(water) : Mode;

        // Water lands on the wiped strip: heavy rain fills it in a couple of seconds, drizzle in twenty.
        double refill = water * 0.6 * dt;
        for (int i = 0; i < Bins; i++) Clear[i] = Math.Max(0, Clear[i] - refill);

        double before = Position;
        double sweep = SweepTime(Running);
        switch (_phase)
        {
            case Phase.Parked:
                _parkedFor += dt;
                if (Running != WiperMode.Off && _parkedFor >= PauseTime(Running)) _phase = Phase.Out;
                break;
            case Phase.Out:
                Position += dt / sweep;
                if (Position >= 1)
                {
                    Position = 1;
                    _phase = Phase.Back;
                    Turned = true;
                }
                break;
            case Phase.Back: // always finishes the stroke and parks, even if switched off mid-way
                Position -= dt / sweep;
                if (Position <= 0)
                {
                    Position = 0;
                    _phase = Phase.Parked;
                    _parkedFor = 0;
                    Turned = true;
                    Strokes++;
                }
                break;
        }
        Wipe(before, Position);
    }

    private void Wipe(double from, double to)
    {
        if (from > to) (from, to) = (to, from);
        if (to - from <= 0) return;
        int a = (int)Math.Floor(from * Bins), b = (int)Math.Ceiling(to * Bins);
        for (int i = Math.Max(0, a); i < Math.Min(Bins, b); i++) Clear[i] = 1;
    }
}
