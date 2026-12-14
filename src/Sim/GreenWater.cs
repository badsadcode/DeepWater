namespace DeepWater.Sim;

/// <summary>
/// The ship's attitude relative to the calm design waterline: everything static (sinkage, trim) and
/// dynamic (heave, pitch, roll) together. Heave + = up, pitch + = bow up, roll + = starboard down.
/// </summary>
public readonly record struct HullAttitude(double Heave, double Pitch, double Roll);

/// <summary>
/// The sea's height against the hull near the bow, relative to the deck edge: the number that decides
/// whether the ship ships green water. Two things make it worse than the plain wave height:
///
/// - the stem wave: the bow pushes up a hump of water, about U²/2g, so it grows with speed squared;
/// - dynamic swell-up: an incoming crest piles up against the flare, more the faster you meet it.
///
/// Both are why the seamanlike answer to green water is to slow down. Both are approximations,
/// scaled from the usual rules of thumb, not a seakeeping code.
/// </summary>
public static class BowSea
{
    /// <summary>Height of the stem wave (m) at <paramref name="along"/> metres forward of midships.</summary>
    public static double StemWave(double speed, double along, double length)
    {
        double fromStem = Math.Max(0, length / 2 - along);
        return 0.6 * speed * speed / (2 * SeaFrame.Gravity) * Math.Exp(-fromStem / 25);
    }

    /// <summary>Factor on the incoming wave height near the bow: 1 amidships, up to ~1.4 at the stem at sea speed.</summary>
    public static double SwellUp(double speed, double along, double length)
    {
        double bowness = Math.Clamp((along - 0.3 * length) / (0.2 * length), 0, 1);
        return 1 + 0.35 * Math.Clamp(speed / 9, 0, 1.3) * bowness;
    }

    /// <summary>
    /// The sea surface against the hull at a deck-edge point (<paramref name="along"/> forward of
    /// midships, <paramref name="across"/> to starboard), in metres above the deck there.
    /// Negative = the deck is that far clear of the water.
    /// </summary>
    public static double LevelAboveDeck(WaveField waves, HullParticulars hull, ShipState ship, HullAttitude att,
        double time, double along, double across, double deckHeight)
    {
        var (fe, fn) = SeaFrame.HeadingVector(ship.Heading);
        var (se, sn) = SeaFrame.HeadingVector(ship.Heading + Math.PI / 2);
        double wave = waves.HeightAt(ship.East + fe * along + se * across, ship.North + fn * along + sn * across, time);
        double speed = Math.Max(0, ship.Surge);
        double sea = wave * SwellUp(speed, along, hull.Length) + StemWave(speed, along, hull.Length);
        double deck = att.Heave + deckHeight + along * Math.Sin(att.Pitch) - across * Math.Sin(att.Roll);
        return sea - deck;
    }
}

/// <summary>
/// Water on deck: a shallow-water ("virtual pipes") simulation on a grid of square cells, the kind
/// used for flooding and erosion in games. Each cell holds a depth; each link to a neighbour holds a
/// flow that the difference in water level accelerates and friction slows. The deck's tilt in the
/// gravity frame is part of the level, so water runs aft when the bow lifts and to leeward on a roll.
///
/// Cells are deck (water can sit there; a raised <see cref="Bed"/> makes a wall it can top, like the
/// breakwater), solid (hatch covers with stacks on them, windlasses) or sea (outside the hull). A sea cell's <see cref="SeaLevel"/> is the sea surface against
/// the hull there, relative to the deck, set by the caller each step. Between deck and sea is a
/// <see cref="Sill"/>: water only crosses above it, at the rate a weir allows. Freeing ports let water
/// out at deck level whenever the sea outside is lower.
///
/// Units: metres, seconds, m³. Cell (i, j): x = (i + 0.5)·Cell, y = (j + 0.5)·Cell from the grid origin.
/// </summary>
public sealed class DeckWater
{
    public enum CellKind : byte { Deck, Solid, Sea }

    private const double MaxSubstep = 0.025;
    private const double Damping = 0.15;         // 1/s: friction on the deck plating
    private const double WeirCoefficient = 1.7;  // q = C·H^1.5 m³/s per metre of edge (broad-crested weir)
    private const double PortCoefficient = 1.0;  // freeing ports: big holes at deck level, as good as a weir
    private const double DryDepth = 0.004;       // thinner than this runs off through the scuppers

    public int Width { get; }
    public int Height { get; }
    public double Cell { get; }
    public CellKind[] Kind { get; }
    public double[] Sill { get; }      // sea cells: height of bulwark / toe plate between them and the deck
    public double[] SeaLevel { get; }  // sea cells: sea surface relative to the adjacent deck (caller sets)
    public double[] Depth { get; }
    public double[] Bed { get; }       // deck cells: the floor above the deck (a breakwater is a 3 m ridge water can top)
    public double[] Speed { get; }     // m/s, for foam
    public double[] FlowX { get; }     // m/s along the grid's x (for pushing people about)
    public double[] FlowY { get; }

