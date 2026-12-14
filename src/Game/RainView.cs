using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Rain around the camera: a box of falling streaks that follows the player. The drops fall in the
/// sea frame (vertical while the ship rolls), blow downwind, and are seen in the ship's frame, so at
/// 20 knots into a headwind they come at you almost horizontally. Not drawn inside shelters.
/// </summary>
public partial class RainView : Node3D
{
    private const float Lifetime = 1.6f, FallSpeed = 9f;

    private ShipController _ship = null!;
    private SkyAndSun _sky = null!;
    private GpuParticles3D _particles = null!;
    private ParticleProcessMaterial _process = null!;
    private ShaderMaterial _drop = null!;

    public void Bind(ShipController ship, SkyAndSun sky)
    {
        _ship = ship;
        _sky = sky;
    }

    public override void _Ready()
    {
        Name = "Rain";
        _process = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
            EmissionBoxExtents = new Vector3(24, 7, 24),
            Gravity = Vector3.Zero,
            Spread = 2,
            ParticleFlagAlignY = true,
        };
        _drop = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/rain_drop.gdshader") };
        // The shader holds up to 4 shelters; pad the arrays to that size.
        var mins = new Vector3[4];
        var maxs = new Vector3[4];
        for (int i = 0; i < ShipLayout.Shelters.Length; i++)
        {
            mins[i] = ShipLayout.Shelters[i].Position;
            maxs[i] = ShipLayout.Shelters[i].End;
        }
        _drop.SetShaderParameter("shelter_min", mins);
        _drop.SetShaderParameter("shelter_max", maxs);
        _drop.SetShaderParameter("shelter_count", ShipLayout.Shelters.Length);

        _particles = new GpuParticles3D
        {
            Name = "Drops",
            Amount = 14000,
            Lifetime = Lifetime,
            Preprocess = Lifetime,
            LocalCoords = false,
            ProcessMaterial = _process,
            DrawPass1 = new QuadMesh { Size = Vector2.One, Material = _drop },
            VisibilityAabb = new Aabb(new Vector3(-60, -60, -60), new Vector3(120, 120, 120)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Emitting = false,
        };
        AddChild(_particles);
    }

    /// <summary>
    /// A raindrop's velocity relative to the ship, in ship-local coordinates: wind (with gusts) + fall
    /// - our own speed, in the sea frame, then undo the ship's attitude (the scene root is the ship).
    /// </summary>
    public static Vector3 DropVelocity(ShipController ship)
    {
        var s = ship.State;
        var wind = ship.Dynamics.Wind;
        var (we, wn) = SeaFrame.HeadingVector(wind.From + Math.PI);
        var (se, sn) = SeaFrame.HeadingVector(s.CourseOverGround);
        double ve = we * wind.Speed * 0.85 - se * s.SpeedOverGround;
        double vn = wn * wind.Speed * 0.85 - sn * s.SpeedOverGround;
        return ship.Pose.Basis.Inverse() * GodotSea.ToGodot(ve, -FallSpeed, vn);
    }

    public override void _Process(double delta)
    {
        var w = _ship.WeatherNow;
        float rain = (float)w.Rain;
        _particles.Emitting = rain > 0.03f;
        _particles.AmountRatio = Mathf.Clamp(Mathf.Pow(rain, 0.8f), 0, 1);
        if (!_particles.Emitting && _particles.AmountRatio <= 0) return;

        var v = DropVelocity(_ship);

        _process.Direction = v.Normalized();
        _process.InitialVelocityMin = v.Length() * 0.9f;
        _process.InitialVelocityMax = v.Length() * 1.1f;

        // Centre the emitter upstream, so mid-life drops are all around the camera.
        var camera = GetViewport().GetCamera3D();
        if (camera is not null) GlobalPosition = camera.GlobalPosition - v * Lifetime * 0.5f;

        // Drops are lit by whatever light there is: bright grey by day, faint at night.
        // At night the drops still catch the deck and bridge lights: keep them faintly visible.
        float light = Mathf.Max(0.16f, _sky.Brightness);
        _drop.SetShaderParameter("tint", new Color(0.72f * light + 0.04f, 0.76f * light + 0.045f, 0.8f * light + 0.05f, 0.12f + 0.16f * rain));
        _drop.SetShaderParameter("streak_length", Mathf.Clamp(v.Length() * 0.045f, 0.35f, 1.4f)); // faster = longer streak
    }
}
