using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// The bridge windows' wet side: a straight-line wiper on every front pane (blade on a rail outside
/// the glass), the switch panel on the console (E cycles Auto / Off / Intermittent / Slow / Fast), and
/// the glass shader's inputs: how wet, how much is running, and which strip of each pane the blade
/// has just cleared. The logic lives in <see cref="Wipers"/>; this is blades, panel and uniforms.
/// </summary>
public partial class BridgeWipers : Node3D, IInteractable
{
    // The front glass is one long pane split by mullions every PaneWidth from the port side
    // (see ShipBuilder.BuildBridge). The blade travels between the mullions, short of each by Margin.
    public const float PaneWidth = 2.67f, Margin = 0.16f, BladeLength = 1.75f;
    private static float PaneOrigin => -ShipLayout.HouseHalfWidth;
    private static int Panes => (int)Mathf.Floor(ShipLayout.HouseHalfWidth * 2 / PaneWidth + 0.05f);

    private ShipController _ship = null!;
    private ShaderMaterial _glass = null!;
    private readonly List<MeshInstance3D> _blades = new();
    private StandardMaterial3D _led = null!;
    private readonly float[] _wiped = new float[Wipers.Bins];

    public void Bind(ShipController ship, ShaderMaterial glass)
    {
        _ship = ship;
        _glass = glass;
    }

    // ---- the switch

    private static Vector3 PanelPosition => new(4.6f, ShipLayout.BridgeDeck + 0.93f, ShipLayout.HouseFront + 1.25f);
    public Vector3 InteractPosition => PanelPosition;
    public float InteractRange => 1.8f;
    public string Prompt
    {
        get
        {
            var w = _ship.Wipers;
            string running = w.Mode == WiperMode.Auto ? $" ({Wipers.Describe(w.Running)})" : "";
            return $"E  Wipers: {Wipers.Describe(w.Mode)}{running}";
        }
    }

    public void Interact(PlayerController player)
    {
        var mode = _ship.Wipers.Cycle();
        Notifications.Post(mode == WiperMode.Auto ? "Wipers: auto (they follow the rain and spray)" : $"Wipers: {Wipers.Describe(mode)}");
    }

    public override void _EnterTree() => Interactables.Add(this);

    public override void _ExitTree() => Interactables.Remove(this);

    // ---- build

    public override void _Ready()
    {
        Name = "Wipers";
        float floor = ShipLayout.BridgeDeck, front = ShipLayout.HouseFront;
        float sill = 1.0f, top = floor + ShipLayout.BridgeRoomHeight;
        // Glass outer face is at front + 0.075 (ShipBuilder): blades and rails sit just forward of it.
        var rubber = new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.05f, 0.06f), Roughness = 0.7f };
        var steel = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.57f, 0.6f), Metallic = 0.6f, Roughness = 0.4f };
        var bladeMesh = new BoxMesh { Size = new Vector3(0.05f, BladeLength, 0.04f), Material = rubber };
        var armMesh = new BoxMesh { Size = new Vector3(0.04f, 0.22f, 0.04f), Material = steel };
        float bladeY = floor + sill + (ShipLayout.BridgeRoomHeight - sill) / 2 - 0.05f;

        for (int i = 0; i < Panes; i++)
        {
            float left = PaneOrigin + i * PaneWidth;
            // The rail along the top of the pane, and the carriage + blade that run on it.
            AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(PaneWidth - 0.2f, 0.06f, 0.06f), Material = steel },
                Position = new Vector3(left + PaneWidth / 2, top - 0.12f, front + 0.01f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            var blade = new MeshInstance3D { Mesh = bladeMesh, Position = new Vector3(left + Margin, bladeY, front + 0.035f) };
            blade.AddChild(new MeshInstance3D { Mesh = armMesh, Position = new Vector3(0, BladeLength / 2 + 0.11f, -0.01f) });
            AddChild(blade);
            _blades.Add(blade);
        }

        // The switch: a little grey box on the console, with a lamp that says what it's doing.
        _led = new StandardMaterial3D { AlbedoColor = Colors.Black, EmissionEnabled = true, Emission = Colors.Black };
        var panel = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.3f, 0.06f, 0.18f), Material = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.32f, 0.34f), Roughness = 0.6f } },
            Position = PanelPosition,
        };
        panel.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.04f, 0.02f, 0.04f), Material = _led }, Position = new Vector3(0.09f, 0.035f, 0) });
        panel.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.035f, Height = 0.04f, Material = new StandardMaterial3D { AlbedoColor = new Color(0.08f, 0.08f, 0.09f) } },
            Position = new Vector3(-0.05f, 0.05f, 0),
        });
        AddChild(panel);

        // Fixed geometry the shader needs to find the blade's strip on each pane.
        _glass.SetShaderParameter("pane_origin", PaneOrigin);
        _glass.SetShaderParameter("pane_width", PaneWidth);
        _glass.SetShaderParameter("wipe_margin", Margin);
        // Blade's vertical reach in the pane's own coordinates (the pane mesh is centred on the glass).
        float paneCentre = floor + sill + (ShipLayout.BridgeRoomHeight - sill) / 2;
        _glass.SetShaderParameter("wipe_y", new Vector2(bladeY - paneCentre - BladeLength / 2, bladeY - paneCentre + BladeLength / 2));
    }

    public override void _Process(double delta)
    {
        var w = _ship.Wipers;

        float x = Margin + (PaneWidth - 2 * Margin) * (float)w.Position;
        for (int i = 0; i < _blades.Count; i++)
        {
            var p = _blades[i].Position;
            _blades[i].Position = p with { X = PaneOrigin + i * PaneWidth + x };
        }

        for (int i = 0; i < Wipers.Bins; i++) _wiped[i] = (float)w.Clear[i];
        _glass.SetShaderParameter("wiped", _wiped);
        _glass.SetShaderParameter("blade", (float)w.Position);
        _glass.SetShaderParameter("wetness", (float)Math.Max(_ship.GlassWetness, _ship.WindowSalt));
        _glass.SetShaderParameter("rain", (float)_ship.WindowWater);

        // Lamp: off / amber for intermittent / green when running. Auto shows what it chose.
        var lamp = w.Running switch
        {
            WiperMode.Off => w.Mode == WiperMode.Auto ? new Color(0.05f, 0.15f, 0.4f) : Colors.Black,
            WiperMode.Intermittent => new Color(1, 0.6f, 0.1f),
            _ => new Color(0.2f, 1, 0.3f),
        };
        _led.Emission = lamp;
        _led.EmissionEnergyMultiplier = 1.5f;
    }
}
