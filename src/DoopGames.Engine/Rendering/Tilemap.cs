using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DoopGames;

/// <summary>
/// A grid of tiles cut from one tileset image. Paint it in the Scene view (select the object, pick a tile in the
/// Inspector), or from code with <see cref="SetTile(int, int, int)"/>. Cell (0, 0)'s top-left corner sits at the object's position.
/// Add a <see cref="TilemapCollider2D"/> to make the tiles solid; use a second tilemap without one for decoration.
/// </summary>
[AddComponentMenu("Rendering/Tilemap")]
public sealed class Tilemap : Renderer
{
    private readonly Dictionary<Point, int> _cells = new();
    private Point _tileSize = new(32, 32);

    [AssetPath(AssetKind.Texture), Tooltip("An image made of equal-sized tiles, numbered left-to-right, top-to-bottom from 0.")]
    public string Tileset { get; set; } = "";

    [Tooltip("Size of one tile in the tileset image, in pixels. It's also the size of a grid cell.")]
    public Point TileSize
    {
        get => _tileSize;
        set { _tileSize = new Point(Math.Max(1, value.X), Math.Max(1, value.Y)); Changed(); }
    }

    /// <summary>The painted cells, saved as x, y, tile triples. Use <see cref="SetTile(int, int, int)"/> and <see cref="GetTile(int, int)"/> instead.</summary>
    [HideInInspector]
    public List<int> Tiles
    {
        get
        {
            var list = new List<int>(_cells.Count * 3);
            foreach (var (cell, tile) in _cells.OrderBy(c => c.Key.Y).ThenBy(c => c.Key.X))
            {
                list.Add(cell.X);
                list.Add(cell.Y);
                list.Add(tile);
            }
            return list;
        }
        set
        {
            _cells.Clear();
            if (value != null)
                for (int i = 0; i + 2 < value.Count; i += 3)
                    if (value[i + 2] >= 0) _cells[new Point(value[i], value[i + 1])] = value[i + 2];
            Changed();
        }
    }

    /// <summary>Goes up by one every time a tile changes. Handy for caching.</summary>
    public int Version { get; private set; }

    /// <summary>Number of painted cells.</summary>
    public int Count => _cells.Count;

    /// <summary>All painted cells and their tile numbers.</summary>
    public IEnumerable<KeyValuePair<Point, int>> Cells => _cells;

    /// <summary>The tile number at a cell, or -1 if it's empty.</summary>
    public int GetTile(int x, int y) => _cells.TryGetValue(new Point(x, y), out var t) ? t : -1;
    public int GetTile(Point cell) => GetTile(cell.X, cell.Y);

    /// <summary>Sets a cell to a tile number. -1 empties it.</summary>
    public void SetTile(int x, int y, int tile)
    {
        var p = new Point(x, y);
        if (tile < 0) { if (!_cells.Remove(p)) return; }
        else
        {
            if (_cells.TryGetValue(p, out var old) && old == tile) return;
            _cells[p] = tile;
        }
        Changed();
    }
    public void SetTile(Point cell, int tile) => SetTile(cell.X, cell.Y, tile);

    /// <summary>Fills a rectangle of cells (corners included, in any order) with a tile. -1 erases.</summary>
    public void Fill(Point a, Point b, int tile)
    {
        for (int y = Math.Min(a.Y, b.Y); y <= Math.Max(a.Y, b.Y); y++)
            for (int x = Math.Min(a.X, b.X); x <= Math.Max(a.X, b.X); x++)
                SetTile(x, y, tile);
    }

    public void Clear()
    {
        if (_cells.Count == 0) return;
        _cells.Clear();
        Changed();
    }

    /// <summary>The cell under a world position.</summary>
    public Point WorldToCell(Vector2 world)
    {
        var local = Transform.InverseTransformPoint(world);
        return new Point((int)MathF.Floor(local.X / _tileSize.X), (int)MathF.Floor(local.Y / _tileSize.Y));
    }

    /// <summary>The world position of a cell's centre.</summary>
    public Vector2 CellToWorld(Point cell) => Transform.TransformPoint(CellToLocal(cell) + _tileSize.ToVector2() / 2);

