using Godot;

namespace DeepWater.Game;

/// <summary>
/// "Modernized PS1": the whole 3D world renders into a low-resolution SubViewport (modern lighting,
/// PBR, shadows, the lot), which is then dithered to 15-bit colour and scaled up with nearest filtering.
/// Low res hides greybox sins and gives the sea a grainy, late-night-TV feel.
/// F7 cycles the modes. Resolutions are target heights; the window keeps its aspect.
/// </summary>
public partial class RetroView : SubViewportContainer
{
    public enum Mode { Off, Crisp, Ps1, Chunky }

    private static readonly (string Label, int Lines, bool Dither)[] Modes =
    {
        ("Off: native resolution", 0, false),
        ("Crisp: 540 lines", 540, false),
        ("PS1: 360 lines, 15-bit dither", 360, true),
        ("Chunky: 240 lines, 15-bit dither", 240, true),
    };

    /// <summary>The 3D scene root. Everything that renders in 3D goes under here.</summary>
    public Node3D Scene { get; } = new() { Name = "Scene" };

    public SubViewport Viewport { get; } = new() { Name = "World" };

    private Mode _mode = Mode.Ps1;
    private ShaderMaterial _shader = null!;

    public Mode Current
    {
        get => _mode;
        set
        {
            _mode = value;
            Apply();
        }
    }

    public string Label => Modes[(int)_mode].Label;

    public override void _Ready()
    {
        Name = "RetroView";
        Stretch = true;
        MouseFilter = MouseFilterEnum.Ignore;
        TextureFilter = TextureFilterEnum.Nearest;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _shader = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/retro_dither.gdshader") };
        Material = _shader;

        Viewport.AudioListenerEnable3D = true;
        Viewport.HandleInputLocally = false;
        Viewport.PhysicsObjectPicking = false;
        AddChild(Viewport);
        Viewport.AddChild(Scene);

        GetTree().Root.SizeChanged += Apply;
        Apply();
    }

    public void Cycle()
    {
        Current = (Mode)(((int)_mode + 1) % Modes.Length);
        Notifications.Post($"Picture: {Label}");
    }

    private void Apply()
    {
        if (_shader is null) return;
        var (_, lines, dither) = Modes[(int)_mode];
        int windowHeight = Math.Max(1, (int)GetTree().Root.Size.Y);
        StretchShrink = lines == 0 ? 1 : Math.Max(1, (int)Math.Round(windowHeight / (double)lines));
        _shader.SetShaderParameter("enabled", dither);
        // Native mode keeps the project's MSAA; the low-res modes want hard, stair-stepped edges.
        Viewport.Msaa3D = lines == 0 ? Godot.Viewport.Msaa.Msaa2X : Godot.Viewport.Msaa.Disabled;
    }
}
