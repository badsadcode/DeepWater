using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Wind, rain and thunder, synthesised (like the horn: no samples to lose).
///
/// Wind: low-passed noise whose brightness and level follow the apparent wind where you stand,
/// plus a resonant whistle in strong winds (the container rows sing). Rain: hiss and individual drop
/// clicks. Thunder: a crack for close strikes, then a long rolling rumble, arriving distance / 343 s
/// after the flash. Step indoors (bridge, accommodation) and it all goes muffled and distant.
///
/// Also the ship's own weather noises: a slam at the bow arrives as a deep thud through the steel
/// (structure-borne, so walls don't muffle it), and on the bridge you hear the wiper motors, the
/// blades swishing water and the clunk as they turn at the end of each stroke.
/// </summary>
public partial class WeatherAudio : AudioStreamPlayer
{
    private const float MixRate = 22050;
    private const double SpeedOfSound = 343;

    private ShipController _ship = null!;
    private PlayerController _player = null!;
    private AudioStreamGeneratorPlayback _playback = null!;

    // Targets set each frame; the sample loop eases towards them so nothing clicks.
    private float _windAmp, _windCut, _whistleAmp, _whistleFreq, _rainAmp, _indoor;
    private float _sWindAmp, _sWindCut, _sWhistleAmp, _sWhistleFreq, _sRainAmp, _sIndoor;

    // Filter state, per channel where the stereo image matters.
    private readonly float[] _lp1 = new float[2], _lp2 = new float[2], _rainLp = new float[2], _svfLow = new float[2], _svfBand = new float[2];
    private readonly float[] _indoorLp1 = new float[2], _indoorLp2 = new float[2];
    private readonly float[] _click = new float[2];
    private readonly float[] _frame = new float[2]; // reused: the loop runs 22,050 times a second
    private uint _noise = 0x9E3779B9;

    private sealed class Rumble
    {
        public double Delay, Age, Length;
        public float Loudness, Crack, Brown, Slow, SlowTarget;
        public double SlowTimer;
    }
    private readonly List<Rumble> _rumbles = new();

    // Slam thud and wipers.
    private float _slamAge = 99, _slamAmp, _slamFreq, _slamPhase, _slamBrown;
    private float _wiper, _sWiper, _wiperWater, _motorPhase, _clunk, _clunkPhase;

    // Heavy rolling: the hull groans at the end of each big roll.
    private float _groanAge = 99, _groanAmp, _groanPhase, _groanLow, _groanBand;
    private double _lastRollRate;

    // Containers going over: a steel crash, a scrape, and (later) the splash.
    private float _crashAge = 99, _crashAmp, _crashBrown;
    private float _sploshAge = 99, _sploshAmp, _sploshBand, _sploshLow, _sploshPhase;
    private readonly float[] _crashPhase = new float[4];
    private static readonly float[] CrashPartials = { 87, 141, 233, 389 }; // an empty steel box rings inharmonically

    // Green water: the roar of a sea across the foredeck.
    private float _rushAge = 99, _rushAmp;
    private readonly float[] _rushLp = new float[2];

    public void Bind(ShipController ship, PlayerController player, SkyAndSun sky)
    {
        _ship = ship;
        _player = player;
        sky.Strike += distance => _rumbles.Add(new Rumble
        {
            Delay = distance / SpeedOfSound,
            Length = 3 + distance / 3000 + GD.Randf() * 3,
            Loudness = (float)Math.Clamp(2500 / distance, 0.12, 1.0),
            Crack = distance < 2500 ? 1 : 0,
        });
        ship.SprayBurst += strength =>
        {
            _slamAge = 0;
            _slamAmp = 0.25f + 0.55f * (float)strength;
            _slamFreq = 34 + 12 * Noise01();
        };
        ship.GreenSea += _ =>
        {
            _slamAge = 0;
            _slamAmp = 1;
            _slamFreq = 30;
            _rushAge = 0;
            // Loud on the foredeck, a distant roar from the bridge 250 m aft.
            float fromBow = Mathf.Abs(_player.GlobalPosition.Z + ShipLayout.HalfLength);
            _rushAmp = Mathf.Clamp(1.2f / (1 + fromBow / 35), 0.12f, 1.1f);
        };
        ship.ContainersLost += lost =>
        {
            var (slot, _) = lost[0];
            var at = new Vector3(ShipLayout.RowCentreX(slot.Row), ShipLayout.HatchTop, ShipLayout.BayCentreZ(slot.Bay));
            Crash(_player.GlobalPosition.DistanceTo(at));
        };
    }

