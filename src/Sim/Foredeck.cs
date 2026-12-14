namespace DeepWater.Sim;

/// <summary>
/// The geometry of the foredeck that green water and lashings care about: the hull outline, where
/// stacks stand, the bulwark and breakwater, and the water grid laid over it all. It lives here, not
/// in the Godot layer, so the whole chain (sea against the bow, water on deck, loads on the stacks)
/// can be run and calibrated in tests. ShipLayout in the game hands out the same numbers as floats.
///
/// Coordinates are the game's ship-local ones: x to starboard, z aft (the bow is at z = -L/2),
/// metres from midships at deck level. Sim code elsewhere measures "along" forward, so along = -z.
/// </summary>
public static class Foredeck
{
    public static readonly HullParticulars Hull = new();

    public const int Bays = 17, Rows = 17, HoldTiers = 8, DeckTiers = 6;
    public const double BoxLength = 12.19, BoxWidth = 2.44, WalkwayWidth = 3.0;
    public static double HalfBeam => Hull.Beam / 2;
    public static double HalfLength => Hull.Length / 2;
    /// <summary>Hatch-cover top above the main deck: water has to be deeper than this to reach the boxes.</summary>
    public static double HatchAboveDeck => Hull.HatchTop - Hull.Depth;

    // Forecastle: a solid bulwark round the bow (open rails aft of it), and a V-shaped breakwater ahead of bay 0.
    public const double ForecastleAft = -121, BulwarkHeight = 1.3, ToePlate = 0.15;
    public const double BreakwaterTipZ = -131, BreakwaterEndZ = -127, BreakwaterHalfWidth = 14.2, BreakwaterHeight = 3.0;

    /// <summary>The breakwater's two plates, as (x, z) segments.</summary>
    public static readonly ((double X, double Z) A, (double X, double Z) B)[] Breakwater =
    {
        ((-BreakwaterHalfWidth, BreakwaterEndZ), (0, BreakwaterTipZ)),
        ((0, BreakwaterTipZ), (BreakwaterHalfWidth, BreakwaterEndZ)),
    };

    // The green-water grid: 1 m cells over the foredeck, from just ahead of the stem to the front of bay 2.
    public const double GridX0 = -25, GridZ0 = -151, Cell = 1;
    public const int GridWidth = 50, GridHeight = 52;

    /// <summary>Half-breadth of the hull at a given z. Parallel midbody aft, elliptical bow forward.</summary>
    public static double HalfWidthAt(double z)
    {
        const double bowStart = -60;
        if (z >= bowStart) return z > 140 ? HalfBeam + (HalfBeam * 0.88 - HalfBeam) * Math.Min(1, (z - 140) / 10) : HalfBeam;
        double t = (bowStart - z) / (HalfLength + bowStart + 2); // 0 at bowStart, ~1 at the stem
        return HalfBeam * Math.Sqrt(Math.Max(0.04, 1 - t * t));
    }

    public static double BayCentreZ(int bay) => -Hydrostatics.BayCentre(Hull, bay);
    public static double RowCentreX(int row) => (row - (Rows - 1) / 2.0) * BoxWidth;

    /// <summary>A stack exists only where it leaves a walkway inside the hull along its whole length.</summary>
    public static bool StackAllowed(int bay, int row)
    {
        double zFront = BayCentreZ(bay) - BoxLength / 2;
        double outer = Math.Abs(RowCentreX(row)) + BoxWidth / 2;
        return outer <= Math.Min(HalfWidthAt(zFront), HalfWidthAt(BayCentreZ(bay))) - WalkwayWidth;
    }

    /// <summary>Half the width of a bay's hatch cover (0 if the bay carries nothing).</summary>
    public static double HatchHalfWidth(int bay)
    {
        double half = 0;
        for (int row = 0; row < Rows; row++)
            if (StackAllowed(bay, row)) half = Math.Max(half, Math.Abs(RowCentreX(row)) + BoxWidth / 2 + 0.2);
        return half;
    }

    /// <summary>Half the length of a hatch cover: a bay less the lashing gap between bays.</summary>
    public static double HatchHalfLength => (Hull.BayLength - 1.2) / 2;