    /// <summary>
    /// The sea's velocity relative to the deck along the grid's x and y, m/s (set by the caller).
    /// A ship making way meets the water at her own speed: what comes over the bow keeps running aft.
    /// </summary>
    public double SeaVelocityX { get; set; }
    public double SeaVelocityY { get; set; }

    /// <summary>Total water taken aboard over the sea's sills, and lost back over them or through ports, m³.</summary>
    public double Shipped { get; private set; }
    public double Lost { get; private set; }

    /// <summary>Water taken aboard during the last <see cref="Step"/>, m³.</summary>
    public double ShippedLastStep { get; private set; }

    // Outflow from each cell to its 4 neighbours (+x, -x, +y, -y), m³/s.
    private readonly double[] _flux;
    private readonly double[] _head;
    private readonly double[] _prevFlux;
    private static readonly (int Dx, int Dy)[] Dirs = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    public DeckWater(int width, int height, double cell)
    {
        Width = width;
        Height = height;
        Cell = cell;
        int n = width * height;
        Kind = new CellKind[n];
        Sill = new double[n];
        SeaLevel = new double[n];
        Depth = new double[n];
        Bed = new double[n];
        Speed = new double[n];
        FlowX = new double[n];
        FlowY = new double[n];
        _flux = new double[n * 4];
        _head = new double[n];
        _prevFlux = new double[n * 4];
        Array.Fill(SeaLevel, -100);
    }

    public int Index(int i, int j) => j * Width + i;

    public double Volume
    {
        get
        {
            double v = 0;
            for (int c = 0; c < Depth.Length; c++) v += Depth[c];
            return v * Cell * Cell;
        }
    }

    /// <summary>Sea cells that touch the deck: the only ones whose <see cref="SeaLevel"/> matters.</summary>
    public IEnumerable<int> EdgeSeaCells()
    {
        for (int j = 0; j < Height; j++)
            for (int i = 0; i < Width; i++)
            {
                int c = Index(i, j);
                if (Kind[c] != CellKind.Sea) continue;
                foreach (var (dx, dy) in Dirs)
                {
                    int ni = i + dx, nj = j + dy;
                    if (ni >= 0 && nj >= 0 && ni < Width && nj < Height && Kind[Index(ni, nj)] == CellKind.Deck)
                    {
                        yield return c;
                        break;
                    }
                }
            }
    }

    /// <summary>Empty the deck (time compression jumps, loading a save).</summary>
    public void Clear()
    {
        Array.Clear(Depth);
        Array.Clear(_flux);
        Array.Clear(_prevFlux);
        Array.Clear(Speed);
        Array.Clear(FlowX);
        Array.Clear(FlowY);
    }

    /// <summary>
    /// Advance by <paramref name="dt"/>. <paramref name="slopeX"/>/<paramref name="slopeY"/> are how much the
    /// deck rises (m) per metre along the grid's x and y, in the gravity frame: pitch and roll.
    /// </summary>
    public void Step(double dt, double slopeX, double slopeY)
    {
        ShippedLastStep = 0;
        if (dt <= 0) return;
        int steps = Math.Max(1, (int)Math.Ceiling(dt / MaxSubstep));
        double h = dt / steps;
        for (int s = 0; s < steps; s++) Substep(h, slopeX, slopeY);
    }

    private double Rise(int i, int j, double slopeX, double slopeY) =>
        ((i + 0.5) * slopeX + (j + 0.5) * slopeY) * Cell;

    private const double MaxCarrySpeed = 20;

    /// <summary>
    /// Momentum carried along a deck link (m³/s²): what flows in from upstream in the same direction
    /// less what this link carries on. Plain "virtual pipes" water has no inertia beyond one link, so a
    /// sheet of green water just spreads under gravity; this upwind term lets it keep running, pile up
    /// against what it hits, and (at a breakwater) go over the top. Water arriving over the bulwark
    /// brings the sea's own velocity relative to the deck.
    /// </summary>
    private double Carried(int i, int j, int d)
    {
        int c = Index(i, j);
        double f = _prevFlux[c * 4 + d];
        double carried = f * Velocity(f, Depth[c]);
        int ui = i - Dirs[d].Dx, uj = j - Dirs[d].Dy;
        if (ui >= 0 && uj >= 0 && ui < Width && uj < Height)
        {
            int u = Index(ui, uj);
            double fu = _prevFlux[u * 4 + d];
            double uu = Kind[u] switch
            {
                CellKind.Deck => Velocity(fu, Depth[u]),
                CellKind.Sea => Math.Max(0, SeaVelocityX * Dirs[d].Dx + SeaVelocityY * Dirs[d].Dy),
                _ => 0,
            };
            carried -= fu * uu;
        }
        return -carried / Cell;
    }

    private double Velocity(double flux, double depth) => Math.Min(MaxCarrySpeed, flux / (Math.Max(0.05, depth) * Cell));

