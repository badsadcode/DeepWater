using Godot;

namespace DeepWater.Game;

/// <summary>
/// Raindrops landing around you: each physics tick, a handful of drops are traced down the rain's
/// path (it slants in a headwind) from above the camera, and wherever one strikes something flat (deck,
/// hatch cover, a box top, the bridge wing) a little crown splash is drawn. Anything with a roof
/// over it stays dry, because the roof is what the drop hits.
///
/// The splashes are a pool of MultiMesh instances animated entirely by shaders/rain_splash.gdshader:
/// spawning one just writes its transform and birth time. <see cref="Spawn"/> is also used for
/// boots in puddles.
/// </summary>
public partial class RainSplashView : MultiMeshInstance3D
{
    private const int Pool = 2048;
    private const float Reach = 10;        // m around the camera: further out they're under a pixel
    private const float PerSquareMetre = 14f;  // splashes drawn per m² per second in a downpour (a token few of the real thousands)

    private ShipController _ship = null!;
    private SkyAndSun _sky = null!;
    private PlayerController _player = null!;
    private ShaderMaterial _material = null!;
    private int _next;
    private float _now, _owed;
    // Compatibility packs MultiMesh custom data into half floats, so the clock wraps every
    // ClockWrap seconds (precision ~8 ms) and spent splashes are zeroed, not left to wrap round.
    private const float ClockWrap = 16, Life = 0.26f;
    private readonly float[] _born = new float[Pool];
    private readonly bool[] _alive = new bool[Pool];
    private PhysicsRayQueryParameters3D _query = null!; // one, reused: no garbage per drop

    public void Bind(ShipController ship, SkyAndSun sky, PlayerController player)
    {
        _ship = ship;
        _sky = sky;
        _player = player;
    }

    public override void _Ready()
    {
        Name = "RainSplashes";
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/rain_splash.gdshader") };
        Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = new QuadMesh { Size = Vector2.One, CenterOffset = new Vector3(0, 0.5f, 0), Material = _material },
            InstanceCount = Pool,
        };
        for (int i = 0; i < Pool; i++)
        {
            Multimesh.SetInstanceTransform(i, new Transform3D(Basis.Identity, Vector3.Zero));
            Multimesh.SetInstanceCustomData(i, new Color(0, 0, 0, 0)); // z = 0: not drawn
        }
        _query = new PhysicsRayQueryParameters3D { Exclude = new Godot.Collections.Array<Rid> { _player.GetRid() } };
        CastShadow = ShadowCastingSetting.Off;
        CustomAabb = new Aabb(new Vector3(-30, -5, -160), new Vector3(60, 50, 320)); // the whole ship
    }

    /// <summary>A splash at a ship-local point; size 1 is a raindrop's (a third of a metre across, crown and all).</summary>
    public void Spawn(Vector3 at, float size = 1)
    {
        float s = 0.32f * size * (float)GD.RandRange(0.75, 1.25);
        Multimesh.SetInstanceTransform(_next, new Transform3D(Basis.FromScale(new Vector3(s, s * 0.8f, 1)), at));
        Multimesh.SetInstanceCustomData(_next, new Color(_now % ClockWrap, GD.Randf() * 10, Mathf.Max(size, 0.5f), 0));
        _born[_next] = _now;
        _alive[_next] = true;
        _next = (_next + 1) % Pool;
    }

    public override void _Process(double delta)
    {
        _now += (float)delta;
        for (int i = 0; i < Pool; i++)
            if (_alive[i] && _now - _born[i] > Life + 0.1f)
            {
                _alive[i] = false;
                Multimesh.SetInstanceCustomData(i, new Color(0, 0, 0, 0));
            }
        _material.SetShaderParameter("now", _now % ClockWrap);
        _material.SetShaderParameter("wrap", ClockWrap);
        _material.SetShaderParameter("life", Life);
        float light = Mathf.Max(0.12f, _sky.Brightness);
        _material.SetShaderParameter("tint", new Color(0.75f * light + 0.05f, 0.79f * light + 0.05f, 0.83f * light + 0.05f, 0.8f));
    }

    public override void _PhysicsProcess(double delta)
    {
        float rain = (float)_ship.WeatherNow.Rain;
        if (rain < 0.03f) { _owed = 0; return; }
        var camera = GetViewport().GetCamera3D();
        if (camera is null) return;

        _owed += rain * PerSquareMetre * Mathf.Pi * Reach * Reach * (float)delta;
        int count = Mathf.Min((int)_owed, 120);
        _owed -= (int)_owed;

        var fall = RainView.DropVelocity(_ship).Normalized();
        var space = GetWorld3D().DirectSpaceState;
        var centre = camera.GlobalPosition;
        for (int i = 0; i < count; i++)
        {
            // Uniform over a disc around the camera, traced along the drop's path from well above.
            float r = Reach * Mathf.Sqrt(GD.Randf()), a = GD.Randf() * Mathf.Tau;
            var target = centre + new Vector3(r * Mathf.Cos(a), 0, r * Mathf.Sin(a));
            _query.From = target - fall * 25;
            _query.To = target + fall * 25;
            // Dispose the result now: thousands a minute left to the finalizer upset Godot's shutdown.
            using var hit = space.IntersectRay(_query);
            if (hit.Count == 0) continue;
            var normal = (Vector3)hit["normal"];
            if (normal.Y < 0.6f) continue; // walls and box sides: the drop runs down them
            Spawn((Vector3)hit["position"] + new Vector3(0, 0.01f, 0));
        }
    }
}
