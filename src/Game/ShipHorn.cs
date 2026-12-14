using Godot;

namespace DeepWater.Game;

/// <summary>
/// The all-important horn, synthesised: no samples, so it can't be lost in an asset folder.
///
/// H (hold): the real thing. A big ship's whistle sits around 70–200 Hz; ours is 82 Hz with
/// a rich harmonic stack, a slight pitch "bloom" as the air comes up to pressure, and a slow decay.
///
/// J: PITIPEWPEW WIW WIW. As specified in docs/DESIGN.md. Not COLREGs-compliant.
/// </summary>
public partial class ShipHorn : AudioStreamPlayer3D
{
    private const float MixRate = 22050;
    private const float Fundamental = 82;

    private AudioStreamGeneratorPlayback _playback = null!;
    private double _t;
    private float _envelope, _bloom;

    // PEW sequence: (duration s, start Hz, end Hz, wobble Hz); 0 Hz = silence.
    private static readonly (float Dur, float F0, float F1, float Wobble)[] Pew =
    {
        (0.07f, 1500, 1700, 0), (0.05f, 0, 0, 0),          // PI
        (0.07f, 1300, 1500, 0), (0.06f, 0, 0, 0),          // TI
        (0.20f, 1600, 420, 0), (0.05f, 0, 0, 0),           // PEW
        (0.20f, 1500, 380, 0), (0.22f, 0, 0, 0),           // PEW
        (0.30f, 520, 1100, 9), (0.10f, 0, 0, 0),           // WIW
        (0.34f, 520, 1150, 9),                             // WIW
    };
    private int _pewIndex = -1;
    private float _pewTime;
    private double _pewPhase;

    public bool Sounding { get; private set; }

    public override void _Ready()
    {
        Name = "Horn";
        Position = new Vector3(0, ShipLayout.BridgeDeck + 9, 118);
        Stream = new AudioStreamGenerator { MixRate = MixRate, BufferLength = 0.12f };
        UnitSize = 60;
        MaxDistance = 0;
        Play();
        _playback = (AudioStreamGeneratorPlayback)GetStreamPlayback();
    }

    public override void _Process(double delta)
    {
        Sounding = Input.IsActionPressed(Controls.Horn);
        if (Input.IsActionJustPressed(Controls.Pew)) { _pewIndex = 0; _pewTime = 0; }

        int frames = _playback.GetFramesAvailable();
        float dt = 1f / MixRate;
        for (int i = 0; i < frames; i++)
        {
            // Envelope: 0.25 s attack, 0.9 s release. The bloom lifts the pitch ~6% as pressure builds.
            float target = Sounding ? 1 : 0;
            _envelope += (target - _envelope) * dt / (Sounding ? 0.25f : 0.9f);
            _bloom += ((Sounding ? 1 : 0) - _bloom) * dt / 0.6f;
            float horn = 0;
            if (_envelope > 0.0005f)
            {
                double f = Fundamental * (0.94 + 0.06 * _bloom);
                for (int h = 1; h <= 9; h++)
                {
                    float amp = 1f / Mathf.Pow(h, 0.85f);
                    horn += amp * (float)Math.Sin(2 * Math.PI * f * h * _t) + amp * 0.4f * (float)Math.Sin(2 * Math.PI * f * 1.004 * h * _t);
                }
                horn = Mathf.Tanh(horn * 0.35f) * _envelope;
            }
            else if (!Sounding)
            {
                _t = 0; // silent: restart the oscillators so their phase never drifts into float mush
            }
            float pew = PewSample(dt);
            float s = horn * 0.8f + pew * 0.35f;
            _playback.PushFrame(new Vector2(s, s));
            _t += dt;
        }
    }

    private float PewSample(float dt)
    {
        if (_pewIndex < 0) return 0;
        var (dur, f0, f1, wobble) = Pew[_pewIndex];
        float u = _pewTime / dur;
        float s = 0;
        if (f0 > 0)
        {
            float f = Mathf.Lerp(f0, f1, u) * (1 + 0.08f * Mathf.Sin(2 * Mathf.Pi * wobble * _pewTime));
            _pewPhase += f * dt;
            // Square-ish chiptune voice with soft edges on each note.
            s = Math.Sign(Math.Sin(2 * Math.PI * _pewPhase)) * Mathf.Min(1, Mathf.Min(u, 1 - u) * 20);
        }
        _pewTime += dt;
        if (_pewTime >= dur)
        {
            _pewTime = 0;
            _pewIndex++;
            if (_pewIndex >= Pew.Length) _pewIndex = -1;
        }
        return s;
    }
}