    /// <summary>Boxes going over the side, <paramref name="distance"/> metres from where you stand.</summary>
    private void Crash(float distance)
    {
        _crashAge = 0;
        _crashAmp = Mathf.Clamp(60 / (20 + distance), 0.15f, 1.2f);
    }

    /// <summary>A boot coming down in a puddle (0..1: a dainty step to a stamp).</summary>
    public void Splosh(float strength)
    {
        _sploshAge = 0;
        _sploshAmp = Mathf.Clamp(strength, 0.1f, 1) * (0.8f + 0.4f * GD.Randf());
    }

    public override void _Ready()
    {
        Name = "WeatherAudio";
        Stream = new AudioStreamGenerator { MixRate = MixRate, BufferLength = 0.15f };
        VolumeDb = -3;
        Play();
        _playback = (AudioStreamGeneratorPlayback)GetStreamPlayback();
    }

    public override void _Process(double delta)
    {
        // The end of a big roll: the rate changes sign while she's well over.
        double rate = _ship.Motion.RollRate, roll = Math.Abs(_ship.Motion.Roll);
        if (Math.Sign(rate) != Math.Sign(_lastRollRate) && roll > SeaFrame.Rad(12))
        {
            _groanAge = 0;
            _groanAmp = Mathf.Clamp((float)((roll - SeaFrame.Rad(12)) / SeaFrame.Rad(18)), 0.15f, 1);
        }
        _lastRollRate = rate;

        var w = _ship.WeatherNow;
        var s = _ship.State;

        // Apparent wind where you stand: true wind (with gusts) minus our own way through the water.
        var (ae, an) = _ship.Dynamics.Wind.ApparentOver(s);
        float apparent = (float)Math.Sqrt(ae * ae + an * an);
        // Higher up, more exposed: the bridge wing is windier than the walkway between the stacks.
        float height = Mathf.Clamp((_player.GlobalPosition.Y - ShipLayout.MainDeck) / 25f, 0, 1);
        apparent *= 0.75f + 0.35f * height;

        _windAmp = Mathf.Pow(Mathf.Clamp((apparent - 2) / 26, 0, 1), 1.2f) * 0.9f;
        _windCut = 120 + apparent * 28;
        _whistleAmp = Mathf.Clamp((apparent - 14) / 14, 0, 1) * 0.25f;
        _whistleFreq = 420 + apparent * 14;
        _rainAmp = (float)w.Rain * 0.5f;
        _indoor = ShipLayout.IsIndoors(_player.GlobalPosition) ? 1 : 0;

        // Wipers: only heard from inside the bridge room, where they are a foot from your head.
        var wipers = _ship.Wipers;
        bool onBridge = ShipLayout.Shelters[0].HasPoint(_player.GlobalPosition);
        _wiper = onBridge && wipers.Moving ? 1 : 0;
        _wiperWater = Mathf.Clamp((float)Math.Max(_ship.GlassWetness, _ship.WindowSalt), 0.15f, 1);
        if (onBridge && wipers.Turned) _clunk = 1;

        Fill();
    }

