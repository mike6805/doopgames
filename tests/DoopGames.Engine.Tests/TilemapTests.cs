using DoopGames;
using DoopGames.Serialization;
using Microsoft.Xna.Framework;

namespace DoopGames.Tests;

[Collection("Engine")]
public class TilemapTests
{
    [Fact]
    public void Tiles_can_be_set_read_and_cleared()
    {
        var map = new Scene().CreateGameObject("Map").AddComponent<Tilemap>();
        map.SetTile(2, 3, 5);
        map.SetTile(-1, -1, 0);
        Assert.Equal(5, map.GetTile(2, 3));
        Assert.Equal(-1, map.GetTile(0, 0));
        Assert.Equal(new Rectangle(-1, -1, 4, 5), map.CellBounds);
        int v = map.Version;
        map.SetTile(2, 3, 5); // same value: no change
        Assert.Equal(v, map.Version);
        map.SetTile(2, 3, -1);
        Assert.Equal(1, map.Count);
        map.Fill(new Point(0, 0), new Point(2, 1), 7);
        Assert.Equal(7, map.Count);
        map.Clear();
        Assert.Null(map.CellBounds);
    }

    [Fact]
    public void World_positions_map_to_cells()
    {
        var go = new Scene().CreateGameObject("Map");
        go.Transform.Position = new Vector2(100, 50);
        var map = go.AddComponent<Tilemap>();
        map.TileSize = new Point(16, 16);
        Assert.Equal(new Point(0, 0), map.WorldToCell(new Vector2(101, 51)));
        Assert.Equal(new Point(-1, 2), map.WorldToCell(new Vector2(99, 85)));
        Assert.Equal(new Vector2(124, 58), map.CellToWorld(new Point(1, 0)));
        go.Transform.LocalScale = new Vector2(2, 2);
        Assert.Equal(new Point(1, 0), map.WorldToCell(new Vector2(133, 51)));
    }

    [Fact]
    public void Tiles_survive_save_and_load()
    {
        var scene = new Scene();
        var map = scene.CreateGameObject("Map").AddComponent<Tilemap>();
        map.Tileset = "Assets/tiles.png";
        map.SetTile(0, 0, 1);
        map.SetTile(5, -2, 9);
        var copy = SceneSerializer.Deserialize(SceneSerializer.Serialize(scene));
        var loaded = copy.Find("Map")!.GetComponent<Tilemap>()!;
        Assert.Equal("Assets/tiles.png", loaded.Tileset);
        Assert.Equal(2, loaded.Count);
        Assert.Equal(9, loaded.GetTile(5, -2));
    }

    [Fact]
    public void Neighbouring_cells_merge_into_few_rectangles()
    {
        // A floor 10 wide and a 2x3 block on top of it.
        var cells = new List<Point>();
        for (int x = 0; x < 10; x++) cells.Add(new Point(x, 5));
        for (int y = 2; y < 5; y++) { cells.Add(new Point(3, y)); cells.Add(new Point(4, y)); }
        var rects = TilemapCollider2D.MergeCells(cells);
        Assert.Equal(2, rects.Count);
        Assert.Contains(new Rectangle(3, 2, 2, 3), rects);
        Assert.Contains(new Rectangle(0, 5, 10, 1), rects);
        Assert.Equal(cells.Count, rects.Sum(r => r.Width * r.Height));
    }

    [Fact]
    public void Painted_tiles_are_solid_and_erasing_them_removes_the_floor()
    {
        var scene = new Scene();
        var mapGo = scene.CreateGameObject("Map");
        var map = mapGo.AddComponent<Tilemap>();
        mapGo.AddComponent<TilemapCollider2D>();
        map.Fill(new Point(-5, 6), new Point(5, 6), 0); // floor top at y = 6 * 32 = 192

        var ball = scene.CreateGameObject("Ball");
        ball.AddComponent<Rigidbody2D>();
        ball.AddComponent<CircleCollider2D>().Radius = 16;

        scene.Play();
        for (int i = 0; i < 180; i++) scene.Update(1 / 60f);
        Assert.InRange(ball.Transform.Position.Y, 172, 180);

        // Erasing tiles while playing rebuilds the collision.
        map.Clear();
        for (int i = 0; i < 60; i++) scene.Update(1 / 60f);
        Assert.True(ball.Transform.Position.Y > 250, $"ball should fall once the floor is gone, was at {ball.Transform.Position.Y}");
        scene.Stop();
    }
}
