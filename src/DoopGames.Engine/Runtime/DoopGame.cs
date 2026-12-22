using DoopGames.Assets;
using DoopGames.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace DoopGames.Runtime;

/// <summary>
/// A ready-to-run MonoGame <see cref="Game"/> that plays a doopGames project.
/// <para>Use it as-is (the player does), or subclass it and override <see cref="CreateInitialScene"/>
/// to build scenes entirely in code.</para>
/// <para>Fullscreen is borderless at the display's own resolution (no display mode switch), the game keeps its shape
/// with black bars if <see cref="DoopProject.KeepAspectRatio"/> is on, F11 / Alt+Enter toggle fullscreen, and the
/// player's choice is remembered between runs.</para>
/// </summary>
public class DoopGame : Game, IScreenHost
{
    private readonly GraphicsDeviceManager _graphics;
    private readonly string _projectDirectory;
    private readonly string _preferencesPath;
    private readonly DisplayPreferences _preferences;
    private Point _windowSize;
    private bool _resizing;
    private SpriteBatch? _barsBatch;
    private readonly bool _startFullscreen;

    /// <param name="projectDirectory">The folder holding project.doop.</param>
    /// <param name="fullscreen">Force fullscreen (true) or a window (false) for this run; null = the player's last choice,
    /// else the project's setting.</param>
    public DoopGame(string projectDirectory, bool? fullscreen = null)
    {
        _projectDirectory = Path.GetFullPath(projectDirectory);
        Project = DoopProject.IsProjectDirectory(_projectDirectory) ? DoopProject.Load(_projectDirectory) : null;

        _preferencesPath = DisplayPreferences.PathFor(Project?.Name ?? "doopGames");
        _preferences = DisplayPreferences.Load(_preferencesPath);
        _windowSize = _preferences.WindowWidth >= 160 && _preferences.WindowHeight >= 120
            ? new Point(_preferences.WindowWidth, _preferences.WindowHeight)
            : new Point(Project?.WindowWidth ?? 1280, Project?.WindowHeight ?? 720);
        _startFullscreen = fullscreen ?? _preferences.Fullscreen ?? Project?.Fullscreen ?? false;

        // Start in a window: the display's real resolution is only known once the graphics system is up,
        // so going fullscreen happens in Initialize.
        _graphics = new GraphicsDeviceManager(this)
        {
            // Borderless fullscreen: keep the desktop's display mode instead of switching the monitor to the game's size.
            HardwareModeSwitch = false,
            PreferredBackBufferWidth = _windowSize.X,
            PreferredBackBufferHeight = _windowSize.Y,
            SynchronizeWithVerticalRetrace = Project?.VSync ?? true,
        };
        Window.AllowUserResizing = Project?.AllowResize ?? true;
        Window.Title = Project?.Name ?? "doopGames";
        Window.ClientSizeChanged += OnClientSizeChanged;
        IsMouseVisible = true;
        IsFixedTimeStep = false;
        Screen.SetHost(this);
    }

    public DoopProject? Project { get; }
    public GameRuntime Runtime { get; private set; } = null!;
    public AssetManager Assets { get; private set; } = null!;

    /// <summary>Override to build the first scene in code instead of loading the project's start scene.</summary>
    protected virtual Scene? CreateInitialScene() => null;

    // ---- screen -----------------------------------------------------------------------

    public bool IsFullscreen => _graphics.IsFullScreen;

    public Point Size => new(GraphicsDevice?.PresentationParameters.BackBufferWidth ?? _graphics.PreferredBackBufferWidth,
                             GraphicsDevice?.PresentationParameters.BackBufferHeight ?? _graphics.PreferredBackBufferHeight);

    public Rectangle GameArea => Project is { KeepAspectRatio: true } p
        ? Screen.Letterbox(Size, p.WindowWidth, p.WindowHeight)
        : new Rectangle(Point.Zero, Size);

    /// <summary>The display's resolution (what borderless fullscreen uses). Valid once the game has initialized.</summary>
    private Point DisplaySize
    {
        get
        {
            var mode = (GraphicsDevice?.Adapter ?? GraphicsAdapter.DefaultAdapter).CurrentDisplayMode;
            return mode.Width > 0 && mode.Height > 0 ? new Point(mode.Width, mode.Height) : new Point(1280, 720);
        }
    }

    public void SetFullscreen(bool fullscreen) => SetFullscreen(fullscreen, remember: true);

    private void SetFullscreen(bool fullscreen, bool remember)
    {
        if (fullscreen == _graphics.IsFullScreen) return;
        if (fullscreen) _windowSize = Window.ClientBounds.Size; // to come back to
        var size = fullscreen ? DisplaySize : _windowSize;
        _resizing = true;
        try
        {
            _graphics.IsFullScreen = fullscreen;
            _graphics.PreferredBackBufferWidth = size.X;
            _graphics.PreferredBackBufferHeight = size.Y;
            _graphics.ApplyChanges();
        }
        finally { _resizing = false; }
        IsMouseVisible = !(fullscreen && (Project?.HideMouseInFullscreen ?? true));
        if (!remember) return;
        _preferences.Fullscreen = fullscreen;
        SavePreferences();
    }