    private void Fill()
    {
        int frames = _playback.GetFramesAvailable();
        float dt = 1f / MixRate;
        float ease = 1 - Mathf.Exp(-dt / 0.25f);
        float doorEase = 1 - Mathf.Exp(-dt / 0.12f); // stepping through a door is quick
        for (int i = 0; i < frames; i++)
        {
            _sWindAmp += (_windAmp - _sWindAmp) * ease;
            _sWindCut += (_windCut - _sWindCut) * ease;
            _sWhistleAmp += (_whistleAmp - _sWhistleAmp) * ease;
            _sWhistleFreq += (_whistleFreq - _sWhistleFreq) * ease;
            _sRainAmp += (_rainAmp - _sRainAmp) * ease;
            _sIndoor += (_indoor - _sIndoor) * doorEase;
            _sWiper += (_wiper - _sWiper) * doorEase;

            float aWind = 1 - Mathf.Exp(-Mathf.Tau * _sWindCut / MixRate);
            float windGain = Mathf.Sqrt(MixRate / (2 * _sWindCut)) * 0.35f; // low-passed noise is quiet: make up the level
            float fSvf = 2 * Mathf.Sin(Mathf.Pi * _sWhistleFreq / MixRate);
            float aRain = 1 - Mathf.Exp(-Mathf.Tau * 2500 / MixRate);
            float aIndoor = 1 - Mathf.Exp(-Mathf.Tau * 280 / MixRate);

            float thunder = ThunderSample(dt) + CrashSample(dt) + SploshSample(dt);
            float ship = SlamSample(dt) + WiperSample(dt) + GroanSample(dt);
            if (_rushAge < 6) _rushAge += dt;
            var frame = _frame;
            for (int c = 0; c < 2; c++)
            {
                float n = Noise();
                // Wind: two one-pole low-passes.
                _lp1[c] += aWind * (n - _lp1[c]);
                _lp2[c] += aWind * (_lp1[c] - _lp2[c]);
                float windSound = _lp2[c] * windGain * _sWindAmp;
                // Whistle: a resonant band-pass (state-variable filter), q ≈ 1/12.
                float high = n - _svfLow[c] - 0.08f * _svfBand[c];
                _svfBand[c] += fSvf * high;
                _svfLow[c] += fSvf * _svfBand[c];
                windSound += _svfBand[c] * 0.08f * _sWhistleAmp;

                // Rain: high-passed hiss plus single drops (short decaying clicks).
                _rainLp[c] += aRain * (n - _rainLp[c]);
                float hiss = (n - _rainLp[c]) * 0.25f;
                if (Noise01() < _sRainAmp * 0.012f) _click[c] = (Noise01() * 0.8f + 0.2f) * (Noise01() < 0.5f ? 1 : -1);
                _click[c] *= 0.86f;
                float rainSound = (hiss + _click[c] * 0.5f) * _sRainAmp;

                // Green water: a roar of broken water, swelling fast and draining away over seconds.
                float rush = 0;
                if (_rushAge < 6)
                {
                    _rushLp[c] += 0.12f * (n - _rushLp[c]);
                    float env = (1 - Mathf.Exp(-_rushAge / 0.15f)) * Mathf.Exp(-_rushAge / 1.6f);
                    rush = (_rushLp[c] * 2.2f + n * 0.25f) * env * _rushAmp;
                }

                // Indoors: through a steel wall and double glazing, only the low end gets in.
                float outside = windSound + rainSound + thunder + rush;
                _indoorLp1[c] += aIndoor * (outside - _indoorLp1[c]);
                _indoorLp2[c] += aIndoor * (_indoorLp1[c] - _indoorLp2[c]);
                float inside = _indoorLp2[c] * 0.55f + rainSound * 0.06f; // a little patter on the glass
                float swish = (n - _rainLp[c]) * 0.05f * _sWiper * _wiperWater; // blade on wet glass
                frame[c] = Mathf.Tanh((Mathf.Lerp(outside, inside, _sIndoor) + ship + swish) * 0.9f);
            }
            _playback.PushFrame(new Vector2(frame[0], frame[1]));
        }
    }

    private float ThunderSample(float dt)
    {
        float sum = 0;
        for (int i = _rumbles.Count - 1; i >= 0; i--)
        {
            var r = _rumbles[i];
            if (r.Delay > 0) { r.Delay -= dt; continue; }
            r.Age += dt;
            if (r.Age > r.Length) { _rumbles.RemoveAt(i); continue; }
            // Brown noise for the rumble, a slowly wandering level for the "rolling".
            r.Brown = Mathf.Clamp(r.Brown * 0.998f + Noise() * 0.06f, -1, 1);
            r.SlowTimer -= dt;
            if (r.SlowTimer <= 0) { r.SlowTimer = 0.15 + Noise01() * 0.5; r.SlowTarget = 0.3f + 0.7f * Noise01(); }
            r.Slow += (r.SlowTarget - r.Slow) * 0.0008f;
            float t = (float)r.Age;
            float env = (1 - Mathf.Exp(-t / 0.08f)) * Mathf.Exp(-t / (float)(r.Length * 0.35));
            float rumble = r.Brown * env * r.Slow * 1.8f;
            float crack = r.Crack * Noise() * Mathf.Exp(-t / 0.05f) * 0.9f;
            sum += (rumble + crack) * r.Loudness;
        }
        return sum;
    }

    /// <summary>
    /// Containers letting go: a ringing steel crash as the stack tears off its twistlocks, a grinding
    /// scrape as it goes over, then the boom of a 30-tonne box hitting the sea about two seconds later.
    /// </summary>
    private float CrashSample(float dt)
    {
        if (_crashAge > 5) return 0;
        _crashAge += dt;
        float t = _crashAge, sum = 0;
        for (int i = 0; i < CrashPartials.Length; i++)
        {
            _crashPhase[i] += Mathf.Tau * CrashPartials[i] * (1 - 0.04f * t) * dt; // sagging pitch: it's falling apart
            sum += Mathf.Sin(_crashPhase[i]) * Mathf.Exp(-t / (0.5f - 0.08f * i)) / (1 + i * 0.6f);
        }
        float hit = (1 - Mathf.Exp(-t / 0.004f)) * 0.9f;
        float scrape = Noise() * 0.35f * Mathf.Clamp(t / 0.2f, 0, 1) * Mathf.Exp(-t / 0.9f) * (0.6f + 0.4f * Mathf.Sin(t * 37));
        _crashBrown = Mathf.Clamp(_crashBrown * 0.996f + Noise() * 0.05f, -1, 1);
        float splashT = t - 2.1f;
        float splash = splashT > 0 ? _crashBrown * 1.6f * (1 - Mathf.Exp(-splashT / 0.02f)) * Mathf.Exp(-splashT / 0.7f) : 0;
        return (sum * hit + scrape + splash) * _crashAmp;
    }