    /// <summary>
    /// The foredeck as a <see cref="DeckWater"/> grid: deck inside the hull outline; solid where hatch
    /// covers (with boxes on) and windlasses stand; a 3 m ridge along the breakwater; sea outside, behind the bulwark
    /// (1.3 m on the forecastle) or the toe plate under the open rails (0.15 m). The last row is an
    /// open drain: water running aft along the walkways leaves the grid there.
    /// </summary>
    public static DeckWater Water()
    {
        var w = new DeckWater(GridWidth, GridHeight, Cell);
        for (int j = 0; j < w.Height; j++)
            for (int i = 0; i < w.Width; i++)
            {
                int c = w.Index(i, j);
                var (x, z) = CellCentre(i, j);
                bool onDeck = z > -HalfLength + 0.3 && Math.Abs(x) < HalfWidthAt(z) - 0.3;
                if (!onDeck || j == w.Height - 1)
                {
                    w.Kind[c] = DeckWater.CellKind.Sea;
                    w.Sill[c] = j == w.Height - 1 ? 0 : z < ForecastleAft ? BulwarkHeight : ToePlate;
                    continue;
                }
                if (IsObstacle(x, z)) w.Kind[c] = DeckWater.CellKind.Solid;
                else if (OnBreakwater(x, z)) w.Bed[c] = BreakwaterHeight;
            }
        return w;
    }

    /// <summary>Ship-local (x, z) of a grid cell's centre.</summary>
    public static (double X, double Z) CellCentre(int i, int j) => (GridX0 + (i + 0.5) * Cell, GridZ0 + (j + 0.5) * Cell);

    /// <summary>Grid cell under a ship-local (x, z), or -1 off the grid.</summary>
    public static int CellAt(double x, double z)
    {
        int i = (int)Math.Floor((x - GridX0) / Cell), j = (int)Math.Floor((z - GridZ0) / Cell);
        return i < 0 || j < 0 || i >= GridWidth || j >= GridHeight ? -1 : j * GridWidth + i;
    }

    private static bool IsObstacle(double x, double z)
    {
        // Windlasses (see ShipBuilder.BuildDeckFittings).
        if (Math.Abs(Math.Abs(x) - 4) < 1.25 && Math.Abs(z + 138) < 1.5) return true;
        // Hatch covers that carry stacks.
        for (int bay = 0; bay < 3; bay++)
        {
            double half = HatchHalfWidth(bay);
            if (half > 0 && Math.Abs(x) < half && Math.Abs(z - BayCentreZ(bay)) < HatchHalfLength) return true;
        }
        return false;
    }

    /// <summary>
    /// Breakwater plates: anything within half a cell diagonal is wall, so water can't leak past corners.
    /// It's a ridge, not a solid: a big enough sea piles up behind it and pours over the top.
    /// </summary>
    public static bool OnBreakwater(double x, double z)
    {
        foreach (var (a, b) in Breakwater)
            if (DistanceToSegment(x, z, a, b) < 0.75) return true;
        return false;
    }

    private static double DistanceToSegment(double x, double z, (double X, double Z) a, (double X, double Z) b)
    {
        double dx = b.X - a.X, dz = b.Z - a.Z;
        double t = Math.Clamp(((x - a.X) * dx + (z - a.Z) * dz) / (dx * dx + dz * dz), 0, 1);
        double px = a.X + t * dx - x, pz = a.Z + t * dz - z;
        return Math.Sqrt(px * px + pz * pz);
    }

    /// <summary>
    /// The deck cells along a stack's open faces, each with the face's outward normal (x, z): the
    /// walkway outboard of the outer rows, and the gap ahead of a bay. Where the next stack or the
    /// hatch cover is in the way there's no cell, so inboard stacks have few or none.
    /// Only for bays the water grid covers.
    /// </summary>
    public static List<(int Cell, double Nx, double Nz)> ExposedFaces(DeckWater w, int bay, int row)
    {
        var faces = new List<(int, double, double)>();
        double cx = RowCentreX(row), cz = BayCentreZ(bay);
        double halfW = BoxWidth / 2, halfL = BoxLength / 2;
        void Probe(double x, double z, double nx, double nz)
        {
            int c = CellAt(x, z);
            if (c >= 0 && w.Kind[c] == DeckWater.CellKind.Deck && !faces.Exists(f => f.Item1 == c)) faces.Add((c, nx, nz));
        }
        // Look a little past the hatch-cover edge, which stands 0.2 m proud of the outer boxes
        // and 0.6 m beyond the box ends.
        for (double z = cz - halfL + 0.5; z < cz + halfL; z += Cell)
        {
            Probe(cx + halfW + 0.9, z, 1, 0);
            Probe(cx - halfW - 0.9, z, -1, 0);
        }
        for (double x = cx - halfW + 0.3; x < cx + halfW; x += Cell)
            Probe(x, cz - HatchHalfLength - 0.5, 0, -1);
        return faces;
    }
}