    private void OnClientSizeChanged(object? sender, EventArgs e)
    {
        // Follow the window when the player resizes it.
        if (_resizing || _graphics.IsFullScreen) return;
        var size = Window.ClientBounds.Size;
        if (size.X <= 0 || size.Y <= 0 || size == new Point(_graphics.PreferredBackBufferWidth, _graphics.PreferredBackBufferHeight)) return;
        _resizing = true;
        try
        {
            _graphics.PreferredBackBufferWidth = size.X;
            _graphics.PreferredBackBufferHeight = size.Y;
            _graphics.ApplyChanges();
        }
        finally { _resizing = false; }
        _windowSize = size;
    }

    private void SavePreferences()
    {
        if (!_graphics.IsFullScreen) _windowSize = Window.ClientBounds.Size;
        _preferences.WindowWidth = _windowSize.X;
        _preferences.WindowHeight = _windowSize.Y;
        _preferences.Save(_preferencesPath);
    }

    // ---- game loop --------------------------------------------------------------------

    protected override void Initialize()
    {
        base.Initialize();
        if (_startFullscreen) SetFullscreen(true, remember: false);
    }

    protected override void LoadContent()
    {
        Assets = new AssetManager(GraphicsDevice, _projectDirectory);
        if (Project != null) ScriptAssemblies.LoadForProject(Project);
        Runtime = new GameRuntime(GraphicsDevice, Assets, Project);
        _barsBatch = new SpriteBatch(GraphicsDevice);

        var scene = CreateInitialScene();
        if (scene != null) Runtime.Start(scene);
        else if (Project != null) Runtime.StartFromFile(Project.StartScene);
        else Log.Error($"No {DoopProject.FileName} found in {_projectDirectory} and no scene was created in code.");
    }

    protected override void Update(GameTime gameTime)
    {
        var area = GameArea;
        Input.Enabled = IsActive;
        Input.ViewportBounds = area;
        Input.Update();

        if (IsActive && (Project?.AllowFullscreenToggle ?? true)
            && (Input.WasPressed(Keys.F11)
                || ((Input.IsDown(Keys.LeftAlt) || Input.IsDown(Keys.RightAlt)) && Input.WasPressed(Keys.Enter))))
            SetFullscreen(!_graphics.IsFullScreen);

        Runtime.Update((float)gameTime.ElapsedGameTime.TotalSeconds, new Vector2(area.Width, area.Height));
        if (Runtime.QuitRequested) Exit();
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        var full = new Rectangle(Point.Zero, Size);
        var area = GameArea;
        GraphicsDevice.Viewport = new Viewport(full);
        GraphicsDevice.Clear(Color.Black);
        if (GameTarget(area.Size) is { } target)
        {
            // Antialiasing: draw the game into a multisampled image, then copy it into the window. (Asking the window
            // itself for multisampling makes the game fail to start on drivers that can't provide it.)
            GraphicsDevice.SetRenderTarget(target);
            Runtime.Draw(new Vector2(area.Width, area.Height));
            GraphicsDevice.SetRenderTarget(null);
            GraphicsDevice.Viewport = new Viewport(full);
            _barsBatch!.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp);
            _barsBatch.Draw(target, area, Color.White);
            _barsBatch.End();
        }
        else
        {
            GraphicsDevice.Viewport = new Viewport(area);
            Runtime.Draw(new Vector2(area.Width, area.Height));
        }
        GraphicsDevice.Viewport = new Viewport(full);
        if (area != full && _barsBatch != null)
        {
            // Black bars where the game doesn't reach (drawn last, so nothing the game cleared or drew shows there).
            var pixel = Primitives.For(GraphicsDevice).Pixel;
            _barsBatch.Begin();
            if (area.Top > 0) _barsBatch.Draw(pixel, new Rectangle(0, 0, full.Width, area.Top), Color.Black);
            if (area.Bottom < full.Height) _barsBatch.Draw(pixel, new Rectangle(0, area.Bottom, full.Width, full.Height - area.Bottom), Color.Black);
            if (area.Left > 0) _barsBatch.Draw(pixel, new Rectangle(0, 0, area.Left, full.Height), Color.Black);
            if (area.Right < full.Width) _barsBatch.Draw(pixel, new Rectangle(area.Right, 0, full.Width - area.Right, full.Height), Color.Black);
            _barsBatch.End();
        }
        base.Draw(gameTime);
    }

    private RenderTarget2D? _gameTarget;
    private bool _multisampleFailed;

    /// <summary>The multisampled image the game is drawn into when antialiasing is on (null = draw straight to the window).</summary>
    private RenderTarget2D? GameTarget(Point size)
    {
        if (!(Project?.Antialiasing ?? true) || _multisampleFailed || size.X <= 0 || size.Y <= 0) return null;
        if (_gameTarget != null && _gameTarget.Width == size.X && _gameTarget.Height == size.Y) return _gameTarget;
        _gameTarget?.Dispose();
        try
        {
            _gameTarget = new RenderTarget2D(GraphicsDevice, size.X, size.Y, false, SurfaceFormat.Color, DepthFormat.None, 4, RenderTargetUsage.DiscardContents);
        }
        catch (Exception ex)
        {
            Log.Warn($"Antialiasing isn't available on this graphics driver ({ex.Message}); drawing without it.");
            _multisampleFailed = true;
            _gameTarget = null;
        }
        return _gameTarget;
    }

    protected override void OnExiting(object sender, ExitingEventArgs args)
    {
        SavePreferences();
        base.OnExiting(sender, args);
    }

    protected override void UnloadContent()
    {
        Screen.SetHost(null);
        _barsBatch?.Dispose();
        _gameTarget?.Dispose();
        Runtime.Dispose();
        Assets.Dispose();
    }
}
