using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Deck cargo in heavy weather, as you see it: stacks whose lashings are working rack with the roll,
/// and boxes that go over the side tumble off the stack, hit the sea and float away astern, low in
/// the water, until they sink. Lives under the <see cref="WorldAnchor"/>, so lost boxes stay where the
/// sea put them while the ship steams on.
/// </summary>
public partial class LostContainersView : Node3D
{
    private const float Gravity = 9.81f;
    private const double MaxDistance = 4000;   // m: beyond that they're a radar echo, not a model

    private sealed class Drifter
    {
        public required MeshInstance3D Node;
        public double East, North, Up;
        public Vector3 Velocity;               // m/s: east, up, north
        public Vector3 Spin;                   // rad/s, anchor-local axes
        public Basis Attitude;
        public double Delay;                   // s before it starts to fall (the top box goes first)
        public bool Afloat;
        public double Draft;                   // m below the surface: heavy boxes float awash
        public double SinkAfter;               // s afloat before the doors give and it floods
        public double Age;
    }

    private sealed class Splash
    {
        public required MeshInstance3D Node;
        public double East, North, Age;
    }

    private ShipController _ship = null!;
    private ShipBuilder _model = null!;
    private WorldAnchor _anchor = null!;
    private readonly List<Drifter> _drifters = new();
    private readonly List<Splash> _splashes = new();
    private readonly RandomNumberGenerator _rng = new();
    private StandardMaterial3D _splashMat = null!;
    private double _lastSeconds = double.NaN;

    public void Bind(ShipController ship, ShipBuilder model)
    {
        _ship = ship;
        _model = model;
        ship.ContainersLost += Spawn;
    }

    public int Afloat => _drifters.Count;

    public override void _Ready()
    {
        Name = "LostContainers";
        _anchor = GetParent<WorldAnchor>();
        _rng.Seed = 1957;
        _splashMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(0.92f, 0.95f, 0.97f, 0.8f),
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
    }

