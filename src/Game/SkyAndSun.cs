using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Environment, sky, sun, moon, cloud, fog and lightning. Lives under the world anchor so light tilts
/// with the sea, not the deck. Reads the weather from <see cref="ShipController.WeatherNow"/>.
/// </summary>
public partial class SkyAndSun : Node3D
{
    private ShipController _ship = null!;
    private WorldAnchor _anchor = null!;
    private DirectionalLight3D _sun = null!, _moon = null!, _lightning = null!;
    private ShaderMaterial _sky = null!;
    private Godot.Environment _env = null!;
    private Vector2 _cloudOffset;
    private readonly RandomNumberGenerator _rng = new() { Seed = 4021 };

    // Lightning: each strike is a short flicker pattern; we hold the current one here.
    private double _untilNextStrike = 4;
    private float _strikeAge = 99, _strikeStrength;
    private Vector3 _strikeDir = Vector3.Forward;

    /// <summary>The environment to put in a WorldEnvironment (Main does that: it owns the scene root).</summary>
    public Godot.Environment Environment => _env;

    /// <summary>0 at night, 1 in full day, smooth through twilight. Bridge screens dim with this.</summary>
    public float Daylight { get; private set; } = 1;

    /// <summary>Light reaching the deck, 0..1 (daylight dimmed by cloud). Rain streaks and wet decks use it.</summary>
    public float Brightness { get; private set; } = 1;

    /// <summary>A lightning strike: distance in metres. Thunder (WeatherAudio) arrives distance / 343 s later.</summary>
    public event Action<double>? Strike;

