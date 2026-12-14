using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Draws <see cref="ShipController.Puddles"/>: one flat quad per puddle site, just over the plating,
/// shaped and rippled by shaders/deck_puddle.gdshader from (fill, where the water has run, seed).
/// Also does the boots: walk through one and it splashes and sploshes.
/// </summary>
public partial class PuddleView : MultiMeshInstance3D
{
    private const float Lift = 0.025f;  // over the deck: enough not to flicker at a distance
    private const float Stride = 0.75f; // m between footfalls
    // What the water lies on (ShipBuilder's "deck" and "house" colours): the puddle is that, darker.
    private static readonly Color MainDeckPlating = new(0.42f, 0.2f, 0.16f), WingFloor = new(0.93f, 0.93f, 0.9f);

    private ShipController _ship = null!;
    private PlayerController _player = null!;
    private RainSplashView _splashes = null!;
    private WeatherAudio _audio = null!;
    private ShaderMaterial _material = null!;
    private float _walked;

    public void Bind(ShipController ship, PlayerController player, RainSplashView splashes, WeatherAudio audio)
    {
        _ship = ship;
        _player = player;
        _splashes = splashes;
        _audio = audio;
    }

    public override void _Ready()
    {
        Name = "Puddles";
        var sites = _ship.Puddles.Sites;
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/deck_puddle.gdshader") };
        Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            UseColors = true,
            Mesh = new PlaneMesh { Size = Vector2.One, Material = _material },
            InstanceCount = sites.Length,
        };
        for (int i = 0; i < sites.Length; i++)
        {
            var s = sites[i];
            float d = (float)s.Radius * 2;
            Multimesh.SetInstanceTransform(i, new Transform3D(Basis.FromScale(new Vector3(d, 1, d)),
                new Vector3((float)s.X, (float)s.Y + Lift, (float)s.Z)));
            Multimesh.SetInstanceColor(i, s.Y > ShipLayout.MainDeck + 1 ? WingFloor : MainDeckPlating);
        }
        CastShadow = ShadowCastingSetting.Off;
    }

    /// <summary>
    /// The puddle's outline, without the ragged edge: centre and radius as fractions of the site radius.
    /// Mirrors the shader, so a boot is "in" it when it looks to be.
    /// </summary>
    public static (Vector2 Centre, float Radius) Shape(double fill, double offsetX, double offsetZ)
    {
        float radius = 0.2f + 0.7f * Mathf.Sqrt((float)Math.Clamp(fill, 0, 1));
        var offset = new Vector2((float)offsetX, (float)offsetZ);
        return (offset * (1 - radius) * 0.95f, radius);
    }

    public override void _Process(double delta)
    {
        var p = _ship.Puddles;
        bool any = false;
        for (int i = 0; i < p.Sites.Length; i++)
        {
            float fill = (float)p.Fill(i);
            any |= fill > 0.01f;
            Multimesh.SetInstanceCustomData(i, new Color(fill, (float)p.OffsetX[i], (float)p.OffsetZ[i], i * 0.37f % 10));
        }
        Visible = any;
        if (!any) return;
        _material.SetShaderParameter("rain", (float)_ship.WeatherNow.Rain);
        _material.SetShaderParameter("wind", Mathf.Clamp((float)_ship.Dynamics.Wind.Speed / 20f, 0, 1));
        Footsteps((float)delta);
    }

    private void Footsteps(float dt)
    {
        var v = _player.Velocity;
        float speed = new Vector2(v.X, v.Z).Length();
        if (!_player.IsOnFloor() || speed < 0.5f) { _walked = Stride * 0.6f; return; } // first step comes soon
        _walked += speed * dt;
        if (_walked < Stride) return;
        _walked = 0;

        var feet = _player.GlobalPosition;
        var p = _ship.Puddles;
        for (int i = 0; i < p.Sites.Length; i++)
        {
            var s = p.Sites[i];
            if (Mathf.Abs(feet.Y - (float)s.Y) > 0.3f) continue;
            var (centre, radius) = Shape(p.Fill(i), p.OffsetX[i], p.OffsetZ[i]);
            var local = new Vector2(feet.X - (float)s.X, feet.Z - (float)s.Z) / (float)s.Radius;
            if (p.Fill(i) < 0.05 || (local - centre).Length() > radius * 0.9f) continue;

            float strength = Mathf.Clamp(speed / PlayerController.SprintSpeed, 0.3f, 1);
            for (int k = 0; k < 4; k++)
                _splashes.Spawn(feet + new Vector3(GD.Randf() - 0.5f, Lift, GD.Randf() - 0.5f) * 0.35f, 1.6f + strength);
            _audio.Splosh(strength);
            return;
        }
    }
}
