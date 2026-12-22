using DoopGames.Assets;
using DoopGames.Rendering;
using DoopGames.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DoopGames.Runtime;

/// <summary>
/// Runs a playing scene: input, update, scene switching and drawing through the main camera.
/// Shared by the standalone player and the editor's Play mode, so both behave identically.
/// </summary>
public sealed class GameRuntime : ISceneHost, IDisposable
{
    private string? _pendingScene;

    public GameRuntime(GraphicsDevice graphicsDevice, AssetManager assets, DoopProject? project)
    {
        GraphicsDevice = graphicsDevice;
        Assets = assets;
        Project = project;
        SpriteBatch = new SpriteBatch(graphicsDevice);
        Audio.Music.Assets = assets;
    }

    public GraphicsDevice GraphicsDevice { get; }
    public SpriteBatch SpriteBatch { get; }
    public AssetManager Assets { get; }
    public DoopProject? Project { get; }
    public Scene? Scene { get; private set; }
    public string? ScenePath { get; private set; }
    public bool QuitRequested { get; private set; }
    public bool Paused { get; set; }
    public bool ShowGizmos { get; set; }

    /// <summary>When set, every frame is recorded so the game can be rewound (the editor's timeline). Off in builds.</summary>
    public SnapshotRecorder? Recorder { get; set; }

    /// <summary>Raised after a new scene starts (e.g. so the editor can refresh its hierarchy).</summary>
    public event Action<Scene>? SceneStarted;

    /// <summary>Starts playing an in-memory scene.</summary>
    public void Start(Scene scene, string? path = null)
    {
        Scene?.Stop();
        Scene = scene;
        ScenePath = path;
        scene.Assets = Assets;
        scene.Host = this;
        scene.FixedTimestep = Project?.FixedTimestep ?? false;
        Time.FixedDeltaTime = 1f / Math.Clamp(Project?.StepsPerSecond ?? 60, 10, 1000);
        Input.StepMode = scene.FixedTimestep;
        scene.Play();
        Recorder?.Clear(); // snapshots belong to the old scene
        SceneStarted?.Invoke(scene);
    }

    public void StartFromFile(string relativePath)
    {
        var full = Project?.ToFull(relativePath) ?? Path.GetFullPath(relativePath);
        Start(SceneSerializer.Load(full), relativePath);
    }

    /// <summary>Switches scene at the end of the current frame.</summary>
    public void LoadScene(string path) => _pendingScene = path;

    public void Quit() => QuitRequested = true;

    /// <summary>Advances one frame. Call <see cref="Input.Update"/> before this.</summary>
    public void Update(float deltaSeconds, Vector2 viewportSize)
    {
        if (Scene == null) return;
        var cam = Camera.FindMain(Scene);
        Input.ScreenToWorld = cam != null ? p => cam.ScreenToWorld(p, viewportSize) : null;

        // Music runs on real time, and pauses with the game.
        if (Paused != Audio.Music.IsPaused) { if (Paused) Audio.Music.Pause(); else Audio.Music.Resume(); }
        Audio.Music.Update(deltaSeconds);
        if (!Paused)
        {
            Scene.Update(deltaSeconds);
            if (_pendingScene == null) Recorder?.Record(Scene);
        }
        if (_pendingScene != null)
        {
            var next = _pendingScene;
            _pendingScene = null;
            try { StartFromFile(next); }
            catch (Exception ex) { Log.Exception(ex, $"Loading scene {next}"); }
        }
    }

    /// <summary>Runs exactly one frame at the fixed timestep (the editor's "Step" button).</summary>
    public void Step(Vector2 viewportSize)
    {
        bool was = Paused;
        Paused = false;
        Update(Time.FixedDeltaTime, viewportSize);
        Paused = was;
    }

    /// <summary>Draws into the current render target, which should be <paramref name="viewportSize"/> big.</summary>
    public void Draw(Vector2 viewportSize)
    {
        if (Scene == null) { GraphicsDevice.Clear(Color.Black); return; }
        Scene.BeginBlendedDraw();
        try
        {
            SceneRenderer.DrawGame(Scene, GraphicsDevice, SpriteBatch, viewportSize, Project?.PixelArt ?? false,
                ShowGizmos || (Project?.ShowGizmosInGame ?? false));
        }
        finally { Scene.EndBlendedDraw(); }
    }

    public void Stop()
    {
        Scene?.Stop();
        Scene = null;
        Input.StepMode = false;
        Time.FixedDeltaTime = 1f / 60f;
        Audio.Music.StopAll();
    }

    public void Dispose()
    {
        Stop();
        SpriteBatch.Dispose();
    }
}