    public void Bind(ShipController ship, WorldAnchor anchor)
    {
        _ship = ship;
        _anchor = anchor;
        Name = "SkyAndSun";
        _sky = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/sky.gdshader") };
        _env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Godot.Sky { SkyMaterial = _sky, RadianceSize = Godot.Sky.RadianceSizeEnum.Size256 },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            FogEnabled = true,
            FogDensity = 0.00012f,
            FogSkyAffect = 0.15f,
            FogAerialPerspective = 0.6f,
        };
    }

    public override void _Ready()
    {
        _sun = new DirectionalLight3D
        {
            Name = "Sun", ShadowEnabled = true, LightColor = new Color(1, 0.96f, 0.9f),
            DirectionalShadowMaxDistance = 400,
        };
        _moon = new DirectionalLight3D
        {
            Name = "Moon", ShadowEnabled = false, LightColor = new Color(0.55f, 0.65f, 0.85f), LightEnergy = 0.06f,
        };
        _lightning = new DirectionalLight3D
        {
            Name = "Lightning", ShadowEnabled = false, LightColor = new Color(0.8f, 0.85f, 1f), LightEnergy = 0, Visible = false,
        };
        AddChild(_sun);
        AddChild(_moon);
        AddChild(_lightning);
    }

    public override void _Process(double delta)
    {
        var w = _ship.WeatherNow;
        float cloud = (float)w.Cloud, rain = (float)w.Rain;
        var pos = _ship.Position;
        var sun = Celestial.SunDirection(pos.Lat, _ship.Clock.Now);
        var moon = Celestial.MoonDirection(pos.Lat, _ship.Clock.Now);
        var sunLocal = GodotSea.ToGodot(sun.East, sun.Up, sun.North).Normalized();
        var moonLocal = GodotSea.ToGodot(moon.East, moon.Up, moon.North).Normalized();
        Aim(_sun, sunLocal);
        Aim(_moon, moonLocal);

        // Overcast takes the direct sun away (and its shadows); diffuse light survives better.
        float daylight = Mathf.SmoothStep(-0.12f, 0.12f, (float)sun.Up);
        Daylight = daylight;
        float sunBlock = Mathf.Clamp(cloud * 1.1f - 0.1f, 0, 0.92f);
        _sun.LightEnergy = Mathf.SmoothStep(-0.02f, 0.15f, (float)sun.Up) * 1.3f * (1 - sunBlock);
        _sun.LightColor = new Color(1, Mathf.Lerp(0.6f, 0.96f, daylight), Mathf.Lerp(0.4f, 0.9f, daylight));
        _sun.Visible = sun.Up > -0.05 && sunBlock < 0.9f;
        _moon.LightEnergy = 0.16f * (1 - daylight) * Mathf.SmoothStep(-0.05f, 0.1f, (float)moon.Up) * (1 - cloud) * (1 - cloud);
        _moon.Visible = _moon.LightEnergy > 0.002f; // no moon glint on the water under overcast
        Brightness = daylight * (1 - 0.55f * cloud - 0.2f * rain);
        _env.AmbientLightEnergy = Mathf.Lerp(0.25f, 1f, daylight) * (1 - 0.25f * rain);

        // Fog from visibility: 5% contrast at the visibility distance → density = 3 / V.
        // In thick weather the sky's horizon disappears too, and the haze goes a flat grey.
        float vis = (float)w.Visibility;
        float thick = Mathf.SmoothStep(9000, 1500, vis);
        _env.FogDensity = Mathf.Max(0.00012f, 3f / vis);
        _env.FogSkyAffect = Mathf.Lerp(0.15f, 1f, thick);
        _env.FogAerialPerspective = Mathf.Lerp(0.6f, 0.05f, thick);
        var haze = new Color(0.62f, 0.7f, 0.78f).Lerp(new Color(0.5f, 0.53f, 0.56f), Mathf.Max(thick, cloud * 0.7f));
        _env.FogLightColor = haze * Mathf.Lerp(0.03f, 1f, daylight) * (1 - 0.35f * cloud) * (1 - 0.35f * rain);

        // Cloud drifts downwind (in sim time, so it races at ×300).
        double sim = delta * _ship.Clock.Rate;
        var (we, wn) = SeaFrame.HeadingVector(w.WindFrom + Math.PI);
        _cloudOffset -= new Vector2((float)(we * w.WindSpeed * 1.6 * sim), (float)(-wn * w.WindSpeed * 1.6 * sim));
        _cloudOffset = new Vector2(Mathf.PosMod(_cloudOffset.X, 260_000f), Mathf.PosMod(_cloudOffset.Y, 260_000f));

        StepLightning((float)delta, w);

        // Sky shader works in render space; hand it the world's tilt so the horizon matches the sea.
        var worldBasis = _anchor.GlobalTransform.Basis;
        _sky.SetShaderParameter("sea_from_render", worldBasis.Transposed());
        _sky.SetShaderParameter("sun_dir", worldBasis * sunLocal);
        _sky.SetShaderParameter("moon_dir", worldBasis * moonLocal);
        _sky.SetShaderParameter("daylight", daylight);
        _sky.SetShaderParameter("overcast", cloud);
        _sky.SetShaderParameter("rain", rain);
        _sky.SetShaderParameter("cloud_offset", _cloudOffset);
    }

    /// <summary>
    /// Strikes come at random while there's thunder about: mostly far off (a flicker on the horizon),
    /// sometimes close (the whole ship lights up and the thunder follows almost at once).
    /// Runs on real time: lightning at ×300 would be a strobe light.
    /// </summary>
    private void StepLightning(float dt, WeatherState w)
    {
        _strikeAge += dt;
        if (w.Thunder > 0.03)
        {
            _untilNextStrike -= dt * w.Thunder;
            if (_untilNextStrike <= 0)
            {
                _untilNextStrike = _rng.RandfRange(4, 16);
                // Distance: weak thunder is far away; strong thunder is overhead (sometimes).
                double near = Math.Pow(_rng.Randf(), 1.0 / Math.Max(0.2, w.Thunder));
                double distance = Mathf.Lerp(30_000, 900, (float)near);
                double bearing = w.WindFrom + SeaFrame.Rad(_rng.RandfRange(-70, 70)); // storms come from upwind
                double elevation = Mathf.Lerp(0.05f, 0.5f, (float)near);
                var (e, n) = SeaFrame.HeadingVector(bearing);
                _strikeDir = GodotSea.ToGodot(e, elevation, n).Normalized();
                _strikeStrength = (float)Math.Clamp(5000 / distance, 0.15, 1.6);
                _strikeAge = 0;
                Strike?.Invoke(distance);
            }
        }

        // Flicker: two or three pulses over ~0.4 s.
        float f = 0;
        if (_strikeAge < 0.5f)
        {
            float t = _strikeAge;
            f = Pulse(t, 0.0f, 0.06f) + 0.6f * Pulse(t, 0.12f, 0.05f) + 0.9f * Pulse(t, 0.25f, 0.08f);
            f *= _strikeStrength;
        }
        _sky.SetShaderParameter("flash", f);
        _sky.SetShaderParameter("flash_dir", _strikeDir);
        bool close = _strikeStrength > 0.6f;
        _lightning.Visible = f > 0.01f && close;
        if (_lightning.Visible)
        {
            _lightning.LightEnergy = f * 1.8f;
            Aim(_lightning, _strikeDir); // sea frame, like the sun: this node lives under the world anchor
        }
    }

    private static float Pulse(float t, float start, float length) =>
        t < start || t > start + length ? 0 : Mathf.Sin((t - start) / length * Mathf.Pi);

    private static void Aim(DirectionalLight3D light, Vector3 towardsLight)
    {
        // Directional lights shine along their -Z.
        var up = Mathf.Abs(towardsLight.Y) > 0.99f ? Vector3.Forward : Vector3.Up;
        light.Basis = Basis.LookingAt(-towardsLight, up);
    }
}
