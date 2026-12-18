using DoopGames.Assets;
using Microsoft.Xna.Framework;

namespace DoopGames.Runtime;

/// <summary>
/// A ready-to-run MonoGame <see cref="Game"/> that plays a doopGames project.
/// <para>Use it as-is (the player does), or subclass it and override <see cref="CreateInitialScene"/>
/// to build scenes entirely in code.</para>
/// </summary>
public class DoopGame : Game
{
    private readonly GraphicsDeviceManager _graphics;
    private readonly string _projectDirectory;

    public DoopGame(string projectDirectory)
    {
        _projectDirectory = Path.GetFullPath(projectDirectory);
        Project = DoopProject.IsProjectDirectory(_projectDirectory) ? DoopProject.Load(_projectDirectory) : null;

        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = Project?.WindowWidth ?? 1280,
            PreferredBackBufferHeight = Project?.WindowHeight ?? 720,
            IsFullScreen = Project?.Fullscreen ?? false,
            SynchronizeWithVerticalRetrace = Project?.VSync ?? true,
        };
        Window.AllowUserResizing = Project?.AllowResize ?? true;
        Window.Title = Project?.Name ?? "doopGames";
        IsMouseVisible = true;
        IsFixedTimeStep = false;
    }

    public DoopProject? Project { get; }
    public GameRuntime Runtime { get; private set; } = null!;
    public AssetManager Assets { get; private set; } = null!;

    /// <summary>Override to build the first scene in code instead of loading the project's start scene.</summary>
    protected virtual Scene? CreateInitialScene() => null;

    protected override void LoadContent()
    {
        Assets = new AssetManager(GraphicsDevice, _projectDirectory);
        if (Project != null) ScriptAssemblies.LoadForProject(Project);
        Runtime = new GameRuntime(GraphicsDevice, Assets, Project);

        var scene = CreateInitialScene();
        if (scene != null) Runtime.Start(scene);
        else if (Project != null) Runtime.StartFromFile(Project.StartScene);
        else Log.Error($"No {DoopProject.FileName} found in {_projectDirectory} and no scene was created in code.");
    }

    protected override void Update(GameTime gameTime)
    {
        var vp = GraphicsDevice.Viewport;
        Input.Enabled = IsActive;
        Input.ViewportBounds = new Rectangle(0, 0, vp.Width, vp.Height);
        Input.Update();
        Runtime.Update((float)gameTime.ElapsedGameTime.TotalSeconds, new Vector2(vp.Width, vp.Height));
        if (Runtime.QuitRequested) Exit();
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        var vp = GraphicsDevice.Viewport;
        Runtime.Draw(new Vector2(vp.Width, vp.Height));
        base.Draw(gameTime);
    }

    protected override void UnloadContent()
    {
        Runtime.Dispose();
        Assets.Dispose();
    }
}