    /// <summary>
    /// A big ship at the end of a heavy roll: a long, low groan of steel working, sliding down in pitch,
    /// with a dry creak on top. Heard everywhere aboard, indoors most of all, so it goes in with the ship sounds.
    /// </summary>
    private float GroanSample(float dt)
    {
        if (_groanAge > 3) return 0;
        _groanAge += dt;
        float t = _groanAge;
        float freq = 48 - 10 * Mathf.Clamp(t / 2.5f, 0, 1);
        _groanPhase += Mathf.Tau * freq * dt;
        // A resonant band of noise around the groan frequency, plus the tone itself.
        float f = 2 * Mathf.Sin(Mathf.Pi * freq / MixRate);
        float high = Noise() - _groanLow - 0.15f * _groanBand;
        _groanBand += f * high;
        _groanLow += f * _groanBand;
        float env = Mathf.Clamp(t / 0.6f, 0, 1) * Mathf.Exp(-Mathf.Max(0, t - 0.6f) / 0.8f);
        float creak = Noise01() < 0.02f * env ? Noise() * 0.5f : 0;
        return (Mathf.Sin(_groanPhase) * 0.35f + _groanBand * 0.08f + creak) * env * _groanAmp;
    }

    /// <summary>
    /// A splosh: a slap of band-passed noise (the boot hitting the water) and a quick falling "plip"
    /// (the cavity it leaves closing), gone in a fifth of a second.
    /// </summary>
    private float SploshSample(float dt)
    {
        if (_sploshAge > 0.4f) return 0;
        _sploshAge += dt;
        float t = _sploshAge;
        const float f = 0.5f; // a wide band around 1.6 kHz
        float high = Noise() - _sploshLow - 0.6f * _sploshBand;
        _sploshBand += f * high;
        _sploshLow += f * _sploshBand;
        float slap = _sploshBand * (1 - Mathf.Exp(-t / 0.003f)) * Mathf.Exp(-t / 0.05f);
        _sploshPhase += Mathf.Tau * (900 - 1500 * t) * dt;
        float plip = Mathf.Sin(_sploshPhase) * Mathf.Clamp((t - 0.03f) / 0.01f, 0, 1) * Mathf.Exp(-Mathf.Max(0, t - 0.03f) / 0.04f);
        return (slap * 0.5f + plip * 0.12f) * _sploshAmp;
    }

    /// <summary>A slam: a low, fast-decaying boom with some rumble, the hull ringing for a moment.</summary>
    private float SlamSample(float dt)
    {
        if (_slamAge > 2) return 0;
        _slamAge += dt;
        _slamPhase += Mathf.Tau * _slamFreq * dt;
        _slamBrown = Mathf.Clamp(_slamBrown * 0.995f + Noise() * 0.05f, -1, 1);
        float env = (1 - Mathf.Exp(-_slamAge / 0.012f)) * Mathf.Exp(-_slamAge / 0.4f);
        return (Mathf.Sin(_slamPhase) * 0.8f + _slamBrown * 0.9f) * env * _slamAmp;
    }

    /// <summary>Wiper motors (a low buzz while the blades move) and the clunk when they turn round.</summary>
    private float WiperSample(float dt)
    {
        _motorPhase += Mathf.Tau * 96 * dt;
        float motor = (Mathf.Sin(_motorPhase) * 0.6f + Mathf.Sin(_motorPhase * 2) * 0.25f) * 0.035f * _sWiper;
        float clunk = 0;
        if (_clunk > 0.001f)
        {
            _clunkPhase += Mathf.Tau * 70 * dt;
            clunk = (Mathf.Sin(_clunkPhase) * 0.12f + Noise() * 0.05f * _clunk) * _clunk;
            _clunk *= Mathf.Exp(-dt / 0.05f);
        }
        else _clunkPhase = 0;
        return motor + clunk;
    }

    // xorshift32: cheap noise in the audio loop.
    private float Noise() => Noise01() * 2 - 1;

    private float Noise01()
    {
        _noise ^= _noise << 13;
        _noise ^= _noise >> 17;
        _noise ^= _noise << 5;
        return (_noise & 0xFFFFFF) / (float)0xFFFFFF;
    }
}
