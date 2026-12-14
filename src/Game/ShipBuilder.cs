using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Builds the placeholder ship out of boxes and one extruded hull: a greybox, sized like the real
/// thing, so walking, sight lines and scale can be judged before an artist builds the final ship.
/// Everything is static in ship-local space: the deck never moves under the player's feet
/// (see docs/ARCHITECTURE.md, "The ship is the origin").
/// </summary>
public partial class ShipBuilder : Node3D
{
    private readonly Dictionary<string, StandardMaterial3D> _materials = new();

    /// <summary>Bridge windows: a shader with rain on the glass (see shaders/window_glass.gdshader). BridgeWipers drives it.</summary>
    private readonly ShaderMaterial _windowGlass = new() { Shader = GD.Load<Shader>("res://shaders/window_glass.gdshader") };
    public ShaderMaterial WindowGlass => _windowGlass;

    /// <summary>Exterior surfaces that get darker and glossier in the rain, with their dry colour and roughness.</summary>
    private static readonly string[] Exterior = { "deck", "hatch", "containers", "hull", "house", "rail", "stair", "grating", "bollard", "fitting", "lifeboat", "funnel", "bulwark", "breakwater" };
    private readonly Dictionary<StandardMaterial3D, (Color Albedo, float Roughness)> _dry = new();
    private float _appliedWetness = -1;

    /// <summary>
    /// Rain on the ship: wet steel goes darker and shinier (roughness drops a lot, colour a little).
    /// Cheap: it only touches materials when wetness changes. (The windows are BridgeWipers' business.)
    /// </summary>
    public void SetWeather(float wetness)
    {
        if (Mathf.Abs(wetness - _appliedWetness) < 0.01f) return;
        _appliedWetness = wetness;
        foreach (var name in Exterior)
        {
            if (!_materials.TryGetValue(name, out var m)) continue;
            if (!_dry.TryGetValue(m, out var dry)) _dry[m] = dry = (m.AlbedoColor, m.Roughness);
            m.AlbedoColor = dry.Albedo.Darkened(0.22f * wetness) with { A = dry.Albedo.A };
            // Wet paint goes glossy, not mirror-like: a mirror plus corrugation normals reads as white stripes.
            m.Roughness = Mathf.Lerp(dry.Roughness, Mathf.Max(dry.Roughness * 0.55f, 0.32f), wetness);
        }
    }
    private Node3D _cargoRoot = null!;

    public override void _Ready()
    {
        Name = "Ship";
        BuildHull();
        BuildHouse();
        BuildBridge();
        BuildStairTower();
        BuildDeckFittings();
        BuildLights();
        _cargoRoot = new Node3D { Name = "Cargo" };
        AddChild(_cargoRoot);
    }

    // ---------------------------------------------------------------- materials

    /// <summary>Which materials get a procedural surface, and how many metres one repeat covers. The rest stay clean.</summary>
    private static readonly Dictionary<string, (ProceduralTextures.Kind Kind, float Metres)> Surfaces = new()
    {
        ["containers"] = (ProceduralTextures.Kind.Corrugated, 2.4f),
        ["hull"] = (ProceduralTextures.Kind.Streaks, 14f),
        ["antifouling"] = (ProceduralTextures.Kind.Grime, 10f),
        ["deck"] = (ProceduralTextures.Kind.Plating, 8f),
        ["hatch"] = (ProceduralTextures.Kind.Plating, 6f),
        ["house"] = (ProceduralTextures.Kind.Streaks, 9f),
        ["funnel"] = (ProceduralTextures.Kind.Streaks, 8f),
        ["stair"] = (ProceduralTextures.Kind.Grime, 3f),
        ["grating"] = (ProceduralTextures.Kind.Grime, 3f),
        ["console"] = (ProceduralTextures.Kind.Grime, 2f),
        ["bollard"] = (ProceduralTextures.Kind.Grime, 1.5f),
        ["fitting"] = (ProceduralTextures.Kind.Grime, 2f),
        ["lifeboat"] = (ProceduralTextures.Kind.Grime, 4f),
    };

