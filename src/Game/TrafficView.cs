using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Other ships, drawn as greyboxes riding the swell. They live under the <see cref="WorldAnchor"/>,
/// so they're placed in the sea frame relative to our ship. Nav lights are emissive blobs that grow
/// with distance, so a ship ten miles off at night is still a speck of light rather than nothing.
/// </summary>
public partial class TrafficView : Node3D
{
    private ShipController _ship = null!;
    private WorldAnchor _anchor = null!;
    private readonly Dictionary<uint, (Node3D Root, List<MeshInstance3D> Lights)> _views = new();
    private readonly Dictionary<string, StandardMaterial3D> _mats = new();

    public void Bind(ShipController ship) => _ship = ship;

    public override void _Ready()
    {
        Name = "Traffic";
        _anchor = GetParent<WorldAnchor>();
    }

    public override void _Process(double delta)
    {
        var alive = new HashSet<uint>();
        double t = _ship.Clock.Seconds;
        var eye = GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero;
        foreach (var v in _ship.Traffic.Vessels)
        {
            alive.Add(v.Mmsi);
            if (!_views.TryGetValue(v.Mmsi, out var view)) _views[v.Mmsi] = view = Build(v);
            double heave = _ship.Waves.HeightAt(v.East, v.North, t) * 0.6; // big hulls average out the waves
            view.Root.Position = _anchor.SeaToLocal(v.East, heave, v.North);
            view.Root.Rotation = new Vector3(0, (float)-v.Course, 0);
            float scale = Mathf.Max(1, view.Root.GlobalPosition.DistanceTo(eye) * 0.0012f);
            foreach (var light in view.Lights) light.Scale = Vector3.One * scale;
        }
        foreach (var gone in _views.Keys.Where(k => !alive.Contains(k)).ToList())
        {
            _views[gone].Root.QueueFree();
            _views.Remove(gone);
        }
    }

    private (Node3D, List<MeshInstance3D>) Build(Vessel v)
    {
        var root = new Node3D { Name = $"{v.Name} ({v.Mmsi})" };
        AddChild(root);
        float length = (float)v.Length, beam = length / 6.8f, freeboard = Mathf.Clamp(length / 22f, 1.2f, 12f);
        var (hullColour, deckColour) = v.Type switch
        {
            VesselType.Tanker => (new Color(0.45f, 0.12f, 0.1f), new Color(0.3f, 0.35f, 0.3f)),
            VesselType.Bulker => (new Color(0.2f, 0.2f, 0.22f), new Color(0.55f, 0.35f, 0.15f)),
            VesselType.RoRo => (new Color(0.85f, 0.85f, 0.82f), new Color(0.8f, 0.8f, 0.78f)),
            VesselType.Fishing => (new Color(0.15f, 0.3f, 0.5f), new Color(0.8f, 0.4f, 0.1f)),
            VesselType.Yacht => (new Color(0.95f, 0.95f, 0.95f), new Color(0.6f, 0.45f, 0.3f)),
            _ => (new Color(0.12f, 0.22f, 0.3f), new Color(0.7f, 0.3f, 0.15f)),
        };
        // Hull (bow is -Z, like ours) with a narrower bow block for a hint of shape.
        Box(root, new Vector3(0, freeboard / 2 - 1, length * 0.06f), new Vector3(beam, freeboard + 2, length * 0.88f), Mat("hull" + v.Type, hullColour));
        Box(root, new Vector3(0, freeboard / 2 - 1, -length * 0.42f), new Vector3(beam * 0.55f, freeboard + 2, length * 0.12f), Mat("hull" + v.Type, hullColour));
        // Deck cargo / tanks, and the house aft (fishing boats and yachts: forward-ish and small).
        float deckH = v.Type switch { VesselType.Container => freeboard * 1.3f, VesselType.RoRo => freeboard * 1.6f, _ => freeboard * 0.25f };
        Box(root, new Vector3(0, freeboard + deckH / 2, -length * 0.05f), new Vector3(beam * 0.92f, deckH, length * 0.62f), Mat("deck" + v.Type, deckColour));
        float houseH = Mathf.Clamp(length / 10f, 2.5f, 30f);
        float houseZ = v.Type is VesselType.Fishing or VesselType.Yacht ? -length * 0.05f : length * 0.36f;
        Box(root, new Vector3(0, freeboard + houseH / 2, houseZ), new Vector3(beam * 0.8f, houseH, length * 0.08f + 2), Mat("house", new Color(0.92f, 0.92f, 0.88f)));

        // Navigation lights (COLREGS-ish): masthead white, red port, green starboard, white stern.
        float lightTop = freeboard + houseH + 2;
        var lights = new List<MeshInstance3D>
        {
            Light(root, new Vector3(0, lightTop, houseZ - 2), new Color(1, 0.95f, 0.85f)),
            Light(root, new Vector3(-beam / 2, freeboard + houseH * 0.7f, houseZ), new Color(1, 0.08f, 0.05f)),
            Light(root, new Vector3(beam / 2, freeboard + houseH * 0.7f, houseZ), new Color(0.1f, 1, 0.25f)),
            Light(root, new Vector3(0, freeboard + 1, length * 0.5f), new Color(1, 0.95f, 0.85f)),
        };
        if (length > 50) lights.Add(Light(root, new Vector3(0, lightTop * 0.8f, -length * 0.3f), new Color(1, 0.95f, 0.85f))); // forward masthead
        return (root, lights);
    }

    private static void Box(Node3D parent, Vector3 centre, Vector3 size, Material mat) =>
        parent.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = centre });

    private MeshInstance3D Light(Node3D parent, Vector3 at, Color colour)
    {
        var mesh = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.4f, Height = 0.8f, RadialSegments = 6, Rings = 3 },
            MaterialOverride = Mat("light" + colour.ToHtml(), colour, emission: true),
            Position = at,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(mesh);
        return mesh;
    }

    private StandardMaterial3D Mat(string key, Color colour, bool emission = false)
    {
        if (_mats.TryGetValue(key, out var m)) return m;
        m = new StandardMaterial3D { AlbedoColor = colour, Roughness = 0.7f };
        if (emission)
        {
            m.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            m.AlbedoColor = colour * 3;
        }
        else ProceduralTextures.Apply(m, ProceduralTextures.Kind.Grime, 12);
        _mats[key] = m;
        return m;
    }
}
