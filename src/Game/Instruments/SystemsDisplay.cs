using DeepWater.Sim;
using Godot;

namespace DeepWater.Game.Instruments;

/// <summary>
/// Loading and motion: inclinometer with the largest roll seen, drafts and trim, stability numbers,
/// and a side profile of the stow so you can see what's stacked where and how deep she sits.
/// </summary>
public partial class SystemsDisplay : InstrumentDisplay
{
    private double _maxRoll;
    private double _maxRollDecay;

    public override string Title => "LOAD / STAB";
    protected override float RefreshRate => 20;

    public override void _Process(double delta)
    {
        base._Process(delta);
        double roll = Math.Abs(Ship.Motion.Roll);
        // The max marker holds for a while, then slowly drops back: a "recent max", like the brass pointer on a real one.
        _maxRollDecay += delta;
        if (roll >= _maxRoll) { _maxRoll = roll; _maxRollDecay = 0; }
        else if (_maxRollDecay > 120) _maxRoll = Math.Max(roll, _maxRoll - SeaFrame.Rad(0.5) * delta);
    }

    public override void _Draw()
    {
        var c = Ship.Condition;
        var hull = Ship.Hull;
        Background();
        Header($"{Ship.Cargo.Count} BOXES");

        // Inclinometer: a pendulum against a ±40° scale, drawn as an upper arc; red past 25°, where the stacks start to go.
        var ic = new Vector2(70, 84);
        const float ir = 52;
        DrawArc(ic, ir, Mathf.DegToRad(-130), Mathf.DegToRad(-50), 30, P.Dim, 2);
        DrawArc(ic, ir, Mathf.DegToRad(-130), Mathf.DegToRad(-115), 6, P.Warn, 2);
        DrawArc(ic, ir, Mathf.DegToRad(-65), Mathf.DegToRad(-50), 6, P.Warn, 2);
        for (int d = -40; d <= 40; d += 5)
        {
            double b = SeaFrame.Rad(d);
            float len = d % 10 == 0 ? 7 : 3;
            DrawLine(Polar(ic, b, ir), Polar(ic, b, ir - len), d == 0 ? P.Fg : P.Dim);
        }
        Text(ic.X - ir - 4, ic.Y - 22, "P", 9, P.Warn);
        Text(ic.X + ir - 2, ic.Y - 22, "S", 9, P.Good);
        double roll = Ship.Motion.Roll;
        DrawLine(ic, Polar(ic, roll, ir - 2), P.Accent, 2);
        DrawCircle(ic, 3, P.Accent);
        DrawLine(Polar(ic, _maxRoll, ir + 2), Polar(ic, _maxRoll, ir - 8), P.Warn, 1);
        DrawLine(Polar(ic, -_maxRoll, ir + 2), Polar(ic, -_maxRoll, ir - 8), P.Warn, 1);
        Text(ic.X - 60, ic.Y + 14, $"ROLL {Math.Abs(SeaFrame.Deg(roll)):0.0}°{(roll >= 0 ? "S" : "P")}", 10, P.Fg, HorizontalAlignment.Center, 120);
        Text(ic.X - 60, ic.Y + 26, $"MAX {SeaFrame.Deg(_maxRoll):0.0}°  PITCH {SeaFrame.Deg(Ship.Motion.Pitch):0.0}°", 8, P.Dim, HorizontalAlignment.Center, 120);
        var mon = Ship.RollMonitor;
        Text(ic.X - 60, ic.Y + 37, mon.Ratio > 0 ? $"ROLL/SWING {mon.Ratio:0.0}  GM {Ship.Motion.InstantGm:0.0}" : $"GM {Ship.Motion.InstantGm:0.0} M", 8, P.Dim, HorizontalAlignment.Center, 120);
        if (mon.Parametric && Time.GetTicksMsec() / 400 % 2 == 0)
            Text(ic.X - 60, ic.Y - 30, "PARAMETRIC ROLL", 10, P.Warn, HorizontalAlignment.Center, 120);

        // Numbers.
        float x = 156, y = 30;
        void Row(string label, string value, Color? colour = null)
        {
            Text(x, y, label, 9, P.Dim);
            Text(x + 70, y, value, 10, colour ?? P.Fg);
            y += 13;
        }
        double fwd = c.MeanDraft - c.Trim / 2, aft = c.MeanDraft + c.Trim / 2;
        Row("DRAFT FWD", $"{fwd:0.00} M");
        Row("DRAFT AFT", $"{aft:0.00} M");
        Row("DRAFT MEAN", $"{c.MeanDraft:0.00} M");
        Row("TRIM", $"{Math.Abs(c.Trim):0.00} {(c.Trim >= 0 ? "STERN" : "HEAD")}");
        Row("DISPL", $"{c.DisplacementTonnes:N0} T");
        Row("KG", $"{c.KG:0.00} M");
        Row("GM", $"{c.GM:0.00} M", c.GM < 1 ? P.Warn : c.GM > 6 ? P.Accent : P.Good);
        Row("ROLL T", $"{c.RollPeriod:0.0} S");
        Row("SEA HS", $"{Ship.Waves.SignificantHeight:0.0} M");

        // Side profile, bow to the right. x along ship from aft (-150) to bow (+150); z above keel.
        const float px0 = 6, px1 = 314, pBase = 228, pTop = 152;
        float sx = (px1 - px0) / (float)hull.Length;
        float sz = (pBase - pTop) / 46f; // keel to top of the deck stacks
        float X(double along) => px0 + (float)(along + hull.Length / 2) * sx;
        float Z(double aboveKeel) => pBase - (float)aboveKeel * sz;

        // Sea under the waterline (with trim).
        var sea = Fade(P.Sea, 0.35f);
        DrawColoredPolygon(new[]
        {
            new Vector2(px0, Z(aft)), new Vector2(px1, Z(fwd)), new Vector2(px1, pBase + 6), new Vector2(px0, pBase + 6),
        }, sea);

        // Hull.
        var hullPts = new[]
        {
            new Vector2(X(-hull.Length / 2), Z(hull.Depth)), new Vector2(X(hull.Length / 2 + 4), Z(hull.Depth + 1)),
            new Vector2(X(hull.Length / 2 - 8), Z(0)), new Vector2(X(-hull.Length / 2 + 10), Z(0)),
            new Vector2(X(-hull.Length / 2), Z(hull.DesignDraft)),
        };
        for (int i = 0; i < hullPts.Length; i++) DrawLine(hullPts[i], hullPts[(i + 1) % hullPts.Length], P.Fg);

        // House (aft).
        DrawRect(new Rect2(X(-ShipLayout.HouseBack), Z(hull.Depth + ShipLayout.HouseDecks * ShipLayout.DeckHeight + 3),
            (ShipLayout.HouseBack - ShipLayout.HouseFront) * sx, (ShipLayout.HouseDecks * ShipLayout.DeckHeight + 3) * sz), P.Dim, false);

        // Cargo: per bay, the tallest stack, hold and deck in different shades.
        var cargo = Ship.Cargo;
        float bayW = (float)hull.BayLength * sx - 1;
        for (int bay = 0; bay < cargo.Bays; bay++)
        {
            int tallest = 0;
            for (int row = 0; row < cargo.Rows; row++) tallest = Math.Max(tallest, cargo.Stack(bay, row).Count);
            if (tallest == 0) continue;
            float bx = X(Hydrostatics.BayCentre(hull, bay)) - bayW / 2;
            for (int t = 0; t < tallest; t++)
            {
                double z0 = Hydrostatics.TierBase(hull, cargo, t);
                float top = Z(z0 + 2.896), h = 2.896f * sz - 0.5f;
                DrawRect(new Rect2(bx, top, bayW, h), t < cargo.HoldTiers ? Fade(P.Accent, 0.35f) : P.Accent);
            }
        }

        // Waterline on top.
        DrawLine(new Vector2(px0, Z(aft)), new Vector2(px1, Z(fwd)), P.Echo, 1);
        Text(px0, pTop - 4, "AFT", 8, P.Dim);
        Text(px1 - 24, pTop - 4, "FWD", 8, P.Dim);
    }
}
