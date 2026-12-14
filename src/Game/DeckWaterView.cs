using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// Draws <see cref="ShipController.DeckWater"/>: a grid mesh with one vertex per cell, lifted by
/// shaders/deck_water.gdshader from a small float texture rewritten each frame there's water about.
/// Lives in ship space at main-deck height. Hidden whenever the foredeck is dry.
/// </summary>
public partial class DeckWaterView : MeshInstance3D
{
    private ShipController _ship = null!;
    private Image _image = null!;
    private ImageTexture _texture = null!;
    private float[] _texels = null!;
    private byte[] _bytes = null!;

    public void Bind(ShipController ship) => _ship = ship;

    public override void _Ready()
    {
        Name = "DeckWater";
        var w = _ship.DeckWater;
        Position = new Vector3(0, ShipLayout.MainDeck + 0.02f, 0);
        Mesh = Grid(w.Width, w.Height);
        CastShadow = ShadowCastingSetting.Off;
        // The vertex shader moves things up to a few metres: tell the culler.
        CustomAabb = new Aabb(new Vector3(ShipLayout.WaterGridX0, -1, ShipLayout.WaterGridZ0),
            new Vector3(w.Width * ShipLayout.WaterCell, 8, w.Height * ShipLayout.WaterCell));

        _texels = new float[w.Width * w.Height * 4];
        _bytes = new byte[_texels.Length * 4];
        _image = Image.CreateEmpty(w.Width, w.Height, false, Image.Format.Rgbaf);
        _texture = ImageTexture.CreateFromImage(_image);
        MaterialOverride = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://shaders/deck_water.gdshader"),
        };
        ((ShaderMaterial)MaterialOverride).SetShaderParameter("water", _texture);
        ((ShaderMaterial)MaterialOverride).SetShaderParameter("cell", ShipLayout.WaterCell);
        Visible = false;
    }

    public override void _Process(double delta)
    {
        var w = _ship.DeckWater;
        bool any = false;
        for (int c = 0; c < w.Depth.Length; c++)
        {
            float height = 0, draw = 0;
            switch (w.Kind[c])
            {
                case DeckWater.CellKind.Deck when w.Depth[c] > 0.01:
                    height = (float)(w.Bed[c] + w.Depth[c]); // over the breakwater: on top of it
                    draw = 1;
                    break;
                case DeckWater.CellKind.Sea when w.SeaLevel[c] > w.Sill[c] - 0.1 && w.SeaLevel[c] < 20:
                    height = (float)w.SeaLevel[c]; // pouring in over the bulwark
                    draw = 1;
                    break;
            }
            any |= draw > 0;
            _texels[c * 4] = height;
            _texels[c * 4 + 1] = (float)w.Speed[c];
            _texels[c * 4 + 2] = draw;
            _texels[c * 4 + 3] = 0;
        }
        Visible = any;
        if (!any) return;
        Smooth(w);
        Buffer.BlockCopy(_texels, 0, _bytes, 0, _bytes.Length);
        _image.SetData(w.Width, w.Height, false, Image.Format.Rgbaf, _bytes);
        _texture.Update(_image);
    }

    /// <summary>
    /// The sea cells pouring in sit along a staircase (the hull edge is diagonal on a square grid), so on
    /// their own they draw as a row of spikes. Lift the dry sea cells within two of them to just under them, falling away with distance,
    /// and the spikes join up into one sheet coming over the bulwark.
    /// </summary>
    private void Smooth(DeckWater w)
    {
        for (int j = 0; j < w.Height; j++)
            for (int i = 0; i < w.Width; i++)
            {
                int c = w.Index(i, j);
                if (w.Kind[c] != DeckWater.CellKind.Sea || _texels[c * 4 + 2] > 0) continue;
                float best = 0;
                for (int dj = -2; dj <= 2; dj++)
                    for (int di = -2; di <= 2; di++)
                    {
                        int ni = i + di, nj = j + dj;
                        if (ni < 0 || nj < 0 || ni >= w.Width || nj >= w.Height) continue;
                        int n = w.Index(ni, nj);
                        float falloff = 0.2f * Mathf.Sqrt(di * di + dj * dj);
                        if (w.Kind[n] == DeckWater.CellKind.Sea && w.SeaLevel[n] > w.Sill[n] - 0.1 && w.SeaLevel[n] < 20)
                            best = Mathf.Max(best, (float)w.SeaLevel[n] - falloff);
                    }
                if (best <= 0) continue;
                _texels[c * 4] = best;
                _texels[c * 4 + 2] = 0.75f; // drawn (the shader tests > 0.5), but not a source for the next cell
            }
    }

    /// <summary>A flat grid, one vertex per cell centre, with the cell index in UV for the shader.</summary>
    private static ArrayMesh Grid(int width, int height)
    {
        var verts = new Vector3[width * height];
        var uvs = new Vector2[width * height];
        for (int j = 0; j < height; j++)
            for (int i = 0; i < width; i++)
            {
                var p = ShipLayout.WaterCellCentre(i, j);
                verts[j * width + i] = new Vector3(p.X, 0, p.Y);
                uvs[j * width + i] = new Vector2(i, j);
            }
        var indices = new List<int>();
        for (int j = 0; j < height - 1; j++)
            for (int i = 0; i < width - 1; i++)
            {
                int a = j * width + i, b = a + 1, c = a + width, d = c + 1;
                indices.AddRange(new[] { a, b, c, b, d, c });
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Normal] = Enumerable.Repeat(Vector3.Up, verts.Length).ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
