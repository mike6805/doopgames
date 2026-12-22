using DoopGames;
using Microsoft.Xna.Framework;

namespace DoopGames.Tests;

[Collection("Engine")] // the engine has static state (Time, Log), so don't run these in parallel
public class CoreTests
{
    [Fact]
    public void Lifecycle_runs_in_order()
    {
        LifecycleRecorder.Calls.Clear();
        var scene = new Scene();
        var go = scene.CreateGameObject("A");
        go.AddComponent<LifecycleRecorder>().Label = "a";

        scene.Play();
        scene.Update(0.016f);
        scene.Update(0.016f);
        go.Destroy();
        Assert.Contains("a:Update", LifecycleRecorder.Calls);
        scene.Update(0.016f); // destroy happens at end of frame
        Assert.Equal(new[] { "a:Awake", "a:OnEnable", "a:Start", "a:Update", "a:Update", "a:Update", "a:OnDisable", "a:OnDestroy" }, LifecycleRecorder.Calls);
        Assert.True(go.IsDestroyed);
        Assert.Empty(scene.AllObjects);
    }

    [Fact]
    public void Disabling_calls_OnDisable_and_stops_updates()
    {
        LifecycleRecorder.Calls.Clear();
        var scene = new Scene();
        var parent = scene.CreateGameObject("P");
        var child = scene.CreateGameObject("C", parent);
        child.AddComponent<LifecycleRecorder>().Label = "c";
        scene.Play();
        scene.Update(0.016f);
        LifecycleRecorder.Calls.Clear();

        parent.Active = false; // deactivating a parent deactivates the child
        scene.Update(0.016f);
        Assert.Equal(new[] { "c:OnDisable" }, LifecycleRecorder.Calls);

        parent.Active = true;
        scene.Update(0.016f);
        Assert.Equal(new[] { "c:OnDisable", "c:OnEnable", "c:Update" }, LifecycleRecorder.Calls);
    }

    [Fact]
    public void Edit_mode_does_not_run_scripts()
    {
        LifecycleRecorder.Calls.Clear();
        var scene = new Scene();
        scene.CreateGameObject().AddComponent<LifecycleRecorder>();
        scene.Update(0.016f);
        scene.EditorUpdate(0.016f);
        Assert.Empty(LifecycleRecorder.Calls);
    }

    [Fact]
    public void Exceptions_in_scripts_are_logged_not_thrown()
    {
        var scene = new Scene();
        scene.CreateGameObject("Bad").AddComponent<Thrower>();
        scene.Play();
        int before = Log.Entries.Count(e => e.Level == LogLevel.Error);
        scene.Update(0.016f);
        Assert.True(Log.Entries.Count(e => e.Level == LogLevel.Error) > before);
    }

    [Fact]
    public void Child_transforms_follow_parent()
    {
        var scene = new Scene();
        var parent = scene.CreateGameObject("P");
        var child = scene.CreateGameObject("C", parent);
        child.Transform.LocalPosition = new Vector2(10, 0);
        parent.Transform.Position = new Vector2(100, 100);
        parent.Transform.Rotation = 90;
        parent.Transform.LocalScale = new Vector2(2, 2);

        var p = child.Transform.Position;
        Assert.Equal(100, p.X, 3);
        Assert.Equal(120, p.Y, 3); // rotated 90° clockwise (+Y down), scaled by 2
        Assert.Equal(90, child.Transform.Rotation, 3);

        // Re-parenting keeps the world position by default.
        child.Transform.SetParent(null);
        Assert.Equal(120, child.Transform.Position.Y, 3);
        Assert.Contains(child, scene.RootObjects);
    }

    [Fact]
    public void RequireComponent_adds_dependencies()
    {
        var go = new Scene().CreateGameObject();
        go.AddComponent<Behaviours.PlatformerController>();
        Assert.NotNull(go.GetComponent<Rigidbody2D>());
        Assert.Throws<InvalidOperationException>(() => go.AddComponent<Rigidbody2D>()); // DisallowMultiple
    }

    [Fact]
    public void Cannot_parent_to_own_child()
    {
        var scene = new Scene();
        var a = scene.CreateGameObject("A");
        var b = scene.CreateGameObject("B", a);
        Assert.Throws<InvalidOperationException>(() => a.Transform.SetParent(b.Transform));
    }
}

public class TextTests
{
    [Fact]
    public void Built_in_font_measures_text_without_a_graphics_device()
    {
        using var assets = new DoopGames.Assets.AssetManager(null, Path.GetTempPath());
        var font = assets.GetFont("").GetFont(32);
        var one = font.MeasureString("Hello");
        var two = font.MeasureString("Hello Hello");
        Assert.True(one.X > 20 && one.Y > 10, one.ToString());
        Assert.True(two.X > one.X * 1.8f);
        // A missing font file falls back to the built-in one.
        Assert.Same(assets.GetFont(""), assets.GetFont("Fonts/missing.ttf"));
    }
}

public class ScreenTests
{
    [Theory]
    [InlineData(1920, 1080, 1280, 720, 0, 0, 1920, 1080)]   // same shape: fills
    [InlineData(1280, 800, 1280, 720, 0, 40, 1280, 720)]    // 16:10 handheld: bars top and bottom
    [InlineData(2560, 1080, 1280, 720, 320, 0, 1920, 1080)] // ultrawide: bars left and right
    [InlineData(1000, 1000, 960, 540, 0, 219, 1000, 562)]
    public void Letterbox_keeps_the_shape_and_centres(int w, int h, int aw, int ah, int x, int y, int rw, int rh) =>
        Assert.Equal(new Microsoft.Xna.Framework.Rectangle(x, y, rw, rh), Screen.Letterbox(new Point(w, h), aw, ah));

    [Fact]
    public void Display_choices_are_remembered()
    {
        var path = Path.Combine(Path.GetTempPath(), "doop-display-" + Guid.NewGuid().ToString("N"), "display.json");
        try
        {
            Assert.Null(DisplayPreferences.Load(path).Fullscreen); // nothing saved yet: use the project's setting
            new DisplayPreferences { Fullscreen = true, WindowWidth = 1600, WindowHeight = 900 }.Save(path);
            var loaded = DisplayPreferences.Load(path);
            Assert.True(loaded.Fullscreen);
            Assert.Equal(1600, loaded.WindowWidth);
            Assert.EndsWith(Path.Combine("doopGames", "games", "My Game_ 2", "display.json"), DisplayPreferences.PathFor("My Game: 2"));
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(path)!, true); } catch { } }
    }

    [Fact]
    public void Screen_does_nothing_without_a_game_window()
    {
        Screen.IsFullscreen = true; // e.g. in the editor
        Assert.False(Screen.IsFullscreen);
        Assert.Equal(Point.Zero, Screen.Size);
    }
}
