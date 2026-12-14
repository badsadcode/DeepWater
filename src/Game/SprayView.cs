using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Spray over the bow: each slam (<see cref="ShipController.SprayBurst"/>) throws a cloud of soft white
/// puffs up off the flare, which then falls back and streams aft on the apparent wind. From the
/// bridge, 250 m away, a big one is a white bloom that hides the forward bays for a moment.
///
/// A few one-shot emitters take turns, so a new slam never cuts off the last one's cloud.
/// Lives in ship space (a child of the ship): the cloud moves with the ship, the wind blows it aft.
/// </summary>
public partial class SprayView : Node3D
{
    private const int Emitters = 4;
    private const int PuffsPerBurst = 420;

    private ShipController _ship = null!;
    private SkyAndSun _sky = null!;
    private readonly List<(GpuParticles3D Particles, ParticleProcessMaterial Process)> _pool = new();
    private int _next;
    private StandardMaterial3D _puff = null!;

    public void Bind(ShipController ship, SkyAndSun sky)
    {
        _ship = ship;
        _sky = sky;
        ship.SprayBurst += Burst;
        ship.GreenSea += OnGreenSea;
    }

    public override void _ExitTree()
    {
        _ship.SprayBurst -= Burst;
        _ship.GreenSea -= OnGreenSea;
    }

    /// <summary>A sea coming over the bulwark throws everything it has into the air too.</summary>
    private void OnGreenSea(double rate) => Burst(1);

    public override void _Ready()
    {
        Name = "BowSpray";
        // Where the flare meets the sea, just abaft the stem, a little below the deck edge.
        float z = -ShipLayout.HalfLength + 14;
        Position = new Vector3(0, ShipLayout.MainDeck - 3, z);
        float halfWidth = ShipLayout.HalfWidthAt(z);

        _puff = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            BillboardKeepScale = true, // without it every puff is the quad's 1 m, whatever the particle scale says
            VertexColorUseAsAlbedo = true,
            AlbedoTexture = SoftDisc(),
            DisableReceiveShadows = true,
        };

        var ramp = new Gradient();
        ramp.SetColor(0, new Color(1, 1, 1, 0));
        ramp.SetColor(1, new Color(1, 1, 1, 0));
        ramp.AddPoint(0.04f, new Color(1, 1, 1, 0.75f));
        ramp.AddPoint(0.45f, new Color(1, 1, 1, 0.4f));
        var grow = new Curve { MaxValue = 2 }; // curves clamp to 0..1 unless told otherwise
        grow.AddPoint(new Vector2(0, 0.35f));
        grow.AddPoint(new Vector2(0.3f, 1));
        grow.AddPoint(new Vector2(1, 1.6f)); // the cloud spreads as it thins

        for (int i = 0; i < Emitters; i++)
        {
            var process = new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
                EmissionBoxExtents = new Vector3(halfWidth * 0.9f, 1.5f, 10),
                Direction = Vector3.Up,
                Spread = 38,
                ScaleMin = 4f,
                ScaleMax = 9f,
                ScaleCurve = new CurveTexture { Curve = grow },
                ColorRamp = new GradientTexture1D { Gradient = ramp },
                AngleMin = 0,
                AngleMax = 360,
            };
            var particles = new GpuParticles3D
            {
                Name = $"Burst{i}",
                Amount = PuffsPerBurst,
                OneShot = true,
                Emitting = false,
                Explosiveness = 0.8f,
                Randomness = 0.3f,
                LocalCoords = false,
                ProcessMaterial = process,
                DrawPass1 = new QuadMesh { Size = Vector2.One, Material = _puff },
                // Generous: the cloud can drift 100 m aft and 40 m up before it fades.
                VisibilityAabb = new Aabb(new Vector3(-70, -20, -40), new Vector3(140, 80, 200)),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(particles);
            _pool.Add((particles, process));
        }
    }

    private void Burst(double strength)
    {
        var (particles, process) = _pool[_next];
        _next = (_next + 1) % _pool.Count;
        float s = (float)strength;

        // Thrown up off the flare, then: gravity (sea-frame down, seen from the tilted ship) and the
        // apparent wind, which drags the droplets aft. Drag as a constant pull is crude but reads right.
        var toShip = _ship.Pose.Basis.Inverse();
        var (ae, an) = _ship.Dynamics.Wind.ApparentOver(_ship.State);
        var wind = toShip * GodotSea.ToGodot(ae, 0, an);
        process.Gravity = toShip * new Vector3(0, -9.8f, 0) + wind * 0.4f;
        process.InitialVelocityMin = 5 + 8 * s;
        process.InitialVelocityMax = 9 + 12 * s;
        particles.Lifetime = 2.5 + 2.5 * s;
        particles.AmountRatio = 0.25f + 0.75f * s;
        particles.Restart();
        particles.Emitting = true; // one-shot emitters need telling, restart or not
    }

    public override void _Process(double delta)
    {
        // White by day (brighter than an overcast sky: it's lit from above and scatters it all),
        // a grey ghost at night (the deck lights catch a little of it).
        float light = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0.02f, _sky.Brightness)) * 1.15f, 0.14f, 1);
        _puff.AlbedoColor = new Color(0.93f * light + 0.05f, 0.95f * light + 0.05f, 0.97f * light + 0.03f);
    }

    /// <summary>A soft white disc fading to nothing at the edge: one puff of spray.</summary>
    private static Texture2D SoftDisc()
    {
        var g = new Gradient();
        g.SetColor(0, new Color(1, 1, 1, 1));
        g.SetColor(1, new Color(1, 1, 1, 0));
        g.AddPoint(0.4f, new Color(1, 1, 1, 0.7f));
        return new GradientTexture2D
        {
            Gradient = g,
            Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.5f),
            FillTo = new Vector2(0.5f, 0),
            Width = 32,
            Height = 32,
        };
    }
}
