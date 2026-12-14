using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>Conversions between the double-precision sea frame (Sim) and Godot's float scene.</summary>
public static class GodotSea
{
    /// <summary>Sea-frame vector (east, up, north) → Godot (x, y, -z).</summary>
    public static Vector3 ToGodot(double east, double up, double north) => new((float)east, (float)up, (float)-north);

    /// <summary>The ship's attitude in the sea frame as a Godot basis: yaw, then pitch (bow up +), then roll (starboard down +).</summary>
    public static Basis Attitude(double heading, double pitch, double roll) =>
        new Basis(Vector3.Up, (float)-heading)
        * new Basis(Vector3.Right, (float)pitch)
        * new Basis(Vector3.Back, (float)-roll);
}

/// <summary>
/// Every dimension of the placeholder ship in ship-local Godot coordinates, in one place, so geometry,
/// colliders, NPC routes and the cargo plan agree. Waterline (design draft) is y = 0, bow is -Z,
/// starboard is +X, midships is z = 0.
/// </summary>
public static class ShipLayout
{
    public static readonly HullParticulars Hull = new();

    public const int Bays = 17, Rows = 17, HoldTiers = 8, DeckTiers = 6;
    public const float TierHeight = 2.896f;
    public const float BoxLength = 12.19f, BoxWidth = 2.44f;

    public static float HalfBeam => (float)Hull.Beam / 2;
    public static float HalfLength => (float)Hull.Length / 2;
    public static float Keel => (float)-Hull.DesignDraft;
    public static float MainDeck => (float)(Hull.Depth - Hull.DesignDraft);          // 12.5
    public static float HatchTop => (float)(Hull.HatchTop - Hull.DesignDraft);       // 14.0
    public const float WalkwayWidth = 3.0f;

    // Accommodation block ("the house") and bridge.
    public const float HouseFront = 108, HouseBack = 130, HouseHalfWidth = 16;
    public const int HouseDecks = 8;
    public const float DeckHeight = 2.8f;
    public static float BridgeDeck => MainDeck + HouseDecks * DeckHeight;            // 34.9
    public const float BridgeRoomBack = 120, BridgeRoomHeight = 3.2f;
    public const float WingBack = 113;
    public static Vector3 HelmPosition => new(0, BridgeDeck, 110.6f);

    /// <summary>
    /// Enclosed spaces, as ship-local boxes: the bridge room and the accommodation block.
    /// Rain isn't drawn inside them and the wind goes quiet when you step in.
    /// </summary>
    public static readonly Aabb[] Shelters =
    {
        new(new Vector3(-HouseHalfWidth, BridgeDeck - 0.2f, HouseFront), new Vector3(HouseHalfWidth * 2, BridgeRoomHeight + 0.7f, BridgeRoomBack - HouseFront)),
        new(new Vector3(-HouseHalfWidth, MainDeck, HouseFront), new Vector3(HouseHalfWidth * 2, BridgeDeck - MainDeck, HouseBack - HouseFront)),
    };

    public static bool IsIndoors(Vector3 shipLocal) => Shelters.Any(b => b.HasPoint(shipLocal));

    // Forecastle: a solid bulwark round the bow (open rails aft of it), and a V-shaped breakwater
    // ahead of bay 1 that turns green water aside before it reaches the boxes.
    public const float ForecastleAft = -121, BulwarkHeight = 1.3f;
    public const float BreakwaterTipZ = -131, BreakwaterEndZ = -127, BreakwaterHalfWidth = 14.2f, BreakwaterHeight = 3.0f;

    /// <summary>The breakwater's two plates, as (x, z) segments.</summary>
    public static readonly (Vector2 A, Vector2 B)[] Breakwater =
    {
        (new Vector2(-BreakwaterHalfWidth, BreakwaterEndZ), new Vector2(0, BreakwaterTipZ)),
        (new Vector2(0, BreakwaterTipZ), new Vector2(BreakwaterHalfWidth, BreakwaterEndZ)),
    };

    // The green-water grid: 1 m cells over the foredeck, from just ahead of the stem to bay 3.
    public const float WaterGridX0 = -25, WaterGridZ0 = -151, WaterCell = 1;
    public const int WaterGridWidth = 50, WaterGridHeight = 52;

    /// <summary>
    /// The foredeck as a <see cref="DeckWater"/> grid: deck inside the hull outline; solid where hatch
    /// covers (with boxes on), windlasses and the breakwater stand; sea outside, behind the bulwark
    /// (1.3 m on the forecastle) or the toe plate under the open rails (0.15 m). The last row is an
    /// open drain: water running aft along the walkways leaves the grid there.
    /// </summary>
    public static DeckWater ForedeckWater()
    {
        var w = new DeckWater(WaterGridWidth, WaterGridHeight, WaterCell);
        for (int j = 0; j < w.Height; j++)
            for (int i = 0; i < w.Width; i++)
            {
                int c = w.Index(i, j);
                var p = WaterCellCentre(i, j);
                bool onDeck = p.Y > -HalfLength + 0.3f && Mathf.Abs(p.X) < HalfWidthAt(p.Y) - 0.3f;
                if (!onDeck || j == w.Height - 1)
                {
                    w.Kind[c] = DeckWater.CellKind.Sea;
                    w.Sill[c] = j == w.Height - 1 ? 0 : p.Y < ForecastleAft ? BulwarkHeight : 0.15f;
                    continue;
                }
                if (IsWaterObstacle(p)) w.Kind[c] = DeckWater.CellKind.Solid;
            }
        return w;
    }

