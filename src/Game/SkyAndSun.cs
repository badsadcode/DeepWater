using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>Environment, sky, sun and moon. Lives under the world anchor so light tilts with the sea, not the deck.</summary>
public partial class SkyAndSun : Node3D
{
    private ShipController _ship = null!;
    private WorldAnchor _anchor = null!;
    private DirectionalLight3D _sun = null!, _moon = null!;
    private ShaderMaterial _sky = null!;
    private Godot.Environment _env = null!;

    /// <summary>The environment to put in a WorldEnvironment (Main does that: it owns the scene root).</summary>
    public Godot.Environment Environment => _env;

    /// <summary>0 at night, 1 in full day, smooth through twilight. Bridge screens dim with this.</summary>
    public float Daylight { get; private set; } = 1;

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
        AddChild(_sun);
        AddChild(_moon);
    }

    public override void _Process(double delta)
    {
        var pos = _ship.Position;
        var sun = Celestial.SunDirection(pos.Lat, _ship.Clock.Now);
        var moon = Celestial.MoonDirection(pos.Lat, _ship.Clock.Now);
        var sunLocal = GodotSea.ToGodot(sun.East, sun.Up, sun.North).Normalized();
        var moonLocal = GodotSea.ToGodot(moon.East, moon.Up, moon.North).Normalized();
        Aim(_sun, sunLocal);
        Aim(_moon, moonLocal);

        float daylight = Mathf.SmoothStep(-0.12f, 0.12f, (float)sun.Up);
        Daylight = daylight;
        _sun.LightEnergy = Mathf.SmoothStep(-0.02f, 0.15f, (float)sun.Up) * 1.3f;
        _sun.LightColor = new Color(1, Mathf.Lerp(0.6f, 0.96f, daylight), Mathf.Lerp(0.4f, 0.9f, daylight));
        _sun.Visible = sun.Up > -0.05;
        _moon.LightEnergy = 0.16f * (1 - daylight) * Mathf.SmoothStep(-0.05f, 0.1f, (float)moon.Up);
        _env.AmbientLightEnergy = Mathf.Lerp(0.25f, 1f, daylight);
        _env.FogLightColor = new Color(0.62f, 0.7f, 0.78f) * Mathf.Lerp(0.03f, 1f, daylight);

        // Sky shader works in render space; hand it the world's tilt so the horizon matches the sea.
        var worldBasis = _anchor.GlobalTransform.Basis;
        _sky.SetShaderParameter("sea_from_render", worldBasis.Transposed());
        _sky.SetShaderParameter("sun_dir", worldBasis * sunLocal);
        _sky.SetShaderParameter("moon_dir", worldBasis * moonLocal);
        _sky.SetShaderParameter("daylight", daylight);
    }

    private static void Aim(DirectionalLight3D light, Vector3 towardsLight)
    {
        // Directional lights shine along their -Z.
        var up = Mathf.Abs(towardsLight.Y) > 0.99f ? Vector3.Forward : Vector3.Up;
        light.Basis = Basis.LookingAt(-towardsLight, up);
    }
}