    /// <summary>The stack's boxes leave their slots: from where they stood, outboard, with the ship's way on them.</summary>
    private void Spawn(IReadOnlyList<(Slot Slot, Box Box)> lost)
    {
        var pose = _ship.Pose;
        var s = _ship.State;
        var (fe, fn) = SeaFrame.HeadingVector(s.Heading);
        int i = 0;
        foreach (var (slot, box) in lost)
        {
            float x = ShipLayout.RowCentreX(slot.Row), z = ShipLayout.BayCentreZ(slot.Bay);
            float y = ShipLayout.HatchTop + (slot.Tier - _ship.Cargo.HoldTiers + 0.5f) * ShipLayout.TierHeight;
            var local = pose * new Vector3(x, y, z); // anchor-local: the sea frame, centred on the ship
            float side = x == 0 ? (_rng.Randf() < 0.5f ? -1 : 1) : Mathf.Sign(x);
            // Fast enough outboard to clear the side in the ~2 s it takes to fall, as a toppling stack does.
            float clear = ShipLayout.HalfWidthAt(z) - Mathf.Abs(x) + 4;
            var outboard = pose.Basis * new Vector3(side, 0, 0);
            var kick = outboard * (clear / 2.0f + _rng.Randf()) + new Vector3(0, 1.5f + _rng.Randf(), 0);

            var mesh = new MeshInstance3D
            {
                Name = box.Id,
                Mesh = new BoxMesh { Size = new Vector3(ShipLayout.BoxWidth - 0.04f, ShipLayout.TierHeight - 0.03f, ShipLayout.BoxLength) },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = ShipBuilder.BoxColour(box), Roughness = 0.75f, Metallic = 0.2f },
            };
            AddChild(mesh);
            _drifters.Add(new Drifter
            {
                Node = mesh,
                East = local.X + s.East,
                North = -local.Z + s.North,
                Up = local.Y,
                Velocity = new Vector3((float)(fe * s.Surge) + kick.X, kick.Y, (float)(fn * s.Surge) - kick.Z),
                Spin = pose.Basis * new Vector3(0, _rng.RandfRange(-0.3f, 0.3f), -side * _rng.RandfRange(0.8f, 1.4f)),
                Attitude = pose.Basis,
                Delay = i++ * 0.25,
                Draft = Mathf.Clamp((float)box.WeightTonnes / 30f * 2.2f, 0.6f, 2.5f),
                SinkAfter = _rng.RandfRange(600, 2400),
            });
            Place(_drifters[^1]);
        }
    }

    public override void _Process(double delta)
    {
        double now = _ship.Clock.Seconds;
        double dt = double.IsNaN(_lastSeconds) ? 0 : now - _lastSeconds;
        _lastSeconds = now;
        LeanWorkingStacks();
        if (dt <= 0) return;

        var (windE, windN) = SeaFrame.HeadingVector(_ship.WeatherNow.WindFrom + Math.PI);
        var drift = new Vector3((float)(windE * _ship.WeatherNow.WindSpeed * 0.03), 0, (float)(windN * _ship.WeatherNow.WindSpeed * 0.03));

        for (int i = _drifters.Count - 1; i >= 0; i--)
        {
            var d = _drifters[i];
            if (d.Delay > 0) { d.Delay -= dt; Place(d); continue; }
            if (!d.Afloat) Fall(d, dt, now);
            else Float(d, dt, now, drift);

            double far = Math.Sqrt(Sq(d.East - _ship.State.East) + Sq(d.North - _ship.State.North));
            if (far > MaxDistance || d.Draft > 4.5)
            {
                d.Node.QueueFree();
                _drifters.RemoveAt(i);
                continue;
            }
            Place(d);
        }

        for (int i = _splashes.Count - 1; i >= 0; i--)
        {
            var sp = _splashes[i];
            sp.Age += dt;
            if (sp.Age > 2.5) { sp.Node.QueueFree(); _splashes.RemoveAt(i); continue; }
            float t = (float)sp.Age;
            sp.Node.Position = _anchor.SeaToLocal(sp.East, _ship.Waves.HeightAt(sp.East, sp.North, now), sp.North);
            sp.Node.Scale = new Vector3(4 + 9 * t, 9 * t * Mathf.Exp(-t * 1.4f) + 0.3f, 4 + 9 * t);
            sp.Node.Transparency = Mathf.Clamp(t / 2.5f, 0, 1);
        }
    }

    private void Fall(Drifter d, double dt, double now)
    {
        // Under heavy time compression a fall is a blur: drop straight into the sea.
        int steps = dt > 0.5 ? 0 : Math.Max(1, (int)Math.Ceiling(dt / 0.02));
        float h = steps == 0 ? 0 : (float)(dt / steps);
        for (int k = 0; k < steps; k++)
        {
            d.Velocity.Y -= Gravity * h;
            d.East += d.Velocity.X * h;
            d.Up += d.Velocity.Y * h;
            d.North += d.Velocity.Z * h;
            if (d.Spin.LengthSquared() > 0) d.Attitude = new Basis(d.Spin.Normalized(), d.Spin.Length() * h) * d.Attitude;
            if (d.Up < _ship.Waves.HeightAt(d.East, d.North, now)) break;
        }
        double sea = _ship.Waves.HeightAt(d.East, d.North, now);
        if (steps > 0 && d.Up > sea) return;
        d.Afloat = true;
        d.Up = sea - d.Draft;
        d.Velocity *= 0.25f; // the sea stops a falling box dead, near enough
        AddSplash(d.East, d.North);
    }

    private void Float(Drifter d, double dt, double now, Vector3 drift)
    {
        d.Age += dt;
        if (d.Age > d.SinkAfter) d.Draft += dt * 0.004; // flooding slowly: it takes a while for a box to go

        // Way comes off over a few seconds; then it goes where the wind and sea push it.
        float k = (float)Math.Exp(-dt / 6);
        d.Velocity = drift + (d.Velocity - drift) * k;
        d.Velocity.Y = 0;
        d.East += d.Velocity.X * dt;
        d.North += d.Velocity.Z * dt;

        double sea = _ship.Waves.HeightAt(d.East, d.North, now);
        double target = sea - d.Draft;
        d.Up += (target - d.Up) * Math.Min(1, dt * 1.5);

        // Lie flat, keep its heading, tilt with the wave slope across its length and beam.
        var fwd = d.Attitude.Z;
        fwd.Y = 0;
        if (fwd.LengthSquared() < 1e-4) fwd = Vector3.Back;
        fwd = fwd.Normalized();
        var right = Vector3.Up.Cross(fwd).Normalized();
        double slopeAlong = Slope(d, fwd, now), slopeAcross = Slope(d, right, now);
        var flat = new Basis(right, Vector3.Up, fwd)
            .Rotated(right, (float)-Math.Atan(slopeAlong))
            .Rotated(fwd, (float)Math.Atan(slopeAcross));
        float settle = (float)Math.Min(1, dt * 0.8);
        d.Attitude = new Basis(d.Attitude.GetRotationQuaternion().Slerp(flat.GetRotationQuaternion(), settle));
    }

    private double Slope(Drifter d, Vector3 axis, double now)
    {
        const double half = 5;
        // Anchor-local axis → sea frame: x is east, -z is north.
        double e = axis.X * half, n = -axis.Z * half;
        return (_ship.Waves.HeightAt(d.East + e, d.North + n, now) - _ship.Waves.HeightAt(d.East - e, d.North - n, now)) / (2 * half);
    }

    private void Place(Drifter d)
    {
        d.Node.Position = _anchor.SeaToLocal(d.East, d.Up, d.North);
        d.Node.Basis = d.Attitude;
    }

    private void AddSplash(double east, double north)
    {
        var node = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.5f, Height = 1, RadialSegments = 12, Rings = 6 }, MaterialOverride = _splashMat };
        AddChild(node);
        _splashes.Add(new Splash { Node = node, East = east, North = north });
    }

    /// <summary>Stacks whose lashings are working lean and rack with the roll: the bosun's early warning, made visible.</summary>
    private void LeanWorkingStacks()
    {
        float roll = (float)_ship.Attitude.Roll;
        foreach (var s in _ship.Foredeck.Lashings.Stacks)
        {
            if (s.State != LashingState.Working) continue;
            float loose = (float)((s.Wear - Lashings.WorkingAt) / (1 - Lashings.WorkingAt));
            float side = s.Row < ShipLayout.Rows / 2 ? -1 : 1;
            _model.LeanStack(s.Bay, s.Row, (0.5f + loose) * (-0.035f * side - 0.5f * roll));
        }
    }

    private static double Sq(double x) => x * x;
}