    /// <summary>Ship-local (x, z) of a water-grid cell's centre.</summary>
    public static Vector2 WaterCellCentre(int i, int j) => new(WaterGridX0 + (i + 0.5f) * WaterCell, WaterGridZ0 + (j + 0.5f) * WaterCell);

    /// <summary>Water-grid cell under a ship-local point, or -1 off the grid.</summary>
    public static int WaterCellAt(Vector3 p)
    {
        int i = Mathf.FloorToInt((p.X - WaterGridX0) / WaterCell), j = Mathf.FloorToInt((p.Z - WaterGridZ0) / WaterCell);
        return i < 0 || j < 0 || i >= WaterGridWidth || j >= WaterGridHeight ? -1 : j * WaterGridWidth + i;
    }

    private static bool IsWaterObstacle(Vector2 p)
    {
        // Windlasses (see ShipBuilder.BuildDeckFittings).
        if (Mathf.Abs(Mathf.Abs(p.X) - 4) < 1.25f && Mathf.Abs(p.Y + 138) < 1.5f) return true;
        // Breakwater plates: anything within half a cell diagonal is wall, so water can't leak past corners.
        foreach (var (a, b) in Breakwater)
            if (Geometry2D.GetClosestPointToSegment(p, a, b).DistanceTo(p) < 0.75f) return true;
        // Hatch covers that carry stacks.
        for (int bay = 0; bay < 3; bay++)
        {
            float half = HatchHalfWidth(bay);
            if (half > 0 && Mathf.Abs(p.X) < half && Mathf.Abs(p.Y - BayCentreZ(bay)) < ((float)Hull.BayLength - 1.2f) / 2) return true;
        }
        return false;
    }

    /// <summary>Half the width of a bay's hatch cover (0 if the bay carries nothing).</summary>
    public static float HatchHalfWidth(int bay)
    {
        float half = 0;
        for (int row = 0; row < Rows; row++)
            if (StackAllowed(bay, row)) half = Mathf.Max(half, Mathf.Abs(RowCentreX(row)) + BoxWidth / 2 + 0.2f);
        return half;
    }

    // External stair tower behind the house: two lanes, flights run across the ship.
    public const float StairLaneA = 130, StairLaneB = 132.3f, StairBack = 134.6f;
    public const float StairLeftX = 2, StairRightX = 14, LandingWidth = 2;

    /// <summary>Half-breadth of the hull at a given z (ship-local). Parallel midbody aft, elliptical bow forward.</summary>
    public static float HalfWidthAt(float z)
    {
        const float bowStart = -60;
        if (z >= bowStart) return z > 140 ? Mathf.Lerp(HalfBeam, HalfBeam * 0.88f, (z - 140) / 10) : HalfBeam;
        float t = (bowStart - z) / (HalfLength + bowStart + 2); // 0 at bowStart, ~1 at the stem
        return HalfBeam * Mathf.Sqrt(Mathf.Max(0.04f, 1 - t * t));
    }

    public static float BayCentreZ(int bay) => (float)-Hydrostatics.BayCentre(Hull, bay);

    public static float RowCentreX(int row) => (row - (Rows - 1) / 2f) * BoxWidth;

    /// <summary>A stack exists only where it leaves a walkway inside the hull along its whole length.</summary>
    public static bool StackAllowed(int bay, int row)
    {
        float zFront = BayCentreZ(bay) - BoxLength / 2;
        float outer = Mathf.Abs(RowCentreX(row)) + BoxWidth / 2;
        return outer <= Mathf.Min(HalfWidthAt(zFront), HalfWidthAt(BayCentreZ(bay))) - WalkwayWidth;
    }

    /// <summary>Hull outline at deck level, stern to bow to stern, starboard side first (clockwise from above).</summary>
    public static List<Vector2> Outline(int bowSegments = 16)
    {
        var stbd = new List<Vector2>();
        stbd.Add(new Vector2(HalfWidthAt(HalfLength), HalfLength));
        stbd.Add(new Vector2(HalfBeam, 140));
        stbd.Add(new Vector2(HalfBeam, -60));
        for (int i = 1; i <= bowSegments; i++)
        {
            float z = Mathf.Lerp(-60, -HalfLength, i / (float)bowSegments);
            stbd.Add(new Vector2(HalfWidthAt(z), z));
        }
        var outline = new List<Vector2>(stbd);
        for (int i = stbd.Count - 1; i >= 0; i--)
            if (stbd[i].X > 0.01f) outline.Add(new Vector2(-stbd[i].X, stbd[i].Y));
        return outline; // (x, z) pairs
    }

    /// <summary>A loop around the main deck walkways for Haddock and patrolling crew.</summary>
    public static List<Vector3> DeckLoop()
    {
        float y = MainDeck;
        var stbd = new List<Vector3>
        {
            new(0, y, 142), new(18, y, 142), new(22.4f, y, 128), new(22.4f, y, 100), new(22.4f, y, 40),
            new(22.4f, y, -20), new(22.4f, y, -60),
        };
        for (float z = -75; z >= -125; z -= 15) stbd.Add(new Vector3(HalfWidthAt(z) - 1.6f, y, z));
        stbd.Add(new Vector3(HalfWidthAt(-129) - 1.2f, y, -129)); // round the end of the breakwater, not through it
        stbd.Add(new Vector3(0, y, -137));
        var loop = new List<Vector3>(stbd);
        for (int i = stbd.Count - 2; i >= 1; i--) loop.Add(new Vector3(-stbd[i].X, y, stbd[i].Z));
        return loop;
    }
}
