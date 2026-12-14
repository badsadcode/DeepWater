using Godot;

namespace DeepWater.Game.Instruments;

/// <summary>
/// Mounts the five instrument screens along the front console, port to starboard:
/// AIS, radar, conning, ECDIS, loading/stability. Switches them to the red night palette and dims
/// them after dark, the way a real bridge does so the watch can see out.
/// </summary>
public partial class BridgeInstruments : Node3D
{
    public static readonly Vector2 ScreenSize = new(0.62f, 0.45f);
    private const float TiltBack = 25; // degrees

    private readonly List<InstrumentScreen> _screens = new();
    private ShipController _ship = null!;
    private SkyAndSun _sky = null!;

    public IReadOnlyList<InstrumentScreen> Screens => _screens;

    public void Bind(ShipController ship, SkyAndSun sky)
    {
        _ship = ship;
        _sky = sky;
    }

    public InstrumentScreen? Find(string title) =>
        _screens.FirstOrDefault(s => s.Display.Title.StartsWith(title, StringComparison.OrdinalIgnoreCase));

    public override void _Ready()
    {
        Name = "Instruments";
        var displays = new (float X, InstrumentDisplay Display)[]
        {
            (-3.0f, new AisDisplay()),
            (-1.5f, new RadarDisplay()),
            (0f, new ConningDisplay()),
            (1.5f, new EcdisDisplay()),
            (3.0f, new SystemsDisplay()),
        };
        float top = ShipLayout.BridgeDeck + 0.9f;        // console top
        const float consoleBack = ShipLayout.HouseFront + 1.5f;
        float tilt = Mathf.DegToRad(TiltBack);
        var basis = new Basis(Vector3.Right, -tilt);    // top leans away from the watchkeeper
        float half = ScreenSize.Y / 2;
        foreach (var (x, display) in displays)
        {
            display.Bind(_ship);
            var screen = new InstrumentScreen(display, ScreenSize);
            // Bottom edge resting on the console, near its back edge, screen facing aft and slightly up.
            var centre = new Vector3(x, top + 0.03f + half * Mathf.Cos(tilt), consoleBack - 0.35f - half * Mathf.Sin(tilt));
            screen.Transform = new Transform3D(basis, centre);
            AddChild(screen);
            _screens.Add(screen);
        }
    }

    public override void _Process(double delta)
    {
        float daylight = _sky.Daylight;
        InstrumentPalette.Current = daylight < 0.25f ? InstrumentPalette.Night : InstrumentPalette.Day;
        // Night: red palette carries most of the dimming. Much lower and the 15-bit picture crushes it to black.
        float brightness = Mathf.Lerp(0.9f, 1.1f, Mathf.SmoothStep(0.05f, 0.6f, daylight));
        foreach (var s in _screens) s.Brightness = brightness;
    }
}
