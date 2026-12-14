using DeepWater.Sim;
using Godot;

namespace DeepWater.Game.Instruments;

/// <summary>Day and night colour schemes. At night the bridge goes dark red so your eyes keep their night vision (and you can see the stars).</summary>
public readonly record struct InstrumentPalette(Color Bg, Color Panel, Color Fg, Color Dim, Color Accent, Color Warn, Color Echo, Color Sea, Color Good)
{
    public static readonly InstrumentPalette Day = new(
        new Color(0.02f, 0.04f, 0.05f), new Color(0.07f, 0.12f, 0.14f), new Color(0.78f, 0.96f, 0.9f), new Color(0.3f, 0.45f, 0.45f),
        new Color(0.3f, 0.85f, 1f), new Color(1f, 0.35f, 0.2f), new Color(1f, 0.82f, 0.25f), new Color(0.32f, 0.45f, 0.55f), new Color(0.35f, 0.95f, 0.4f));

    public static readonly InstrumentPalette Night = new(
        new Color(0, 0, 0), new Color(0.1f, 0.03f, 0.02f), new Color(1f, 0.45f, 0.26f), new Color(0.62f, 0.22f, 0.12f),
        new Color(1f, 0.62f, 0.25f), new Color(1f, 0.2f, 0.12f), new Color(1f, 0.6f, 0.18f), new Color(0.08f, 0.06f, 0.08f), new Color(0.8f, 0.72f, 0.2f));

    public static InstrumentPalette Current { get; set; } = Day;
}

/// <summary>
/// One instrument's picture, drawn with Godot's 2D API into a small SubViewport that
/// <see cref="InstrumentScreen"/> puts on a physical screen on the console.
/// Subclasses only draw; they read state from the ship and never change it.
/// </summary>
public abstract partial class InstrumentDisplay : Control
{
    public const int Width = 320, Height = 240, HeaderHeight = 15;

    protected ShipController Ship { get; private set; } = null!;
    public abstract string Title { get; }
    protected virtual float RefreshRate => 10;

    protected static InstrumentPalette P => InstrumentPalette.Current;

    /// <summary>Real seconds since start, for blinking and sweeps (not ship time: the radar doesn't spin faster at ×300).</summary>
    protected double RealTime { get; private set; }
    protected bool Blink => (int)(RealTime * 2) % 2 == 0;

    private double _sinceDraw;

    public void Bind(ShipController ship)
    {
        Ship = ship;
        Size = new Vector2(Width, Height);
        ClipContents = true;
    }

    /// <summary>Input while the player is looking closely at this screen (mouse wheel and so on).</summary>
    public virtual void HandleInput(InputEvent e) { }

    public override void _Process(double delta)
    {
        RealTime += delta;
        _sinceDraw += delta;
        if (_sinceDraw >= 1.0 / RefreshRate)
        {
            _sinceDraw = 0;
            QueueRedraw();
        }
    }

    // ---- drawing helpers

    /// <summary>Pixel-font text with its baseline at y. Size is nominal (9-11 small, 18 big, 26 huge).</summary>
    protected void Text(float x, float y, string text, int size = 11, Color? colour = null, HorizontalAlignment align = HorizontalAlignment.Left, float width = -1)
    {
        int scale = PixelFont.ScaleFor(size);
        if (align != HorizontalAlignment.Left)
        {
            if (width < 0) width = Width;
            float w = PixelFont.Measure(text, scale);
            x += align == HorizontalAlignment.Right ? width - w : (width - w) / 2;
        }
        PixelFont.Draw(this, Mathf.Round(x), Mathf.Round(y), text, scale, colour ?? P.Fg);
    }

    protected void Header(string right = "")
    {
        DrawRect(new Rect2(0, 0, Width, HeaderHeight), P.Panel);
        DrawLine(new Vector2(0, HeaderHeight), new Vector2(Width, HeaderHeight), P.Dim);
        Text(4, 11, Title, 10, P.Accent);
        if (right.Length > 0) Text(0, 11, right, 10, P.Fg, HorizontalAlignment.Right, Width - 4);
    }

    protected void Background() => DrawRect(new Rect2(0, 0, Width, Height), P.Bg);

    /// <summary>A point at a nautical bearing (clockwise from up) and radius from a centre.</summary>
    protected static Vector2 Polar(Vector2 centre, double bearing, float radius) =>
        centre + new Vector2((float)Math.Sin(bearing), -(float)Math.Cos(bearing)) * radius;

    protected static string Deg3(double rad) => $"{SeaFrame.Deg(SeaFrame.WrapHeading(rad)):000}";

    protected static string Nm(double metres) => (metres / SeaFrame.MetresPerNauticalMile).ToString(metres < 10 * 1852 ? "0.00" : "0.0");

    protected static string Lat(double v) => $"{Math.Abs((int)v):00}°{Math.Abs(v % 1) * 60:00.0}'{(v >= 0 ? "N" : "S")}";

    protected static string Lon(double v) => $"{Math.Abs((int)v):000}°{Math.Abs(v % 1) * 60:00.0}'{(v >= 0 ? "E" : "W")}";

    protected static Color Fade(Color c, float alpha) => new(c.R, c.G, c.B, c.A * alpha);
}