    private StandardMaterial3D Mat(string name, Color color, float roughness = 0.8f, float metallic = 0, bool vertexColor = false,
        float alpha = 1, Color? emission = null)
    {
        if (_materials.TryGetValue(name, out var m)) return m;
        m = new StandardMaterial3D
        {
            AlbedoColor = new Color(color, alpha),
            Roughness = roughness,
            Metallic = metallic,
            VertexColorUseAsAlbedo = vertexColor,
        };
        if (alpha < 1) m.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
        if (emission is { } e)
        {
            m.EmissionEnabled = true;
            m.Emission = e;
            m.EmissionEnergyMultiplier = 1.2f;
        }
        if (Surfaces.TryGetValue(name, out var surface)) ProceduralTextures.Apply(m, surface.Kind, surface.Metres);
        _materials[name] = m;
        return m;
    }

    // ---------------------------------------------------------------- primitives

    /// <summary>A box with a mesh and (optionally) a collider. Centre and size in ship-local metres.</summary>
    private void Block(Vector3 centre, Vector3 size, Material material, bool collide = true, Node3D? parent = null)
    {
        parent ??= this;
        parent.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = material, Position = centre });
        if (collide) Collider(centre, size, Basis.Identity, parent);
    }

    private void Collider(Vector3 centre, Vector3 size, Basis basis, Node3D? parent = null)
    {
        var body = new StaticBody3D { Transform = new Transform3D(basis, centre) };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        (parent ?? this).AddChild(body);
    }

    /// <summary>Waist-high railing between two points on a deck, 1.1 m tall, collidable.</summary>
    private void Railing(Vector3 a, Vector3 b)
    {
        var mat = Mat("rail", new Color(0.85f, 0.85f, 0.82f), 0.6f, 0.3f);
        var d = b - a;
        float len = new Vector2(d.X, d.Z).Length();
        if (len < 0.05f) return;
        var basis = new Basis(Vector3.Up, Mathf.Atan2(d.X, d.Z));
        var mid = (a + b) / 2;
        foreach (float h in new[] { 0.5f, 1.05f })
            AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.05f, 0.05f, len) },
                MaterialOverride = mat,
                Transform = new Transform3D(basis, mid + Vector3.Up * h),
            });
        for (float s = 0; s <= len; s += 1.5f)
            AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.05f, 1.1f, 0.05f) },
                MaterialOverride = mat,
                Position = a + d * (s / len) + Vector3.Up * 0.55f,
            });
        Collider(mid + Vector3.Up * 0.6f, new Vector3(0.1f, 1.2f, len), basis);
    }

    /// <summary>
    /// An upright plate standing on the line a→b (bottom edge), <paramref name="height"/> tall: bulwarks,
    /// the breakwater. Collides unless told not to.
    /// </summary>
    private void Plate(Vector3 a, Vector3 b, float height, float thickness, Material material, bool collide = true)
    {
        var d = b - a;
        float len = new Vector2(d.X, d.Z).Length();
        if (len < 0.05f) return;
        var basis = new Basis(Vector3.Up, Mathf.Atan2(d.X, d.Z));
        var centre = (a + b) / 2 + Vector3.Up * (height / 2);
        var size = new Vector3(thickness, height, len + thickness);
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = material, Transform = new Transform3D(basis, centre) });
        if (collide) Collider(centre, size, basis);
    }

    /// <summary>
    /// The breakwater: a V of plating ahead of bay 1, point forward, with stays behind it. It's what
    /// stands between a green sea and the front row of boxes.
    /// </summary>
    private void BuildBreakwater()
    {
        float deck = ShipLayout.MainDeck, h = ShipLayout.BreakwaterHeight;
        var plate = Mat("breakwater", new Color(0.8f, 0.82f, 0.8f), 0.75f);
        foreach (var (p, q) in ShipLayout.Breakwater)
        {
            var a = new Vector3(p.X, deck, p.Y);
            var b = new Vector3(q.X, deck, q.Y);
            Plate(a, b, h, 0.25f, plate);
            // Stays: triangular brackets on the aft side, every couple of metres.
            var along = (b - a).Normalized();
            var aft = new Vector3(along.Z, 0, -along.X);
            if (aft.Z < 0) aft = -aft;
            var basis = new Basis(Vector3.Up, Mathf.Atan2(along.X, along.Z));
            float len = (b - a).Length();
            for (float s = 1.2f; s < len - 0.5f; s += 2.4f)
            {
                var foot = a + along * s;
                for (int k = 0; k < 3; k++) // a stepped wedge: tall near the plate, short further aft
                {
                    float hh = h * (0.85f - 0.28f * k);
                    AddChild(new MeshInstance3D
                    {
                        Mesh = new BoxMesh { Size = new Vector3(0.6f, hh, 0.12f) },
                        MaterialOverride = plate,
                        Transform = new Transform3D(basis, foot + aft * (0.45f + 0.55f * k) + Vector3.Up * (hh / 2)),
                    });
                }
            }
        }
    }

    /// <summary>A walkable ramp from a to b (bottom centre points), with visual steps on top.</summary>
    private void Stair(Vector3 a, Vector3 b, float width)
    {
        var d = b - a;
        float run = new Vector2(d.X, d.Z).Length();
        float slope = Mathf.Atan2(d.Y, run);
        float yaw = Mathf.Atan2(d.X, d.Z);
        var basis = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, -slope);
        float len = d.Length();
        // The collider is a smooth ramp: character controllers hate real steps.
        Collider((a + b) / 2 + basis * new Vector3(0, -0.1f, 0), new Vector3(width, 0.2f, len), basis);
        var mat = Mat("stair", new Color(0.35f, 0.37f, 0.38f), 0.9f, 0.4f);
        int steps = Mathf.Max(1, Mathf.RoundToInt(d.Y / 0.2f));
        var yawBasis = new Basis(Vector3.Up, yaw);
        for (int i = 0; i < steps; i++)
        {
            float t = (i + 0.5f) / steps;
            AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(width, 0.04f, run / steps + 0.05f) },
                MaterialOverride = mat,
                Transform = new Transform3D(yawBasis, a + d * t + Vector3.Up * 0.02f),
            });
        }
    }

    /// <summary>Adds one quad, wound so its front face looks along <paramref name="normal"/> (Godot fronts are clockwise).</summary>
    private static void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        void Tri(Vector3 p, Vector3 q, Vector3 r)
        {
            if ((q - p).Cross(r - p).Dot(normal) > 0) (q, r) = (r, q);
            st.SetNormal(normal); st.AddVertex(p);
            st.SetNormal(normal); st.AddVertex(q);
            st.SetNormal(normal); st.AddVertex(r);
        }
        Tri(a, b, c);
        Tri(a, c, d);
    }

    // ---------------------------------------------------------------- hull

    private void BuildHull()
    {
        var outline = ShipLayout.Outline();
        float deck = ShipLayout.MainDeck, keel = ShipLayout.Keel;
        const float bootTop = -1.0f; // antifouling red below, hull colour above

        var bands = new (float Bottom, float Top, StandardMaterial3D Mat)[]
        {
            (keel, bootTop, Mat("antifouling", new Color(0.55f, 0.12f, 0.1f))),
            (bootTop, deck + 1.2f, Mat("hull", new Color(0.09f, 0.16f, 0.27f), 0.6f)),
        };
        foreach (var (bottom, top, mat) in bands)
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            for (int i = 0; i < outline.Count; i++)
            {
                var p = outline[i];
                var q = outline[(i + 1) % outline.Count];
                var outward = new Vector3(q.Y - p.Y, 0, -(q.X - p.X)).Normalized();
                // The outline is convex around midships: an outward normal points away from the origin.
                var mid = new Vector3((p.X + q.X) / 2, 0, (p.Y + q.Y) / 2);
                if (outward.Dot(mid) < 0) outward = -outward;
                Quad(st, new Vector3(p.X, bottom, p.Y), new Vector3(q.X, bottom, q.Y),
                         new Vector3(q.X, top, q.Y), new Vector3(p.X, top, p.Y), outward);
            }
            AddChild(new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = mat, Name = "HullBand" });
        }

        // Deck and bottom plates: fans from the centre (the outline is convex).
        var deckSt = new SurfaceTool();
        deckSt.Begin(Mesh.PrimitiveType.Triangles);
        var centre = new Vector3(0, deck, 0);
        var bottomSt = new SurfaceTool();
        bottomSt.Begin(Mesh.PrimitiveType.Triangles);
        var keelCentre = new Vector3(0, keel, 0);
        for (int i = 0; i < outline.Count; i++)
        {
            var p = outline[i];
            var q = outline[(i + 1) % outline.Count];
            Quad(deckSt, centre, new Vector3(p.X, deck, p.Y), new Vector3(q.X, deck, q.Y), centre, Vector3.Up);
            Quad(bottomSt, keelCentre, new Vector3(p.X, keel, p.Y), new Vector3(q.X, keel, q.Y), keelCentre, Vector3.Down);
        }
        AddChild(new MeshInstance3D { Mesh = deckSt.Commit(), MaterialOverride = Mat("deck", new Color(0.42f, 0.2f, 0.16f), 0.95f), Name = "MainDeck" });
        AddChild(new MeshInstance3D { Mesh = bottomSt.Commit(), MaterialOverride = Mat("antifouling", Colors.Red), Name = "Bottom" });

        // Deck collider: a thin convex slab of the outline.
        var points = new List<Vector3>();
        foreach (var p in outline)
        {
            points.Add(new Vector3(p.X, deck, p.Y));
            points.Add(new Vector3(p.X, deck - 1, p.Y));
        }
        var deckBody = new StaticBody3D { Name = "DeckCollider" };
        deckBody.AddChild(new CollisionShape3D { Shape = new ConvexPolygonShape3D { Points = points.ToArray() } });
        AddChild(deckBody);

        // Rails all the way round, transom included; on the forecastle, a solid bulwark instead.
        var bulwark = Mat("bulwark", new Color(0.72f, 0.74f, 0.72f), 0.8f);
        for (int i = 0; i < outline.Count; i++)
        {
            var p = outline[i];
            var q = outline[(i + 1) % outline.Count];
            var a = new Vector3(p.X * 0.995f, deck, p.Y);
            var b = new Vector3(q.X * 0.995f, deck, q.Y);
            if (p.Y < ShipLayout.ForecastleAft && q.Y < ShipLayout.ForecastleAft)
            {
                Plate(a, b, ShipLayout.BulwarkHeight, 0.2f, bulwark);
                Plate(a + Vector3.Up * ShipLayout.BulwarkHeight, b + Vector3.Up * ShipLayout.BulwarkHeight, 0.08f, 0.35f, bulwark, collide: false);
            }
            else Railing(a, b);
        }
        BuildBreakwater();

        // Hatch covers per bay, leaving 1.2 m cross-deck passages between bays.
        var hatch = Mat("hatch", new Color(0.24f, 0.33f, 0.3f));
        for (int bay = 0; bay < ShipLayout.Bays; bay++)
        {
            float minX = float.MaxValue, maxX = float.MinValue;
            for (int row = 0; row < ShipLayout.Rows; row++)
            {
                if (!ShipLayout.StackAllowed(bay, row)) continue;
                minX = Mathf.Min(minX, ShipLayout.RowCentreX(row) - ShipLayout.BoxWidth / 2);
                maxX = Mathf.Max(maxX, ShipLayout.RowCentreX(row) + ShipLayout.BoxWidth / 2);
            }
            if (minX > maxX) continue;
            float h = ShipLayout.HatchTop - deck;
            Block(new Vector3((minX + maxX) / 2, deck + h / 2, ShipLayout.BayCentreZ(bay)),
                new Vector3(maxX - minX + 0.4f, h, (float)ShipLayout.Hull.BayLength - 1.2f), hatch);
        }
    }

    // ---------------------------------------------------------------- house and bridge

    private void BuildHouse()
    {
        float deck = ShipLayout.MainDeck, top = ShipLayout.BridgeDeck;
        float front = ShipLayout.HouseFront, back = ShipLayout.HouseBack, half = ShipLayout.HouseHalfWidth;
        var white = Mat("house", new Color(0.93f, 0.93f, 0.9f), 0.7f);
        Block(new Vector3(0, (deck + top) / 2, (front + back) / 2), new Vector3(half * 2, top - deck, back - front), white);

        // Window rows on the front and sides, one per deck.
        var glass = Mat("window", new Color(0.08f, 0.12f, 0.16f), 0.1f, 0.2f);
        for (int d = 1; d < ShipLayout.HouseDecks; d++)
        {
            float y = deck + d * ShipLayout.DeckHeight + 1.5f;
            for (float x = -half + 2; x <= half - 2; x += 3.2f)
                Block(new Vector3(x, y, front - 0.03f), new Vector3(1.4f, 1.0f, 0.1f), glass, collide: false);
            for (float z = front + 3; z <= back - 3; z += 4)
            {
                Block(new Vector3(half + 0.03f, y, z), new Vector3(0.1f, 1.0f, 1.4f), glass, collide: false);
                Block(new Vector3(-half - 0.03f, y, z), new Vector3(0.1f, 1.0f, 1.4f), glass, collide: false);
            }
        }

        // Funnel, behind the bridge room.
        var funnel = Mat("funnel", new Color(0.8f, 0.25f, 0.12f), 0.6f);
        Block(new Vector3(0, top + 5, 124.5f), new Vector3(9, 10, 7), funnel);
        Block(new Vector3(0, top + 10.4f, 124.5f), new Vector3(9.2f, 0.8f, 7.2f), Mat("funnelTop", new Color(0.1f, 0.1f, 0.1f)));
    }

    private void BuildBridge()
    {
        float floor = ShipLayout.BridgeDeck, h = ShipLayout.BridgeRoomHeight;
        float front = ShipLayout.HouseFront, back = ShipLayout.BridgeRoomBack, half = ShipLayout.HouseHalfWidth;
        var white = Mat("house", Colors.White);
        var glass = _windowGlass;
        const float sill = 1.0f;

        // Front: bulkhead to the sill, glass above. Glass collides: nobody falls out of the bridge.
        Block(new Vector3(0, floor + sill / 2, front + 0.15f), new Vector3(half * 2, sill, 0.3f), white);
        Block(new Vector3(0, floor + sill + (h - sill) / 2, front + 0.1f), new Vector3(half * 2, h - sill, 0.05f), glass);
        // Mullions.
        for (float x = -half; x <= half; x += 2.67f)
            Block(new Vector3(x, floor + sill + (h - sill) / 2, front + 0.1f), new Vector3(0.12f, h - sill, 0.12f), white, collide: false);

        // Sides: glass with a door gap opening onto each wing.
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * half;
            const float doorFrom = 109.2f, doorTo = 110.8f;
            Block(new Vector3(x, floor + h / 2, (front + doorFrom) / 2), new Vector3(0.3f, h, doorFrom - front), white);
            Block(new Vector3(x, floor + sill / 2, (doorTo + back) / 2), new Vector3(0.3f, sill, back - doorTo), white);
            Block(new Vector3(x, floor + sill + (h - sill) / 2, (doorTo + back) / 2), new Vector3(0.05f, h - sill, back - doorTo), glass);
            Block(new Vector3(x, floor + h - 0.3f, (doorFrom + doorTo) / 2), new Vector3(0.3f, 0.6f, doorTo - doorFrom), white, collide: false);
        }

        // Back wall with a door to the open deck behind the bridge.
        const float backDoorFrom = 8, backDoorTo = 10;
        Block(new Vector3((-half + backDoorFrom) / 2, floor + h / 2, back), new Vector3(backDoorFrom + half, h, 0.3f), white);
        Block(new Vector3((backDoorTo + half) / 2, floor + h / 2, back), new Vector3(half - backDoorTo, h, 0.3f), white);
        Block(new Vector3((backDoorFrom + backDoorTo) / 2, floor + h - 0.3f, back), new Vector3(backDoorTo - backDoorFrom, 0.6f, 0.3f), white, collide: false);

        // Roof (the monkey island), extended over the wings.
        Block(new Vector3(0, floor + h + 0.15f, (front + back) / 2), new Vector3(half * 2 + 0.6f, 0.3f, back - front + 0.6f), white);

        // Wings: cantilevered floors with rails, and navigation lights at the tips.
        foreach (float side in new[] { -1f, 1f })
        {
            float inner = side * half, outer = side * ShipLayout.HalfBeam;
            Block(new Vector3((inner + outer) / 2, floor - 0.15f, (front + ShipLayout.WingBack) / 2),
                new Vector3(Mathf.Abs(outer - inner), 0.3f, ShipLayout.WingBack - front), white);
            Railing(new Vector3(inner, floor, front), new Vector3(outer, floor, front));
            Railing(new Vector3(outer, floor, front), new Vector3(outer, floor, ShipLayout.WingBack));
            Railing(new Vector3(outer, floor, ShipLayout.WingBack), new Vector3(inner, floor, ShipLayout.WingBack));
            var navColor = side > 0 ? new Color(0.1f, 1, 0.2f) : new Color(1, 0.1f, 0.1f); // green starboard, red port
            Block(new Vector3(outer - side * 0.3f, floor + 1.6f, front + 0.5f), new Vector3(0.18f, 0.22f, 0.18f),
                Mat(side > 0 ? "navGreen" : "navRed", navColor, emission: navColor), collide: false);
        }

        // Rails round the open roof behind the bridge room, leaving the stair landing open.
        Railing(new Vector3(half, floor, back), new Vector3(half, floor, ShipLayout.HouseBack));
        Railing(new Vector3(-half, floor, back), new Vector3(-half, floor, ShipLayout.HouseBack));
        Railing(new Vector3(-half, floor, ShipLayout.HouseBack), new Vector3(0, floor, ShipLayout.HouseBack));
        Railing(new Vector3(ShipLayout.StairLeftX, floor, ShipLayout.HouseBack), new Vector3(half, floor, ShipLayout.HouseBack));

        // Consoles: a long front console, the helm stand and a chart table.
        var console = Mat("console", new Color(0.18f, 0.2f, 0.22f), 0.5f, 0.2f);
        Block(new Vector3(0, floor + 0.45f, front + 1.0f), new Vector3(12, 0.9f, 1.0f), console);
        Block(ShipLayout.HelmPosition + new Vector3(0, 0.42f, 0), new Vector3(0.7f, 0.84f, 0.5f), console); // low, so the conning screen shows over it
        Block(new Vector3(-10, floor + 0.5f, 117), new Vector3(3, 1.0f, 2), console);
        // The screens themselves are real instruments: see Instruments/BridgeInstruments.
        // Helm wheel (small, modern).
        AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.16f, OuterRadius = 0.2f },
            MaterialOverride = console,
            Transform = new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2 - 0.5f), ShipLayout.HelmPosition + new Vector3(0, 0.98f, 0.3f)),
        });

        // Mast on the roof with the masthead light.
        Block(new Vector3(0, floor + h + 3.5f, 113), new Vector3(0.3f, 7, 0.3f), white, collide: false);
        Block(new Vector3(0, floor + h + 7.1f, 113), new Vector3(0.35f, 0.35f, 0.35f), Mat("mastLight", Colors.White, emission: new Color(1, 0.95f, 0.8f)), collide: false);
    }

    private void BuildStairTower()
    {
        float deck = ShipLayout.MainDeck, dh = ShipLayout.DeckHeight;
        float laneA = (ShipLayout.StairLaneA + ShipLayout.StairLaneB) / 2, laneB = (ShipLayout.StairLaneB + ShipLayout.StairBack) / 2;
        float laneWidth = ShipLayout.StairLaneB - ShipLayout.StairLaneA - 0.1f;
        float left = ShipLayout.StairLeftX, right = ShipLayout.StairRightX, lw = ShipLayout.LandingWidth;
        var grating = Mat("grating", new Color(0.4f, 0.42f, 0.4f), 0.9f, 0.5f);
        float depth = ShipLayout.StairBack - ShipLayout.StairLaneA;
        float zMid = (ShipLayout.StairLaneA + ShipLayout.StairBack) / 2;

        for (int i = 0; i < ShipLayout.HouseDecks; i++)
        {
            float y0 = deck + i * dh, y1 = y0 + dh;
            bool even = i % 2 == 0;
            float z = even ? laneA : laneB;
            Stair(new Vector3(even ? left : right, y0, z), new Vector3(even ? right : left, y1, z), laneWidth);
            // Landing at the top of this flight.
            float lx = even ? right + lw / 2 : left - lw / 2;
            Block(new Vector3(lx, y1 - 0.1f, zMid), new Vector3(lw, 0.2f, depth), grating);
            // Outer rails: along the back, and at the landing's outer end.
            Railing(new Vector3(left - lw, y1, ShipLayout.StairBack), new Vector3(right + lw, y1, ShipLayout.StairBack));
            float endX = even ? right + lw : left - lw;
            Railing(new Vector3(endX, y1, ShipLayout.StairLaneA), new Vector3(endX, y1, ShipLayout.StairBack));
        }
        Railing(new Vector3(left - lw, deck, ShipLayout.StairBack), new Vector3(right + lw, deck, ShipLayout.StairBack));
        // The top landing only uses lane B: rail off lane A, which drops to the flight below.
        Railing(new Vector3(left, ShipLayout.BridgeDeck, ShipLayout.StairLaneA), new Vector3(left, ShipLayout.BridgeDeck, ShipLayout.StairLaneB));
        // Support posts.
        foreach (float x in new[] { left - lw, right + lw })
            foreach (float zz in new[] { ShipLayout.StairLaneA + 0.1f, ShipLayout.StairBack - 0.1f })
                Block(new Vector3(x, (deck + ShipLayout.BridgeDeck) / 2, zz), new Vector3(0.2f, ShipLayout.BridgeDeck - deck, 0.2f), grating, collide: false);
    }

    private void BuildDeckFittings()
    {
        float deck = ShipLayout.MainDeck;
        var steel = Mat("fitting", new Color(0.2f, 0.22f, 0.2f), 0.7f, 0.5f);
        var yellow = Mat("bollard", new Color(0.85f, 0.7f, 0.1f), 0.7f, 0.3f);
        // Forecastle: windlasses and bollards.
        foreach (float side in new[] { -1f, 1f })
        {
            Block(new Vector3(side * 4, deck + 0.8f, -138), new Vector3(2.5f, 1.6f, 3), steel);
            Block(new Vector3(side * 8, deck + 0.4f, -130), new Vector3(0.8f, 0.8f, 0.8f), yellow);
            // Aft mooring station.
            Block(new Vector3(side * 19, deck + 0.4f, 146), new Vector3(0.8f, 0.8f, 0.8f), yellow);
            Block(new Vector3(side * 10, deck + 0.7f, 145), new Vector3(2.2f, 1.4f, 2.5f), steel);
        }
        // Free-fall lifeboat on its ramp at the stern (decor until boats are playable).
        var orange = Mat("lifeboat", new Color(1f, 0.45f, 0.05f), 0.5f);
        var basis = new Basis(Vector3.Right, Mathf.DegToRad(-30));
        AddChild(new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 1.6f, Height = 10 },
            MaterialOverride = orange,
            Transform = new Transform3D(basis * new Basis(Vector3.Right, Mathf.Pi / 2), new Vector3(-12, deck + 5, 141)),
        });
        Block(new Vector3(-12, deck + 1.6f, 141), new Vector3(3.6f, 3.2f, 7), steel);
    }

    private void BuildLights()
    {
        float deck = ShipLayout.MainDeck;
        // Deck floodlights on the house front, pointing forward and down over the cargo.
        foreach (float x in new[] { -12f, 0f, 12f })
        {
            var spot = new SpotLight3D
            {
                Position = new Vector3(x, ShipLayout.BridgeDeck - 3, ShipLayout.HouseFront - 0.5f),
                SpotRange = 120, SpotAngle = 40, LightEnergy = 4, LightColor = new Color(1, 0.85f, 0.6f),
                ShadowEnabled = false,
            };
            AddChild(spot);
            spot.LookAt(new Vector3(x * 0.5f, deck, 40), Vector3.Up);
        }
        // Dim red night lighting on the bridge.
        AddChild(new OmniLight3D
        {
            Position = new Vector3(0, ShipLayout.BridgeDeck + 2.8f, 114), OmniRange = 9, LightEnergy = 0.35f,
            LightColor = new Color(1, 0.25f, 0.2f), ShadowEnabled = false,
        });
        // Stair tower and aft deck.
        AddChild(new OmniLight3D { Position = new Vector3(8, deck + 12, 133), OmniRange = 25, LightEnergy = 1.2f, LightColor = new Color(1, 0.9f, 0.7f) });
        AddChild(new OmniLight3D { Position = new Vector3(0, deck + 4, 143), OmniRange = 20, LightEnergy = 1.0f, LightColor = new Color(1, 0.9f, 0.7f) });
    }

    // ---------------------------------------------------------------- cargo

    /// <summary>(Re)builds on-deck containers and their colliders from the cargo plan. Hold cargo is not drawn yet.</summary>
    public void BuildCargo(CargoPlan plan)
    {
        foreach (var child in _cargoRoot.GetChildren()) child.QueueFree();
        _stackInstances.Clear();

        var onDeck = plan.All().Where(x => x.Slot.Tier >= plan.HoldTiers).ToList();
        var mesh = new BoxMesh { Size = new Vector3(ShipLayout.BoxWidth - 0.04f, ShipLayout.TierHeight - 0.03f, ShipLayout.BoxLength) };
        var multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = mesh,
            InstanceCount = onDeck.Count,
        };
        for (int i = 0; i < onDeck.Count; i++)
        {
            var (slot, box) = onDeck[i];
            float y = ShipLayout.HatchTop + (slot.Tier - plan.HoldTiers + 0.5f) * ShipLayout.TierHeight;
            var at = new Transform3D(Basis.Identity, new Vector3(ShipLayout.RowCentreX(slot.Row), y, ShipLayout.BayCentreZ(slot.Bay)));
            multi.SetInstanceTransform(i, at);
            if (!_stackInstances.TryGetValue((slot.Bay, slot.Row), out var list)) _stackInstances[(slot.Bay, slot.Row)] = list = new();
            list.Add((i, at));
            multi.SetInstanceColor(i, BoxColour(box).SrgbToLinear()); // authored in sRGB; instance colours are linear
        }
        _deckBoxes = multi;
        _cargoRoot.AddChild(new MultiMeshInstance3D
        {
            Multimesh = multi,
            MaterialOverride = Mat("containers", Colors.White, 0.75f, 0.2f, vertexColor: true),
            Name = "DeckContainers",
        });

        // One collider per stack.
        for (int bay = 0; bay < plan.Bays; bay++)
            for (int row = 0; row < plan.Rows; row++)
            {
                int tiers = plan.Stack(bay, row).Count - plan.HoldTiers;
                if (tiers <= 0) continue;
                float hgt = tiers * ShipLayout.TierHeight;
                Collider(new Vector3(ShipLayout.RowCentreX(row), ShipLayout.HatchTop + hgt / 2, ShipLayout.BayCentreZ(bay)),
                    new Vector3(ShipLayout.BoxWidth, hgt, ShipLayout.BoxLength), Basis.Identity, _cargoRoot);
            }
    }

    private MultiMesh? _deckBoxes;
    private readonly Dictionary<(int Bay, int Row), List<(int Index, Transform3D At)>> _stackInstances = new();

    /// <summary>Lean a deck stack by <paramref name="angle"/> radians about the foot of the stack (+ = top to port), for working lashings.</summary>
    public void LeanStack(int bay, int row, float angle)
    {
        if (_deckBoxes is null || !_stackInstances.TryGetValue((bay, row), out var boxes)) return;
        var foot = new Vector3(ShipLayout.RowCentreX(row), ShipLayout.HatchTop, ShipLayout.BayCentreZ(bay));
        var lean = new Transform3D(Basis.Identity, foot) * new Transform3D(new Basis(Vector3.Back, angle), Vector3.Zero) * new Transform3D(Basis.Identity, -foot);
        foreach (var (index, at) in boxes) _deckBoxes.SetInstanceTransform(index, lean * at);
    }

    private static readonly Color[] LineColours =
    {
        new(0.12f, 0.36f, 0.62f), new(0.75f, 0.2f, 0.12f), new(0.2f, 0.45f, 0.25f), new(0.85f, 0.55f, 0.1f),
        new(0.45f, 0.45f, 0.48f), new(0.55f, 0.15f, 0.35f), new(0.1f, 0.5f, 0.55f), new(0.6f, 0.35f, 0.2f),
    };

    public static Color BoxColour(Box box)
    {
        if (box.Reefer) return new Color(0.92f, 0.93f, 0.95f);
        int h = 17;
        foreach (char c in box.Id) h = h * 31 + c;
        var baseColour = LineColours[(int)((uint)h % LineColours.Length)];
        float shade = 0.85f + ((uint)h >> 8) % 30 / 100f; // weathering
        return new Color(baseColour.R * shade, baseColour.G * shade, baseColour.B * shade);
    }
}