    /// <summary>The top-left corner of a cell, relative to the object.</summary>
    public Vector2 CellToLocal(Point cell) => new(cell.X * _tileSize.X, cell.Y * _tileSize.Y);

    /// <summary>The smallest cell rectangle that holds every painted cell, or null if the map is empty.</summary>
    public Rectangle? CellBounds
    {
        get
        {
            if (_cells.Count == 0) return null;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            foreach (var c in _cells.Keys)
            {
                x0 = Math.Min(x0, c.X); y0 = Math.Min(y0, c.Y);
                x1 = Math.Max(x1, c.X); y1 = Math.Max(y1, c.Y);
            }
            return new Rectangle(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
        }
    }

    /// <summary>Columns and rows in the tileset image (zero if it isn't loaded).</summary>
    public Point GetTilesetGrid()
    {
        var tex = Scene?.Assets?.GetTexture(Tileset);
        return tex == null ? Point.Zero : new Point(Math.Max(1, tex.Width / _tileSize.X), Math.Max(1, tex.Height / _tileSize.Y));
    }

    /// <summary>The part of the tileset image that shows a tile number.</summary>
    public Rectangle GetSourceRect(int tile, int columns) =>
        new(tile % Math.Max(1, columns) * _tileSize.X, tile / Math.Max(1, columns) * _tileSize.Y, _tileSize.X, _tileSize.Y);

    private void Changed()
    {
        Version++;
        GameObject?.GetComponent<TilemapCollider2D>()?.TilesChanged();
    }

    public override void Draw(RenderContext ctx)
    {
        if (_cells.Count == 0) return;
        var tex = Scene?.Assets?.GetTexture(Tileset);
        if (tex == null) return;
        int columns = Math.Max(1, tex.Width / _tileSize.X);
        int count = columns * Math.Max(1, tex.Height / _tileSize.Y);

        // Only draw cells inside the view.
        var visible = VisibleCells(ctx);
        var m = Transform.WorldMatrix;
        var (scale, fx) = SplitFlip(Transform.Scale, false, false);
        float rotation = Transform.RotationRadians;
        var origin = new Vector2((fx & SpriteEffects.FlipHorizontally) != 0 ? _tileSize.X : 0,
                                 (fx & SpriteEffects.FlipVertically) != 0 ? _tileSize.Y : 0);
        var color = DrawColor;
        foreach (var (cell, tile) in _cells)
        {
            if (tile >= count || !visible.Contains(cell)) continue;
            var pos = Vector2.Transform(CellToLocal(cell), m);
            ctx.SpriteBatch.Draw(tex, pos, GetSourceRect(tile, columns), color, rotation, origin, scale, fx, 0f);
        }
    }

    private Rectangle VisibleCells(RenderContext ctx)
    {
        var vp = ctx.GraphicsDevice.Viewport;
        var toLocal = Matrix.Invert(Transform.WorldMatrix * ctx.View);
        Span<Vector2> corners = stackalloc Vector2[4];
        corners[0] = Vector2.Transform(Vector2.Zero, toLocal);
        corners[1] = Vector2.Transform(new Vector2(vp.Width, 0), toLocal);
        corners[2] = Vector2.Transform(new Vector2(vp.Width, vp.Height), toLocal);
        corners[3] = Vector2.Transform(new Vector2(0, vp.Height), toLocal);
        var b = Bounds.FromPoints(corners);
        int x0 = (int)MathF.Floor(b.Min.X / _tileSize.X) - 1, y0 = (int)MathF.Floor(b.Min.Y / _tileSize.Y) - 1;
        int x1 = (int)MathF.Ceiling(b.Max.X / _tileSize.X) + 1, y1 = (int)MathF.Ceiling(b.Max.Y / _tileSize.Y) + 1;
        return new Rectangle(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
    }

    public override Bounds? GetBounds()
    {
        if (CellBounds is not { } r) return null;
        return LocalRectToWorld(CellToLocal(r.Location), CellToLocal(new Point(r.Right, r.Bottom)));
    }
}