    private void Substep(double h, double slopeX, double slopeY)
    {
        double g = SeaFrame.Gravity, area = Cell * Cell, damp = Math.Exp(-Damping * h);

        // Levels in the gravity frame.
        for (int j = 0; j < Height; j++)
            for (int i = 0; i < Width; i++)
            {
                int c = Index(i, j);
                _head[c] = Kind[c] switch
                {
                    CellKind.Deck => Bed[c] + Depth[c] + Rise(i, j, slopeX, slopeY),
                    CellKind.Sea => SeaLevel[c] + Rise(i, j, slopeX, slopeY),
                    _ => 0,
                };
            }

        Array.Copy(_flux, _prevFlux, _flux.Length);

        // Accelerate each link's flow by the level difference across it, and by the momentum the water
        // already moving that way brings with it.
        for (int j = 0; j < Height; j++)
            for (int i = 0; i < Width; i++)
            {
                int c = Index(i, j);
                if (Kind[c] == CellKind.Solid) continue;
                for (int d = 0; d < 4; d++)
                {
                    int ni = i + Dirs[d].Dx, nj = j + Dirs[d].Dy;
                    int f = c * 4 + d;
                    if (ni < 0 || nj < 0 || ni >= Width || nj >= Height) { _flux[f] = 0; continue; }
                    int n = Index(ni, nj);
                    var kn = Kind[n];
                    if (kn == CellKind.Solid || (Kind[c] == CellKind.Sea && kn == CellKind.Sea)) { _flux[f] = 0; continue; }

                    if (Kind[c] == CellKind.Deck && kn == CellKind.Deck)
                    {
                        _flux[f] = Math.Max(0, _flux[f] * damp + h * g * Cell * (_head[c] - _head[n]) + h * Carried(i, j, d));
                        continue;
                    }
                    // Over the bulwark, either way: only the water above the sill counts, at weir rate.
                    int sea = Kind[c] == CellKind.Sea ? c : n;
                    int deck = sea == c ? n : c;
                    double sillTop = _head[deck] - Depth[deck] + Sill[sea];
                    double over = Math.Max(_head[c], sillTop) - Math.Max(_head[n], sillTop);
                    double flow = Math.Max(0, _flux[f] * damp + h * g * Cell * over);
                    double head = Math.Max(0, Math.Max(_head[c], sillTop) - sillTop);
                    _flux[f] = Math.Min(flow, WeirCoefficient * Math.Pow(head, 1.5) * Cell);
                }
            }

        // A deck cell can't send out more than it holds.
        for (int c = 0; c < Depth.Length; c++)
        {
            if (Kind[c] != CellKind.Deck) continue;
            double out_ = _flux[c * 4] + _flux[c * 4 + 1] + _flux[c * 4 + 2] + _flux[c * 4 + 3];
            if (out_ * h > Depth[c] * area && out_ > 0)
            {
                double k = Depth[c] * area / (out_ * h);
                for (int d = 0; d < 4; d++) _flux[c * 4 + d] *= k;
            }
        }

        // Move the water.
        for (int j = 0; j < Height; j++)
            for (int i = 0; i < Width; i++)
            {
                int c = Index(i, j);
                if (Kind[c] != CellKind.Deck) continue;
                double net = 0, flowX = 0, flowY = 0;
                for (int d = 0; d < 4; d++)
                {
                    int ni = i + Dirs[d].Dx, nj = j + Dirs[d].Dy;
                    double outFlow = _flux[c * 4 + d];
                    double inFlow = 0;
                    if (ni >= 0 && nj >= 0 && ni < Width && nj < Height)
                    {
                        int n = Index(ni, nj);
                        inFlow = _flux[n * 4 + (d ^ 1)]; // the neighbour's flow back towards us
                        if (Kind[n] == CellKind.Sea)
                        {
                            Shipped += inFlow * h;
                            ShippedLastStep += inFlow * h;
                            Lost += outFlow * h;
                        }
                    }
                    net += inFlow - outFlow;
                    flowX += (outFlow - inFlow) * Dirs[d].Dx;
                    flowY += (outFlow - inFlow) * Dirs[d].Dy;
                }
                Depth[c] = Math.Max(0, Depth[c] + h * net / area);

                // Freeing ports: at deck level, open whenever the sea outside is lower than the deck.
                for (int d = 0; d < 4 && Depth[c] > 0; d++)
                {
                    int ni = i + Dirs[d].Dx, nj = j + Dirs[d].Dy;
                    if (ni < 0 || nj < 0 || ni >= Width || nj >= Height) continue;
                    int n = Index(ni, nj);
                    if (Kind[n] != CellKind.Sea || SeaLevel[n] > 0) continue;
                    double drain = Math.Min(Depth[c] * area, PortCoefficient * WeirCoefficient * Math.Pow(Depth[c], 1.5) * Cell * h);
                    Depth[c] -= drain / area;
                    Lost += drain;
                }
                if (Depth[c] < DryDepth) { Lost += Depth[c] * area; Depth[c] = 0; }

                bool wet = Depth[c] > 0.02;
                FlowX[c] = wet ? flowX / (Depth[c] * Cell) : 0;
                FlowY[c] = wet ? flowY / (Depth[c] * Cell) : 0;
                Speed[c] = Math.Sqrt(FlowX[c] * FlowX[c] + FlowY[c] * FlowY[c]);
            }
    }
}
