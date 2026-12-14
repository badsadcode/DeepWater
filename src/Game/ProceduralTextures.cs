using Godot;

namespace DeepWater.Game;

/// <summary>
/// Small, tileable textures made in code: grime, corrugated container steel, rust-streaked hull plate,
/// welded deck plating. Deliberately low resolution and point-sampled. They're multiplied with the
/// material's own colour (and with per-container instance colours), so they're mostly greys around 1.
///
/// Applied with object-space triplanar mapping, so the greybox meshes need no UVs.
/// Deterministic: same pixels every run, no files to keep in sync.
/// </summary>
public static class ProceduralTextures
{
    public enum Kind { Grime, Corrugated, Streaks, Plating }

    private static readonly Dictionary<Kind, (Texture2D Albedo, Texture2D? Normal)> Cache = new();

    /// <summary>Give a material a procedural surface. One texture repeat covers <paramref name="metres"/>.</summary>
    public static void Apply(StandardMaterial3D material, Kind kind, float metres, float normalStrength = 1)
    {
        var (albedo, normal) = Get(kind);
        material.AlbedoTexture = albedo;
        material.Uv1Triplanar = true;
        material.Uv1TriplanarSharpness = 4;
        material.Uv1Scale = Vector3.One / metres;
        material.TextureFilter = BaseMaterial3D.TextureFilterEnum.NearestWithMipmaps;
        if (normal is not null)
        {
            material.NormalEnabled = true;
            material.NormalTexture = normal;
            material.NormalScale = normalStrength;
        }
    }

