using System.Runtime.InteropServices;
using DoopGames.Editor.ImGuiSupport;
using DoopGames.Editor.Panels;
using DoopGames.Runtime;
using DoopGames.Serialization;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Num = System.Numerics;

namespace DoopGames.Editor;

/// <summary>The doopGames editor: a MonoGame window running a Dear ImGui interface around the engine.</summary>
public sealed class EditorApp : Game
{
    private const uint DockSpaceId = 0x00D00D00;

    private readonly GraphicsDeviceManager _graphics;
    private readonly string? _startupProject;
    private readonly EditorSettings _settings = EditorSettings.Load();
    private ImGuiRenderer _imgui = null!;
    private EditorContext _ctx = null!;

    private HierarchyPanel _hierarchy = null!;
    private InspectorPanel _inspector = null!;
    private SceneViewPanel _sceneView = null!;
    private GameViewPanel _gameView = null!;
    private AssetsPanel _assets = null!;
    private AnimatorPanel _animator = null!;
    private ConsolePanel _console = null!;
    private Panel[] _panels = Array.Empty<Panel>();

    private readonly FolderBrowser _folderBrowser = new();
    private readonly NameDialog _nameDialog = new();
    private readonly GuideWindow _guide = new();
    private ProjectSettingsWindow _projectSettings = null!;
    private BuildWindow _build = null!;
    private WelcomeScreen _welcome = null!;

    private bool _resetLayout;
    private bool _confirmExit;
    private bool _showDemo;
    private readonly List<string> _droppedFiles = new();

