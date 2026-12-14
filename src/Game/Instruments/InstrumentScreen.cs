using Godot;

namespace DeepWater.Game.Instruments;

/// <summary>
/// A physical display on the bridge console: a glossy quad showing an <see cref="InstrumentDisplay"/>
/// rendered into its own low-resolution SubViewport. Interact (E) to lean in and read it.
/// </summary>
public partial class InstrumentScreen : Node3D, IInteractable
{
    public InstrumentDisplay Display { get; }
    public Vector2 PhysicalSize { get; }

    private SubViewport _viewport = null!;
    private StandardMaterial3D _glass = null!;

    public InstrumentScreen(InstrumentDisplay display, Vector2 physicalSize)
    {
        Display = display;
        PhysicalSize = physicalSize;
        Name = display.Title.Replace(" ", "");
    }

    public Vector3 InteractPosition => GlobalPosition;
    public float InteractRange => 2.4f;
    public string Prompt => $"E  Look at the {Display.Title.ToLowerInvariant()}";

    /// <summary>Emission strength; dimmed at night like real bridge equipment.</summary>
    public float Brightness
    {
        set => _glass.EmissionEnergyMultiplier = value;
    }

    /// <summary>Where the camera goes when the player leans in: centred, square on, the screen filling the view.</summary>
    public Transform3D ViewPose => GlobalTransform * new Transform3D(Basis.Identity, new Vector3(0, 0, PhysicalSize.Y * 0.95f));

    public override void _Ready()
    {
        _viewport = new SubViewport
        {
            Name = "Picture",
            Size = new Vector2I(InstrumentDisplay.Width, InstrumentDisplay.Height),
            Disable3D = true,
            TransparentBg = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            CanvasItemDefaultTextureFilter = Viewport.DefaultCanvasItemTextureFilter.Nearest,
        };
        AddChild(_viewport);
        _viewport.AddChild(Display);

        _glass = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.01f, 0.01f, 0.012f),
            Roughness = 0.12f,               // glossy glass: the sky and the windows reflect in it…
            SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled, // …but no hot-spot glare from the bridge lamps,
            MetallicSpecular = 0.15f,        // and anti-glare coating: a bright overcast sky mustn't grey out the picture
            EmissionEnabled = true,
            EmissionTexture = _viewport.GetTexture(),
            Emission = Colors.White,
            EmissionOperator = BaseMaterial3D.EmissionOperatorEnum.Multiply, // the default (Add) would wash white over the picture
            EmissionEnergyMultiplier = 1,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
        };
        AddChild(new MeshInstance3D { Name = "Glass", Mesh = new QuadMesh { Size = PhysicalSize }, MaterialOverride = _glass });
        AddChild(new MeshInstance3D
        {
            Name = "Bezel",
            Mesh = new BoxMesh { Size = new Vector3(PhysicalSize.X + 0.05f, PhysicalSize.Y + 0.05f, 0.04f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.08f, 0.08f, 0.09f), Roughness = 0.6f },
            Position = new Vector3(0, 0, -0.021f),
        });
        Interactables.Add(this);
    }

    public override void _ExitTree() => Interactables.Remove(this);

    public void Interact(PlayerController player) => player.Examine(this);
}