    public static (Texture2D Albedo, Texture2D? Normal) Get(Kind kind)
    {
        if (Cache.TryGetValue(kind, out var hit)) return hit;
        var made = kind switch
        {
            Kind.Grime => Make(128, 101, (x, y, n) => (Grey(0.8f + 0.2f * n.Fbm(x, y, 8, 4) - Spots(n, x, y)), 0)),
            Kind.Corrugated => Make(64, 202, Corrugated),
            Kind.Streaks => Make(128, 303, Streaks),
            Kind.Plating => Make(128, 404, Plating),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        Cache[kind] = made;
        return made;
    }

    // ---- patterns: each returns (albedo multiplier, height in 0..1 for the normal map)

    private static (Color, float) Corrugated(int x, int y, Noise n)
    {
        // 8 trapezoid ribs across 64 px; the ribs run vertically on a container's sides and ends.
        float u = (x % 8) / 8f;
        float rib = Mathf.Clamp(Mathf.Abs(u - 0.5f) * 4 - 0.5f, 0, 1); // 0 on the flat crest, 1 in the valley
        float shade = 0.92f + 0.08f * (1 - rib);
        float dirt = 0.82f + 0.18f * n.Fbm(x, y, 16, 3) - 0.25f * rib * n.Fbm(x + 50, y * 2, 8, 2); // grime collects in the valleys
        // Occasional dents and scrapes: shipping is hard on boxes.
        float scrape = n.Value(x / 4f, y / 2f, 16) > 0.9f ? 0.75f : 1f;
        return (Grey(shade * dirt * scrape), 1 - rib);
    }

    private static (Color, float) Streaks(int x, int y, Noise n)
    {
        // Rust weeping down from fittings: thin vertical streaks, strongest at the top, fading downwards.
        float column = n.Value(x / 2f, 0, 64);
        float start = n.Value(x / 2f, 7, 64);
        float fall = ((y / 128f) - start + 1) % 1;
        float streak = column > 0.72f ? Mathf.Clamp(1 - fall * 2.2f, 0, 1) * (column - 0.72f) * 3.6f : 0;
        float grime = 0.86f + 0.14f * n.Fbm(x, y, 16, 4);
        var rust = new Color(1.0f, 0.62f, 0.42f);
        var c = Colors.White.Lerp(rust, streak * 0.85f) * grime;
        // Faint horizontal plate seams every 32 px.
        float seam = y % 32 == 0 ? 0.8f : 1;
        return (c * seam, y % 32 == 0 ? 0 : 0.5f);
    }

    private static (Color, float) Plating(int x, int y, Noise n)
    {
        // 2 × 4 plates per tile, each a slightly different tone, welded seams between them.
        int px = x / 64, py = y / 32;
        bool seam = x % 64 == 0 || y % 32 == 0;
        float tone = 0.88f + 0.12f * n.Value(px * 13 + py * 7, 3, 1000);
        float grime = 0.8f + 0.2f * n.Fbm(x, y, 16, 4) - Spots(n, x, y);
        float c = seam ? 0.62f : tone * grime;
        float height = seam ? 0.2f : 0.5f + 0.1f * n.Fbm(x + 9, y + 9, 32, 2);
        return (Grey(c), height);
    }

    private static float Spots(Noise n, int x, int y) => n.Value(x / 6f, y / 6f, 128) > 0.86f ? 0.12f : 0;

    private static Color Grey(float v) => new(v, v, v);

    // ---- image building

    private static (Texture2D, Texture2D?) Make(int size, ulong seed, Func<int, int, Noise, (Color Albedo, float Height)> pattern)
    {
        var noise = new Noise(seed, size);
        var albedo = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
        var height = new float[size, size];
        float minH = float.MaxValue, maxH = float.MinValue;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var (c, h) = pattern(x, y, noise);
            albedo.SetPixel(x, y, c.Clamp());
            height[x, y] = h;
            minH = Math.Min(minH, h);
            maxH = Math.Max(maxH, h);
        }
        albedo.GenerateMipmaps();

        Texture2D? normalTexture = null;
        if (maxH - minH > 0.01f)
        {
            var normal = Image.CreateEmpty(size, size, false, Image.Format.Rgb8);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                // Central differences with wrap-around, so the normal map tiles too.
                float dx = height[(x + 1) % size, y] - height[(x + size - 1) % size, y];
                float dy = height[x, (y + 1) % size] - height[x, (y + size - 1) % size];
                var nrm = new Vector3(-dx * 2, dy * 2, 1).Normalized(); // OpenGL-style green (Godot's convention)
                normal.SetPixel(x, y, new Color(nrm.X * 0.5f + 0.5f, nrm.Y * 0.5f + 0.5f, nrm.Z * 0.5f + 0.5f));
            }
            normal.GenerateMipmaps();
            normalTexture = ImageTexture.CreateFromImage(normal);
        }
        return (ImageTexture.CreateFromImage(albedo), normalTexture);
    }

    /// <summary>Tileable value noise: lattice hashes wrap at the texture's period.</summary>
    private sealed class Noise
    {
        private readonly ulong _seed;
        private readonly int _size;

        public Noise(ulong seed, int size)
        {
            _seed = seed;
            _size = size;
        }

        private float Hash(int x, int y, int period)
        {
            x = ((x % period) + period) % period;
            y = ((y % period) + period) % period;
            ulong h = _seed * 0x9E3779B97F4A7C15UL ^ (ulong)x * 0xBF58476D1CE4E5B9UL ^ (ulong)y * 0x94D049BB133111EBUL;
            h ^= h >> 31;
            h *= 0xD6E8FEB86659FD93UL;
            h ^= h >> 32;
            return (h & 0xFFFFFF) / (float)0xFFFFFF;
        }

        /// <summary>Smooth value noise at (x, y) in cell units, tiling every <paramref name="period"/> cells.</summary>
        public float Value(float x, float y, int period)
        {
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);
            float a = Hash(x0, y0, period), b = Hash(x0 + 1, y0, period);
            float c = Hash(x0, y0 + 1, period), d = Hash(x0 + 1, y0 + 1, period);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        /// <summary>Fractal noise in pixel coordinates; the first octave has <paramref name="cells"/> cells across the tile.</summary>
        public float Fbm(int px, int py, int cells, int octaves)
        {
            float sum = 0, amp = 0.5f, norm = 0;
            for (int o = 0; o < octaves; o++)
            {
                float scale = cells / (float)_size;
                sum += amp * Value(px * scale, py * scale, cells);
                norm += amp;
                amp *= 0.5f;
                cells *= 2;
            }
            return sum / norm;
        }
    }
}