    public EditorApp(string? startupProject)
    {
        _startupProject = startupProject;
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1600,
            PreferredBackBufferHeight = 900,
            SynchronizeWithVerticalRetrace = true,
            PreferMultiSampling = false,
        };
        Window.AllowUserResizing = true;
        Window.Title = "doopGames";
        Window.ClientSizeChanged += (_, _) =>
        {
            _graphics.PreferredBackBufferWidth = Math.Max(640, Window.ClientBounds.Width);
            _graphics.PreferredBackBufferHeight = Math.Max(360, Window.ClientBounds.Height);
            _graphics.ApplyChanges();
        };
        Window.FileDrop += (_, e) => { lock (_droppedFiles) _droppedFiles.AddRange(e.Files); };
        IsMouseVisible = true;
        IsFixedTimeStep = false;
    }

    protected override unsafe void LoadContent()
    {
        _imgui = new ImGuiRenderer(this);
        var io = ImGui.GetIO();
        io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        io.ConfigWindowsMoveFromTitleBarOnly = true;

        var iniPath = Path.Combine(EditorSettings.ConfigDirectory, "layout.ini");
        io.NativePtr->IniFilename = (byte*)Marshal.StringToHGlobalAnsi(iniPath); // lives for the whole session
        if (!File.Exists(iniPath)) _resetLayout = true;

        LoadFont(io);
        ApplyStyle();
        _imgui.RebuildFontAtlas();

        _ctx = new EditorContext(GraphicsDevice, _settings);
        _hierarchy = new HierarchyPanel(_ctx);
        _inspector = new InspectorPanel(_ctx, _imgui);
        _sceneView = new SceneViewPanel(_ctx, _imgui);
        _gameView = new GameViewPanel(_ctx, _imgui);
        _assets = new AssetsPanel(_ctx, _imgui);
        _console = new ConsolePanel(_ctx);
        _animator = new AnimatorPanel(_ctx, _imgui);
        _panels = new Panel[] { _hierarchy, _sceneView, _gameView, _animator, _inspector, _assets, _console };
        _projectSettings = new ProjectSettingsWindow(_ctx);
        _build = new BuildWindow(_ctx, _folderBrowser, dir => _assets.OpenExternally(dir));
        _welcome = new WelcomeScreen(_ctx, _folderBrowser) { SamplesDirectory = FindSamples() };
        _ctx.SceneOpened += () => _sceneView.FrameWhenReady();

        if (_startupProject != null)
        {
            try { _ctx.OpenProject(_startupProject); }
            catch (Exception ex) { Log.Exception(ex, $"Opening {_startupProject}"); }
        }
    }

    /// <summary>
    /// Uses the engine's built-in font (DejaVu Sans), so the editor looks the same on every computer
    /// without depending on which fonts are installed.
    /// </summary>
    private static unsafe void LoadFont(ImGuiIOPtr io)
    {
        var data = Assets.AssetManager.DefaultFontData;
        // ImGui reads the font from unmanaged memory; it stays allocated for the life of the editor.
        var ptr = Marshal.AllocHGlobal(data.Length);
        Marshal.Copy(data, 0, ptr, data.Length);
        var config = ImGuiNative.ImFontConfig_ImFontConfig();
        config->FontDataOwnedByAtlas = 0; // we own the memory, so ImGui mustn't free it
        io.Fonts.AddFontFromMemoryTTF(ptr, data.Length, 16f, config);
        ImGuiNative.ImFontConfig_destroy(config);
    }

    private static void ApplyStyle()
    {
        ImGui.StyleColorsDark();
        var s = ImGui.GetStyle();
        s.WindowRounding = 4;
        s.FrameRounding = 3;
        s.GrabRounding = 3;
        s.TabRounding = 3;
        s.PopupRounding = 4;
        s.ScrollbarRounding = 6;
        s.FramePadding = new Num.Vector2(6, 4);
        s.ItemSpacing = new Num.Vector2(8, 5);
        s.WindowBorderSize = 1;
        var c = s.Colors;
        var bg = new Num.Vector4(0.12f, 0.12f, 0.15f, 1f);
        var panel = new Num.Vector4(0.16f, 0.16f, 0.20f, 1f);
        var accent = new Num.Vector4(0.98f, 0.55f, 0.22f, 1f);
        c[(int)ImGuiCol.WindowBg] = panel;
        c[(int)ImGuiCol.ChildBg] = panel;
        c[(int)ImGuiCol.PopupBg] = new Num.Vector4(0.14f, 0.14f, 0.18f, 0.98f);
        c[(int)ImGuiCol.MenuBarBg] = bg;
        c[(int)ImGuiCol.TitleBg] = bg;
        c[(int)ImGuiCol.TitleBgActive] = bg;
        c[(int)ImGuiCol.FrameBg] = new Num.Vector4(0.22f, 0.22f, 0.27f, 1f);
        c[(int)ImGuiCol.FrameBgHovered] = new Num.Vector4(0.28f, 0.28f, 0.34f, 1f);
        c[(int)ImGuiCol.FrameBgActive] = new Num.Vector4(0.32f, 0.32f, 0.40f, 1f);
        c[(int)ImGuiCol.Header] = new Num.Vector4(0.26f, 0.26f, 0.33f, 1f);
        c[(int)ImGuiCol.HeaderHovered] = new Num.Vector4(0.34f, 0.34f, 0.42f, 1f);
        c[(int)ImGuiCol.HeaderActive] = accent with { W = 0.6f };
        c[(int)ImGuiCol.Button] = new Num.Vector4(0.26f, 0.26f, 0.33f, 1f);
        c[(int)ImGuiCol.ButtonHovered] = new Num.Vector4(0.36f, 0.36f, 0.45f, 1f);
        c[(int)ImGuiCol.ButtonActive] = accent with { W = 0.8f };
        c[(int)ImGuiCol.Tab] = bg;
        c[(int)ImGuiCol.TabHovered] = accent with { W = 0.5f };
        c[(int)ImGuiCol.TabSelected] = panel;
        c[(int)ImGuiCol.TabSelectedOverline] = accent;
        c[(int)ImGuiCol.TabDimmed] = bg;
        c[(int)ImGuiCol.TabDimmedSelected] = panel;
        c[(int)ImGuiCol.CheckMark] = accent;
        c[(int)ImGuiCol.SliderGrab] = accent;
        c[(int)ImGuiCol.SliderGrabActive] = accent;
        c[(int)ImGuiCol.DockingPreview] = accent with { W = 0.5f };
        c[(int)ImGuiCol.TextSelectedBg] = accent with { W = 0.35f };
        c[(int)ImGuiCol.NavCursor] = accent;
    }

    /// <summary>Walks up from the executable looking for the repository's samples folder.</summary>
    private static string? FindSamples()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var s = Path.Combine(dir.FullName, "samples");
            if (Directory.Exists(s)) return s;
        }
        return null;
    }

    protected override void Update(GameTime gameTime)
    {
        _ctx.Scripts?.Poll(allowed: !_ctx.IsPlaying);
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
        if (_resetLayout)
        {
            ImGui.LoadIniSettingsFromMemory(DefaultLayout());
            _resetLayout = false;
        }

        _imgui.BeforeLayout(gameTime);
        Layout();

        // Advance the game (or edit-mode previews) using the state the UI just set up.
        if (_ctx.IsPlaying && _ctx.Runtime != null)
        {
            Input.Update();
            try { _ctx.Runtime.Update(dt, _gameView.ViewportSize); }
            catch (Exception ex) { Log.Exception(ex, "Game update"); }
        }
        else
        {
            Input.Enabled = false;
            _ctx.EditScene?.EditorUpdate(dt);
        }

        _sceneView.Render();
        _gameView.Render();

        GraphicsDevice.SetRenderTarget(null);
        GraphicsDevice.Clear(new Color(20, 20, 26));
        _imgui.AfterLayout();
        _ctx.EndFrame();
        UpdateTitle();
        base.Draw(gameTime);
    }

    private void UpdateTitle()
    {
        var title = "doopGames";
        if (_ctx.Project != null)
            title += $" - {_ctx.Project.Name} - {(_ctx.ScenePath ?? "Untitled")}{(_ctx.IsDirty ? "*" : "")}";
        if (Window.Title != title) Window.Title = title;
    }

    // ---- layout -----------------------------------------------------------------------

    private void Layout()
    {
        if (_ctx.Project == null)
        {
            DrawMainMenu();
            _welcome.Draw();
            _folderBrowser.Draw();
            _guide.Draw();
            return;
        }

        lock (_droppedFiles)
        {
            if (_droppedFiles.Count > 0) { _assets.ImportFiles(_droppedFiles); _droppedFiles.Clear(); }
        }

        DrawMainMenu();
        ImGui.DockSpaceOverViewport(DockSpaceId, ImGui.GetMainViewport());

        foreach (var p in _panels)
        {
            try { p.DrawWindow(); }
            catch (Exception ex) { Log.Exception(ex, $"{p.Title} panel"); }
        }

        _projectSettings.Draw();
        _build.Draw();
        _guide.Draw();
        _folderBrowser.Draw();
        _nameDialog.Draw();
        DrawExitConfirm();
        if (_showDemo) ImGui.ShowDemoWindow(ref _showDemo);

        HandleShortcuts();
        HandleRequests();
    }

    private void HandleRequests()
    {
        var req = _ctx.FocusWindowRequest;
        if (req == null) return;
        _ctx.FocusWindowRequest = null;
        switch (req)
        {
            case "frame-selected":
                _sceneView.FrameSelected();
                break;
            case "save-prefab" when _ctx.Selected is { } go:
                _nameDialog.Open("Save as Prefab", "Saved under Assets/Prefabs. Drag it into a scene to place copies.", go.Name, ".prefab",
                    name => _ctx.SavePrefab(go, $"Assets/Prefabs/{name}"));
                break;
            case var s when s.StartsWith("eject:") && _ctx.Selected is { } target:
                if (ComponentTypes.Resolve(s["eject:".Length..]) is { } ejectType)
                    _nameDialog.Open("Eject to Script",
                        $"Copies the code of {SerializedMember.Nicify(ejectType.Name)} into Scripts/ as your own component and uses it on '{target.Name}'. " +
                        "Settings are kept. Class name:",
                        Editor.Scripting.ComponentEjector.SuggestName(ejectType, n => ComponentTypes.Resolve(n) != null || File.Exists(Path.Combine(_ctx.Project!.ScriptsDirectory, n + ".cs"))),
                        ".cs",
                        name => { if (_ctx.EjectComponent(ejectType, name, target) is { } file) _assets.OpenExternally(file); });
                break;
            case var s when s.StartsWith("open-animator:"):
                _animator.Open = true;
                _animator.OpenFile(s["open-animator:".Length..]);
                ImGui.SetWindowFocus(_animator.Title);
                break;
            case var s when s.StartsWith("open-script:"):
                OpenScript(s["open-script:".Length..]);
                break;
            default:
                ImGui.SetWindowFocus(req);
                break;
        }
    }

    private void OpenScript(string className)
    {
        if (_ctx.Project == null) return;
        var file = Directory.EnumerateFiles(_ctx.Project.ScriptsDirectory, "*.cs", SearchOption.AllDirectories)
            .FirstOrDefault(f => File.ReadAllText(f).Contains($"class {className}"));
        if (file != null) _assets.OpenExternally(file);
        else Log.Warn($"Couldn't find the file for {className}.");
    }

    private void DrawMainMenu()
    {
        if (!ImGui.BeginMainMenuBar()) return;
        bool hasProject = _ctx.Project != null;

        if (ImGui.BeginMenu("File"))
        {
            if (ImGui.MenuItem("New Scene", "Ctrl+N", false, hasProject)) _ctx.NewScene();
            if (ImGui.BeginMenu("Open Scene", hasProject))
            {
                foreach (var f in Directory.EnumerateFiles(_ctx.Project!.Directory, "*.scene", SearchOption.AllDirectories).Order())
                {
                    var rel = _ctx.Project.ToRelative(f);
                    if (DoopProject.IsGeneratedPath(rel)) continue;
                    if (ImGui.MenuItem(rel, null, rel == _ctx.ScenePath)) _ctx.OpenScene(rel);
                }
                ImGui.EndMenu();
            }
            if (ImGui.MenuItem("Save Scene", "Ctrl+S", false, hasProject && !_ctx.IsPlaying)) Save();
            if (ImGui.MenuItem("Save Scene As...", "Ctrl+Shift+S", false, hasProject && !_ctx.IsPlaying)) SaveAs();
            ImGui.Separator();
            if (ImGui.MenuItem("Project Settings...", null, false, hasProject)) _projectSettings.Open = true;
            if (ImGui.MenuItem("Build Game...", "Ctrl+B", false, hasProject)) _build.Show();
            if (ImGui.MenuItem("Close Project", null, false, hasProject)) _ctx.CloseProject();
            ImGui.Separator();
            if (ImGui.MenuItem("Exit")) RequestExit();
            ImGui.EndMenu();
        }

        if (ImGui.BeginMenu("Edit", hasProject))
        {
            if (ImGui.MenuItem(_ctx.Undo.UndoLabel is { } u ? $"Undo {u}" : "Undo", "Ctrl+Z", false, _ctx.Undo.CanUndo && !_ctx.IsPlaying)) _ctx.PerformUndo();
            if (ImGui.MenuItem(_ctx.Undo.RedoLabel is { } r ? $"Redo {r}" : "Redo", "Ctrl+Y", false, _ctx.Undo.CanRedo && !_ctx.IsPlaying)) _ctx.PerformRedo();
            ImGui.Separator();
            bool sel = _ctx.Selected != null;
            if (ImGui.MenuItem("Duplicate", "Ctrl+D", false, sel)) _ctx.DuplicateSelected();
            if (ImGui.MenuItem("Copy", "Ctrl+C", false, sel)) _ctx.CopySelected();
            if (ImGui.MenuItem("Paste", "Ctrl+V", false, _ctx.CanPaste)) _ctx.Paste();
            if (ImGui.MenuItem("Delete", "Del", false, sel)) _ctx.DeleteSelected();
            ImGui.Separator();
            if (ImGui.MenuItem("Frame Selected", "F")) _sceneView.FrameSelected();
            ImGui.EndMenu();
        }

        if (ImGui.BeginMenu("GameObject", hasProject && _ctx.ActiveScene != null))
        {
            EditorMenus.CreateObjectItems(_ctx, null);
            ImGui.EndMenu();
        }

        if (ImGui.BeginMenu("Scripts", hasProject))
        {
            if (ImGui.MenuItem("New Script...")) _nameDialog.Open("New Script", "Class name (letters and digits, e.g. Coin or EnemyAI):", "NewScript", ".cs",
                name => { var path = _ctx.Scripts!.CreateScript(name); _assets.OpenExternally(path); });
            if (ImGui.MenuItem("Recompile Now", null, false, !_ctx.IsPlaying)) _ctx.Scripts?.Recompile();
            if (ImGui.MenuItem("Open Scripts Folder")) _assets.OpenExternally(_ctx.Project!.ScriptsDirectory);
            ImGui.Separator();
            var s = _ctx.Scripts;
            if (s != null)
                ImGui.TextDisabled(s.HasErrors ? $"{s.Errors.Count(e => !e.IsWarning)} error(s) - see Console"
                    : s.LastCompile == default ? "Not compiled yet" : $"Compiled at {s.LastCompile:HH:mm:ss}");
            ImGui.EndMenu();
        }

        if (ImGui.BeginMenu("Window"))
        {
            foreach (var p in _panels) ImGui.MenuItem(p.Title, null, ref p.Open);
            ImGui.Separator();
            if (ImGui.MenuItem("Reset Layout")) { foreach (var p in _panels) p.Open = true; _resetLayout = true; }
            ImGui.MenuItem("ImGui Demo (for extending the editor)", null, ref _showDemo);
            ImGui.EndMenu();
        }

        if (ImGui.BeginMenu("Help"))
        {
            if (ImGui.MenuItem("Getting Started")) _guide.Open = true;
            ImGui.TextDisabled("doopGames 0.1 · MonoGame · Aether.Physics2D · Dear ImGui");
            ImGui.EndMenu();
        }

        if (hasProject) DrawPlayControls();
        ImGui.EndMainMenuBar();
    }

    /// <summary>The rewind timeline: drag back through the last seconds of play, then Resume or Step to continue from there.</summary>
    private void DrawTimeline()
    {
        var rec = _ctx.Recorder!;
        if (ImGui.Button("<", new Num.Vector2(24, 0))) _ctx.StepBack();
        Gui.Tooltip("Back one frame");

        ImGui.SameLine();
        var size = new Num.Vector2(260, ImGui.GetFrameHeight());
        var min = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##timeline", size);
        bool hovered = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(min, min + size, ImGui.GetColorU32(new Num.Vector4(0.12f, 0.12f, 0.15f, 1)), 4);

        int count = rec.Count;
        if (count > 0)
        {
            // Filled part = how much of the buffer is recorded; the handle = the frame shown.
            float filled = count / (float)rec.Capacity;
            var recEnd = new Num.Vector2(min.X + size.X * filled, min.Y + size.Y);
            dl.AddRectFilled(min, recEnd, ImGui.GetColorU32(new Num.Vector4(0.3f, 0.45f, 0.7f, 0.55f)), 4);
            int shown = _ctx.TimelineCursor ?? count - 1;
            float x = min.X + size.X * filled * (count <= 1 ? 1 : shown / (float)(count - 1));
            dl.AddRectFilled(new Num.Vector2(x - 2, min.Y), new Num.Vector2(x + 2, min.Y + size.Y), ImGui.GetColorU32(new Num.Vector4(1f, 0.6f, 0.2f, 1)), 2);

            if (ImGui.IsItemActive() && count > 1)
            {
                float t = Math.Clamp((ImGui.GetMousePos().X - min.X) / Math.Max(1, size.X * filled), 0, 1);
                _ctx.ScrubTo((int)MathF.Round(t * (count - 1)));
            }
            float behind = _ctx.TimelineCursor is { } c ? rec[count - 1].Time - rec[c].Time : 0;
            var label = behind > 0 ? $"rewound {behind:0.00} s" : $"{rec.Seconds:0.0} s recorded";
            var ts = ImGui.CalcTextSize(label);
            dl.AddText(min + (size - ts) / 2, ImGui.GetColorU32(ImGuiCol.Text), label);
        }
        if (hovered)
            ImGui.SetTooltip("Rewind: drag back through the last seconds of play (it pauses).\n" +
                             "Inspect or change anything, then Resume or Step to carry on from that moment.");
    }

    private void DrawPlayControls()
    {
        float width = 230 + (_ctx.IsPlaying && _ctx.Recorder != null ? 330 : 0);
        ImGui.SetCursorPosX((ImGui.GetWindowWidth() - width) / 2);
        var playing = _ctx.IsPlaying;
        if (playing) ImGui.PushStyleColor(ImGuiCol.Button, new Num.Vector4(0.85f, 0.45f, 0.15f, 1f));
        if (ImGui.Button(playing ? "Stop" : "Play", new Num.Vector2(70, 0))) { if (playing) _ctx.Stop(); else _ctx.Play(); }
        if (playing) ImGui.PopStyleColor();
        Gui.Tooltip(playing ? "Stop and restore the scene (Ctrl+P)" : "Run the scene (Ctrl+P)");
        ImGui.BeginDisabled(!playing);
        if (ImGui.Button(_ctx.PlayState == PlayState.Paused ? "Resume" : "Pause", new Num.Vector2(70, 0))) _ctx.TogglePause();
        if (ImGui.Button("Step", new Num.Vector2(60, 0))) _ctx.StepForward(_gameView.ViewportSize);
        Gui.Tooltip("Advance one frame");
        ImGui.EndDisabled();
        if (playing && _ctx.Recorder != null) DrawTimeline();

        if (_ctx.Scripts is { HasErrors: true })
        {
            ImGui.SameLine(0, 20);
            ImGui.TextColored(Gui.Error, "Script errors");
            if (ImGui.IsItemClicked()) ImGui.SetWindowFocus("Console");
        }
        var fps = $"{ImGui.GetIO().Framerate:0} fps";
        ImGui.SameLine(ImGui.GetWindowWidth() - ImGui.CalcTextSize(fps).X - 16);
        ImGui.TextDisabled(fps);
    }

    private void Save()
    {
        if (!_ctx.SaveScene() && !_ctx.IsPlaying) SaveAs();
    }

    private void SaveAs() =>
        _nameDialog.Open("Save Scene As", "Scene name (saved in Scenes/):", _ctx.EditScene?.Name ?? "Main", ".scene",
            name => _ctx.SaveSceneAs(name.Contains('/') ? name : $"Scenes/{name}"));

    private void HandleShortcuts()
    {
        var io = ImGui.GetIO();
        if (io.WantTextInput) return;
        bool ctrl = io.KeyCtrl, shift = io.KeyShift;
        if (ctrl && ImGui.IsKeyPressed(ImGuiKey.S)) { if (shift) SaveAs(); else Save(); }
        if (_animator.HasFocus)
        {
            // The Animator panel has its own undo history, and Delete / Ctrl+D act on its graph, not the scene.
            if (ctrl && ImGui.IsKeyPressed(ImGuiKey.Z)) { if (shift) _animator.Redo(); else _animator.Undo(); }
            if (ctrl && ImGui.IsKeyPressed(ImGuiKey.Y)) _animator.Redo();
            if (ctrl && ImGui.IsKeyPressed(ImGuiKey.S)) Save();
            if (ctrl && ImGui.IsKeyPressed(ImGuiKey.P)) { if (_ctx.IsPlaying) _ctx.Stop(); else _ctx.Play(); }
            return;
        }
        if (ctrl && ImGui.IsKeyPressed(ImGuiKey.Z)) { if (shift) _ctx.PerformRedo(); else _ctx.PerformUndo(); }
        if (ctrl && ImGui.IsKeyPressed(ImGuiKey.Y)) _ctx.PerformRedo();
        if (ctrl && ImGui.IsKeyPressed(ImGuiKey.N)) _ctx.NewScene();
        if (ctrl && ImGui.IsKeyPressed(ImGuiKey.B) && _ctx.Project != null) _build.Show();
        if (ctrl && ImGui.IsKeyPressed(ImGuiKey.P)) { if (_ctx.IsPlaying) _ctx.Stop(); else _ctx.Play(); }

        // Object shortcuts only when the game isn't receiving input.
        if (Input.Enabled) return;
        if (ctrl && ImGui.IsKeyPressed(ImGuiKey.D)) _ctx.DuplicateSelected();
        if (ctrl && ImGui.IsKeyPressed(ImGuiKey.C)) _ctx.CopySelected();
        if (ctrl && ImGui.IsKeyPressed(ImGuiKey.V)) _ctx.Paste();
        if (ImGui.IsKeyPressed(ImGuiKey.Delete) && _ctx.Selected != null) _ctx.DeleteSelected();
    }

    // ---- exit -------------------------------------------------------------------------

    private void RequestExit()
    {
        if (_ctx.IsDirty && _ctx.EditScene != null) _confirmExit = true;
        else Exit();
    }

    private void DrawExitConfirm()
    {
        if (_confirmExit) { ImGui.OpenPopup("Unsaved changes"); _confirmExit = false; }
        if (!ImGui.BeginPopupModal("Unsaved changes", ImGuiWindowFlags.AlwaysAutoResize)) return;
        ImGui.Text("The scene has unsaved changes.");
        if (ImGui.Button("Save and Exit")) { _ctx.Stop(); if (_ctx.SaveScene()) Exit(); else { ImGui.CloseCurrentPopup(); SaveAs(); } }
        ImGui.SameLine();
        if (ImGui.Button("Exit Without Saving")) Exit();
        ImGui.SameLine();
        if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    protected override void OnExiting(object sender, ExitingEventArgs args)
    {
        // Safety net: if the window is closed with unsaved work, keep a copy.
        try
        {
            if (_ctx is { IsDirty: true, EditScene: { } scene, Project: { } p })
            {
                var path = Path.Combine(p.LibraryDirectory, "autosave.scene");
                SceneSerializer.Save(scene, path);
                Console.WriteLine($"Unsaved scene backed up to {path}");
            }
        }
        catch { /* best effort */ }
        _settings.Save();
        base.OnExiting(sender, args);
    }

    protected override void UnloadContent()
    {
        _ctx.Dispose();
        _sceneView.Dispose();
        _gameView.Dispose();
        _imgui.Dispose();
    }

    // ---- default layout ---------------------------------------------------------------

    /// <summary>Hierarchy left, Inspector right, Scene/Game centre, Assets/Console bottom.</summary>
    private string DefaultLayout()
    {
        int w = GraphicsDevice.PresentationParameters.BackBufferWidth;
        int h = GraphicsDevice.PresentationParameters.BackBufferHeight - 24;
        int left = 260, right = 380, bottom = 250;
        int mid = w - left - right;
        return $"""
            [Window][Hierarchy]
            DockId=0x00000001,0

            [Window][Scene]
            DockId=0x00000005,0

            [Window][Game]
            DockId=0x00000005,1

            [Window][Animator]
            DockId=0x00000005,2

            [Window][Inspector]
            DockId=0x00000002,0

            [Window][Assets]
            DockId=0x00000006,0

            [Window][Console]
            DockId=0x00000006,1

            [Docking][Data]
            DockSpace     ID=0x{DockSpaceId:X8} Pos=0,24 Size={w},{h} Split=X
              DockNode    ID=0x00000003 Parent=0x{DockSpaceId:X8} SizeRef={w - right},{h} Split=X
                DockNode  ID=0x00000001 Parent=0x00000003 SizeRef={left},{h}
                DockNode  ID=0x00000004 Parent=0x00000003 SizeRef={mid},{h} Split=Y
                  DockNode ID=0x00000005 Parent=0x00000004 SizeRef={mid},{h - bottom} CentralNode=1
                  DockNode ID=0x00000006 Parent=0x00000004 SizeRef={mid},{bottom}
              DockNode    ID=0x00000002 Parent=0x{DockSpaceId:X8} SizeRef={right},{h}

            """;
    }
}
