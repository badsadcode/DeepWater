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
    public static readonly HullParticulars Hull = Foredeck.Hull;

    public const int Bays = Foredeck.Bays, Rows = Foredeck.Rows, HoldTiers = Foredeck.HoldTiers, DeckTiers = Foredeck.DeckTiers;
    public const float TierHeight = 2.896f;
    public const float BoxLength = 12.19f, BoxWidth = 2.44f;

    public static float HalfBeam => (float)Hull.Beam / 2;
    public static float HalfLength => (float)Hull.Length / 2;
    public static float Keel => (float)-Hull.DesignDraft;
    public static float MainDeck => (float)(Hull.Depth - Hull.DesignDraft);          // 12.5
    public static float HatchTop => (float)(Hull.HatchTop - Hull.DesignDraft);       // 14.0
    public const float WalkwayWidth = (float)Foredeck.WalkwayWidth;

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

    // Forecastle, breakwater and the green-water grid: the numbers live in Sim.Foredeck, so the tests
    // that calibrate green water and lashings use exactly this deck. These are float views of them.
    public const float ForecastleAft = (float)Foredeck.ForecastleAft, BulwarkHeight = (float)Foredeck.BulwarkHeight;
    public const float BreakwaterTipZ = (float)Foredeck.BreakwaterTipZ, BreakwaterEndZ = (float)Foredeck.BreakwaterEndZ;
    public const float BreakwaterHalfWidth = (float)Foredeck.BreakwaterHalfWidth, BreakwaterHeight = (float)Foredeck.BreakwaterHeight;

    /// <summary>The breakwater's two plates, as (x, z) segments.</summary>
    public static readonly (Vector2 A, Vector2 B)[] Breakwater = Foredeck.Breakwater
        .Select(s => (new Vector2((float)s.A.X, (float)s.A.Z), new Vector2((float)s.B.X, (float)s.B.Z))).ToArray();

    public const float WaterGridX0 = (float)Foredeck.GridX0, WaterGridZ0 = (float)Foredeck.GridZ0, WaterCell = (float)Foredeck.Cell;
    public const int WaterGridWidth = Foredeck.GridWidth, WaterGridHeight = Foredeck.GridHeight;

    /// <summary>Ship-local (x, z) of a water-grid cell's centre.</summary>
    public static Vector2 WaterCellCentre(int i, int j)
    {
        var (x, z) = Foredeck.CellCentre(i, j);
        return new Vector2((float)x, (float)z);
    }

    /// <summary>Water-grid cell under a ship-local point, or -1 off the grid.</summary>
    public static int WaterCellAt(Vector3 p) => Foredeck.CellAt(p.X, p.Z);

    /// <summary>Half the width of a bay's hatch cover (0 if the bay carries nothing).</summary>
    public static float HatchHalfWidth(int bay) => (float)Foredeck.HatchHalfWidth(bay);

    // External stair tower behind the house: two lanes, flights run across the ship.
    public const float StairLaneA = 130, StairLaneB = 132.3f, StairBack = 134.6f;
    public const float StairLeftX = 2, StairRightX = 14, LandingWidth = 2;

    /// <summary>Half-breadth of the hull at a given z (ship-local). Parallel midbody aft, elliptical bow forward.</summary>
    public static float HalfWidthAt(float z) => (float)Foredeck.HalfWidthAt(z);

    public static float BayCentreZ(int bay) => (float)Foredeck.BayCentreZ(bay);

    public static float RowCentreX(int row) => (float)Foredeck.RowCentreX(row);

    /// <summary>A stack exists only where it leaves a walkway inside the hull along its whole length.</summary>
    public static bool StackAllowed(int bay, int row) => Foredeck.StackAllowed(bay, row);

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
