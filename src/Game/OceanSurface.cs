using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// The visible sea: a detailed patch centred under the ship plus a flat far plane out to the horizon,
/// both driven by <see cref="ShipController.Waves"/>.
/// </summary>
public partial class OceanSurface : Node3D
{
    private const float PatchSize = 4000, FarSize = 80000;

    private ShipController _ship = null!;
    private ShaderMaterial _near = null!, _far = null!;
    private readonly Vector4[] _waves = new Vector4[WaveField.MaxWaves];
    private readonly Vector4[] _extra = new Vector4[WaveField.MaxWaves];

    public void Bind(ShipController ship) => _ship = ship;

    public override void _Ready()
    {
        Name = "Ocean";
        var shader = GD.Load<Shader>("res://shaders/ocean.gdshader");
        _near = new ShaderMaterial { Shader = shader };
        _far = new ShaderMaterial { Shader = shader };
        _far.SetShaderParameter("hole_radius", PatchSize / 2 - 150);

        AddChild(new MeshInstance3D
        {
            Name = "Near",
            Mesh = new PlaneMesh { Size = new Vector2(PatchSize, PatchSize), SubdivideWidth = 399, SubdivideDepth = 399 },
            MaterialOverride = _near,
            // Waves move the vertices: don't let a too-tight AABB cull the sea.
            ExtraCullMargin = 50,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        AddChild(new MeshInstance3D
        {
            Name = "Far",
            Mesh = new PlaneMesh { Size = new Vector2(FarSize, FarSize) },
            MaterialOverride = _far,
            Position = new Vector3(0, -1.5f, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    public override void _Process(double delta)
    {
        var sea = _ship.Waves;
        var s = _ship.State;
        double t = _ship.Clock.Seconds;
        int n = sea.Waves.Count;
        for (int i = 0; i < WaveField.MaxWaves; i++)
        {
            if (i >= n) { _waves[i] = Vector4.Zero; _extra[i] = Vector4.Zero; continue; }
            var w = sea.Waves[i];
            var (de, dn) = SeaFrame.HeadingVector(w.Direction);
            _waves[i] = new Vector4((float)de, (float)dn, (float)w.WaveNumber, (float)w.Amplitude);
            _extra[i] = new Vector4((float)sea.PhaseAt(i, s.East, s.North, t), (float)w.Steepness, 0, 0);
        }
        var weather = _ship.WeatherNow;
        float whitecaps = Mathf.Clamp(((float)weather.WindSpeed - 5.5f) / 12f, 0, 1); // from force 4, all-out by force 8
        var offset = new Vector2((float)(s.East % 4096), (float)(s.North % 4096));
        foreach (var m in new[] { _near, _far })
        {
            m.SetShaderParameter("whitecaps", whitecaps);
            m.SetShaderParameter("rain", (float)weather.Rain);
            m.SetShaderParameter("sea_offset", offset);
        }
        _near.SetShaderParameter("wave_count", n);
        _near.SetShaderParameter("waves", _waves);
        _near.SetShaderParameter("wave_extra", _extra);
    }
}
