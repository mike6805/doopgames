using DoopGames.Runtime;
using ImGuiNET;
using Num = System.Numerics;

namespace DoopGames.Editor.Panels;

/// <summary>An in-editor folder picker (ImGui has no native file dialogs).</summary>
public sealed class FolderBrowser
{
    private string _current = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private string _pathInput = "";
    private Action<string>? _onPick;
    private string _title = "";
    private bool _openRequested;

    public void Open(string title, string? start, Action<string> onPick)
    {
        _title = title;
        if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) _current = Path.GetFullPath(start);
        _pathInput = _current;
        _onPick = onPick;
        _openRequested = true;
    }

    public void Draw()
    {
        if (_openRequested) { ImGui.OpenPopup("Choose Folder"); _openRequested = false; }
        ImGui.SetNextWindowSize(new Num.Vector2(560, 420), ImGuiCond.Appearing);
        bool open = true;
        if (!ImGui.BeginPopupModal("Choose Folder", ref open)) return;
        ImGui.TextColored(Gui.Accent, _title);
        if (ImGui.Button("Up") && Directory.GetParent(_current) is { } parent) Go(parent.FullName);
        ImGui.SameLine();
        if (ImGui.Button("Home")) Go(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        if (Gui.InputString("##path", ref _pathInput, 1024, ImGuiInputTextFlags.EnterReturnsTrue) && Directory.Exists(_pathInput))
            Go(_pathInput);

        ImGui.BeginChild("dirs", new Num.Vector2(0, -ImGui.GetFrameHeightWithSpacing() - 4), ImGuiChildFlags.Borders);
        try
        {
            foreach (var dir in Directory.GetDirectories(_current).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith('.')) continue;
                bool isProject = DoopProject.IsProjectDirectory(dir);
                if (isProject) ImGui.PushStyleColor(ImGuiCol.Text, Gui.Accent);
                if (ImGui.Selectable((isProject ? "[project] " : "") + name, false, ImGuiSelectableFlags.AllowDoubleClick) && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    Go(dir);
                if (isProject) ImGui.PopStyleColor();
            }
        }
        catch (Exception ex) { ImGui.TextColored(Gui.Error, ex.Message); }
        ImGui.EndChild();

        if (ImGui.Button("Select This Folder"))
        {
            _onPick?.Invoke(_current);
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
        ImGui.SameLine();
        ImGui.TextDisabled("Double-click a folder to enter it.");
        ImGui.EndPopup();
    }

    private void Go(string dir)
    {
        _current = Path.GetFullPath(dir);
        _pathInput = _current;
    }
}

/// <summary>Shown when no project is open: create, open or pick a recent project.</summary>
public sealed class WelcomeScreen(EditorContext ctx, FolderBrowser browser)
{
    private string _name = "My Game";
    private string _location = Path.Combine(DefaultParent(), "doopGames");

    private static string DefaultParent()
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return string.IsNullOrEmpty(docs) || !Directory.Exists(docs) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : docs;
    }
    private string _openPath = "";
    private string? _error;

    public string? SamplesDirectory { get; set; }

    public void Draw()
    {
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.WorkPos + vp.WorkSize / 2, ImGuiCond.Always, new Num.Vector2(0.5f));
        ImGui.SetNextWindowSize(new Num.Vector2(640, 0));
        ImGui.Begin("Welcome to doopGames", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.AlwaysAutoResize);
        ImGui.TextWrapped("doopGames is a 2D game engine. Build scenes visually, snap ready-made behaviours onto objects, and write C# components when you want more.");
        ImGui.Spacing();

        if (ImGui.CollapsingHeader("Create a new project", ImGuiTreeNodeFlags.DefaultOpen))
        {
            Gui.Label("Name");
            Gui.InputString("##name", ref _name, 128);
            Gui.Label("Location");
            ImGui.SetNextItemWidth(-90);
            Gui.InputString("##loc", ref _location, 1024);
            ImGui.SameLine();
            if (ImGui.Button("Browse##new", new Num.Vector2(-1, 0))) browser.Open("Where should the project folder go?", _location, p => _location = p);
            var folder = Path.Combine(_location, Safe(_name));
            ImGui.TextDisabled($"Creates {folder}");
            if (ImGui.Button("Create Project", new Num.Vector2(160, 0)))
                Try(() => ctx.CreateProject(folder, _name));
        }

        if (ImGui.CollapsingHeader("Open a project", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.SetNextItemWidth(-90);
            Gui.InputString("##open", ref _openPath, 1024);
            ImGui.SameLine();
            if (ImGui.Button("Browse##open", new Num.Vector2(-1, 0)))
                browser.Open("Pick a project folder (one with project.doop)", _openPath.Length > 0 ? _openPath : _location, p => _openPath = p);
            if (ImGui.Button("Open Project", new Num.Vector2(160, 0))) Try(() => ctx.OpenProject(_openPath));

            if (SamplesDirectory != null)
            {
                ImGui.Spacing();
                ImGui.Text("Samples:");
                foreach (var dir in Directory.GetDirectories(SamplesDirectory).Where(DoopProject.IsProjectDirectory))
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton(Path.GetFileName(dir))) Try(() => ctx.OpenProject(dir));
                }
            }

            var recent = ctx.Settings.RecentProjects.Where(DoopProject.IsProjectDirectory).ToList();
            if (recent.Count > 0)
            {
                ImGui.Spacing();
                ImGui.Text("Recent:");
                foreach (var r in recent)
                    if (ImGui.Selectable(r)) Try(() => ctx.OpenProject(r));
            }
        }

        if (_error != null) ImGui.TextColored(Gui.Error, _error);
        ImGui.End();
    }

    private void Try(Action a)
    {
        try { a(); _error = null; }
        catch (Exception ex) { _error = ex.Message; Log.Exception(ex, "Project"); }
    }

    private static string Safe(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var s = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return s.Length == 0 ? "MyGame" : s;
    }
}

/// <summary>Small text-entry modals: Save Scene As, Save Prefab.</summary>
public sealed class NameDialog
{
    private string _title = "", _prompt = "", _value = "", _suffix = "";
    private Action<string>? _onOk;
    private bool _openRequested;

    public void Open(string title, string prompt, string initial, string suffix, Action<string> onOk)
    {
        (_title, _prompt, _value, _suffix, _onOk) = (title, prompt, initial, suffix, onOk);
        _openRequested = true;
    }

    public void Draw()
    {
        if (_openRequested) { ImGui.OpenPopup("##namedialog"); _openRequested = false; }
        if (!ImGui.BeginPopupModal("##namedialog", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoTitleBar)) return;
        ImGui.TextColored(Gui.Accent, _title);
        ImGui.PushTextWrapPos(420);
        ImGui.TextWrapped(_prompt);
        ImGui.PopTextWrapPos();
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(360);
        bool enter = Gui.InputString("##v", ref _value, 512, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        ImGui.TextDisabled(_suffix);
        if ((enter || ImGui.Button("OK")) && _value.Trim().Length > 0)
        {
            _onOk?.Invoke(_value.Trim());
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }
}

/// <summary>Edits project.doop.</summary>
public sealed class ProjectSettingsWindow(EditorContext ctx)
{
    public bool Open;

    public void Draw()
    {
        if (!Open || ctx.Project is not { } p) return;
        ImGui.SetNextWindowSize(new Num.Vector2(460, 0), ImGuiCond.Appearing);
        if (ImGui.Begin("Project Settings", ref Open, ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.AlwaysAutoResize))
        {
            var name = p.Name; Gui.Label("Name"); if (Gui.InputString("##n", ref name)) p.Name = name;
            var start = p.StartScene; Gui.Label("Start scene", "The scene the game opens with.");
            if (ImGui.BeginCombo("##start", start))
            {
                foreach (var f in Directory.EnumerateFiles(p.Directory, "*.scene", SearchOption.AllDirectories))
                {
                    var rel = p.ToRelative(f);
                    if (DoopGames.Runtime.DoopProject.IsGeneratedPath(rel)) continue;
                    if (ImGui.Selectable(rel, rel == start)) p.StartScene = rel;
                }
                ImGui.EndCombo();
            }
            int w = p.WindowWidth, h = p.WindowHeight;
            Gui.Label("Window width"); if (ImGui.InputInt("##w", ref w, 16)) p.WindowWidth = Math.Clamp(w, 160, 7680);
            Gui.Label("Window height"); if (ImGui.InputInt("##h", ref h, 16)) p.WindowHeight = Math.Clamp(h, 120, 4320);
            bool b;
            b = p.Fullscreen; Gui.Label("Fullscreen"); if (ImGui.Checkbox("##fs", ref b)) p.Fullscreen = b;
            b = p.AllowResize; Gui.Label("Resizable window"); if (ImGui.Checkbox("##rs", ref b)) p.AllowResize = b;
            b = p.VSync; Gui.Label("VSync"); if (ImGui.Checkbox("##vs", ref b)) p.VSync = b;
            b = p.PixelArt; Gui.Label("Pixel art", "Crisp nearest-neighbour scaling instead of smooth filtering."); if (ImGui.Checkbox("##pa", ref b)) p.PixelArt = b;
            b = p.ShowGizmosInGame; Gui.Label("Gizmos in game", "Draw collider outlines in the running game, for debugging."); if (ImGui.Checkbox("##gz", ref b)) p.ShowGizmosInGame = b;
            ImGui.Separator();
            var ed = ctx.Settings.ExternalEditor;
            Gui.Label("Script editor", "Command used to open .cs files, e.g. 'code' for VS Code. Empty = system default.");
            if (Gui.InputString("##ed", ref ed)) ctx.Settings.ExternalEditor = ed;
            if (ImGui.Button("Save")) { p.Save(); ctx.Settings.Save(); Log.Info("Project settings saved."); }
        }
        ImGui.End();
    }
}

/// <summary>File > Build Game: makes a standalone copy of the game.</summary>
public sealed class BuildWindow(EditorContext ctx, FolderBrowser browser, Action<string> openFolder)
{
    public bool Open;
    private string _output = "";
    private string? _projectDir;
    private Task<Building.BuildResult>? _task;
    private Building.BuildResult? _last;

    public bool IsBuilding => _task is { IsCompleted: false };

    public void Show()
    {
        Open = true;
        if (ctx.Project != null && _projectDir != ctx.Project.Directory)
        {
            _projectDir = ctx.Project.Directory;
            _output = Building.GameBuilder.DefaultOutputDirectory(ctx.Project);
            _last = null;
        }
    }

    public void Draw()
    {
        if (_task is { IsCompleted: true })
        {
            _last = _task.IsFaulted ? new Building.BuildResult(false, _output, null, _task.Exception!.GetBaseException().Message) : _task.Result;
            _task = null;
            if (_last.Success) Log.Info(_last.Message); else Log.Error("Build failed: " + _last.Message);
            if (_last.Success && _runAfter) Run(_last);
        }
        if (!Open || ctx.Project is not { } p) return;
        ImGui.SetNextWindowSize(new Num.Vector2(560, 0), ImGuiCond.Appearing);
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.Appearing, new Num.Vector2(0.5f, 0.5f));
        if (ImGui.Begin("Build Game", ref Open, ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse))
        {
            ImGui.TextWrapped($"Makes a folder with everything needed to play '{p.Name}' without the editor: " +
                              "share the whole folder (zip it), and players run the executable inside.");
            ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
            ImGui.TextWrapped($"Builds for {PlatformName} (the system this editor runs on). Players need the .NET {Environment.Version.Major} runtime installed.");
            ImGui.PopStyleColor();
            ImGui.Spacing();
            Gui.Label("Output folder");
            ImGui.SetNextItemWidth(-80);
            Gui.InputString("##out", ref _output, 1024);
            ImGui.SameLine();
            if (ImGui.Button("Browse...", new Num.Vector2(-1, 0)))
                browser.Open("Build into which folder?", Directory.Exists(_output) ? _output : p.Directory, dir => _output = dir);
            ImGui.Spacing();
            ImGui.BeginDisabled(IsBuilding || ctx.IsPlaying);
            if (ImGui.Button("Build", new Num.Vector2(120, 0))) Start(p, run: false);
            ImGui.SameLine();
            if (ImGui.Button("Build and Run", new Num.Vector2(140, 0))) Start(p, run: true);
            ImGui.EndDisabled();
            if (ctx.IsPlaying) { ImGui.SameLine(); ImGui.TextDisabled("Stop play mode first."); }
            if (IsBuilding) { ImGui.SameLine(); ImGui.TextColored(Gui.Accent, "Building" + new string('.', (int)(ImGui.GetTime() * 3) % 4)); }

            if (_last is { } r)
            {
                ImGui.Separator();
                ImGui.PushTextWrapPos(0);
                if (r.Success) ImGui.TextColored(new Num.Vector4(0.5f, 0.9f, 0.5f, 1), r.Message);
                else ImGui.TextColored(new Num.Vector4(1f, 0.45f, 0.4f, 1), r.Message);
                ImGui.PopTextWrapPos();
                if (r.Success)
                {
                    if (ImGui.Button("Open Folder")) openFolder(r.OutputDirectory);
                    ImGui.SameLine();
                    if (ImGui.Button("Run")) Run(r);
                }
            }
        }
        ImGui.End();
    }

    private bool _runAfter;

    private static string PlatformName =>
        (OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : "this system")
        + " " + System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();

    private void Start(DoopGames.Runtime.DoopProject project, bool run)
    {
        if (ctx.IsDirty)
        {
            if (ctx.SaveScene()) Log.Info("Saved the scene before building.");
            else Log.Warn("The open scene has unsaved changes that won't be in the build (save it with File > Save Scene As).");
        }
        project.Save();
        _runAfter = run;
        _last = null;
        var output = _output;
        _task = Task.Run(() => Building.GameBuilder.Build(project, output));
    }

    private static void Run(Building.BuildResult r)
    {
        try
        {
            var start = r.Executable != null
                ? new System.Diagnostics.ProcessStartInfo(r.Executable)
                : new System.Diagnostics.ProcessStartInfo("dotnet", $"\"{Path.Combine(r.OutputDirectory, "DoopPlayer.dll")}\"");
            start.WorkingDirectory = r.OutputDirectory;
            System.Diagnostics.Process.Start(start);
        }
        catch (Exception ex) { Log.Exception(ex, "Running the build"); }
    }
}

/// <summary>A short in-editor guide for each skill level.</summary>
public sealed class GuideWindow
{
    public bool Open;

    public void Draw()
    {
        if (!Open) return;
        ImGui.SetNextWindowSize(new Num.Vector2(620, 520), ImGuiCond.Appearing);
        if (ImGui.Begin("Getting Started", ref Open, ImGuiWindowFlags.NoDocking))
        {
            if (ImGui.BeginTabBar("levels"))
            {
                if (ImGui.BeginTabItem("No code"))
                {
                    Wrap("1. Create objects from the GameObject menu (or the + in the Hierarchy). 'Player' gives you a ready-to-run platformer character.");
                    Wrap("2. Drag PNG files onto the window to import them, then drag them from Assets into the Scene view to make sprites.");
                    Wrap("3. Select an object and use Add Component in the Inspector. Physics: Rigidbody 2D makes things fall; colliders give them a shape. Behaviours: Platformer Controller, Top-Down Controller, Camera Follow, Ping-Pong Mover, Scene Loader...");
                    Wrap("4. Levels: GameObject > Tilemap, pick a Tileset image in the Inspector, click a tile in the palette and paint in the Scene view (Shift erases, Esc stops). Its Tilemap Collider 2D makes the tiles solid.");
                    Wrap("Animation: select a sprite and open the Animator tab (beside Scene and Game) to add an Animator. Add states (frame ranges), parameters, and arrows between states with conditions. Platformer/Top-Down controllers set Speed, Grounded, VelocityY and Jump for you. Click a frame under Events to play a sound or call a script method on that frame.");
                    Wrap("5. Text: GameObject > Text. For a score or HUD, drag it onto the Main Camera in the Hierarchy so it follows the view.");
                    Wrap("6. Press Play. Click the Game view to give it keyboard input. Press Stop and everything goes back to how it was.");
                    Wrap("Missed a jump? While playing, drag the timeline next to Play/Pause/Step to rewind, change values in the Inspector, then Resume to try again from that moment.");
                    Wrap("7. File > Build Game makes a folder you can zip and share. It runs without the editor.");
                    Wrap("Scene view: right/middle-drag to pan, wheel to zoom, W/E/R = move/rotate/scale, F = frame selection, Ctrl+D duplicate, Ctrl+Z undo.");
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("Scripting"))
                {
                    Wrap("Start from what works: right-click a built-in behaviour in the Inspector (e.g. Platformer Controller) > Eject to Script. Its code becomes your own script, swapped in with the same settings, ready to change.");
                    Wrap("Assets > Scripts > right-click > C# Script creates a component from a template. Save the file and the editor recompiles it in the background; errors show in the Console.");
                    Wrap("Public fields and properties appear in the Inspector and are saved. Decorate them with [Range(0, 10)], [Tooltip(\"...\")], [Header(\"...\")] or [HideInInspector].");
                    Code("""
                        public class Coin : Component
                        {
                            public int Value = 1;

                            public override void OnTriggerEnter(Collider2D other)
                            {
                                if (other.GameObject.Tag == "Player")
                                {
                                    Log.Info($"+{Value}");
                                    GameObject.Destroy();
                                }
                            }
                        }
                        """);
                    Wrap("Lifecycle: Awake, OnEnable, Start, FixedUpdate, Update, LateUpdate, OnDisable, OnDestroy. Physics: OnCollisionEnter/Exit, OnTriggerEnter/Exit. Input: Input.IsDown(Keys.Space), Input.GetAxis(\"Horizontal\"), Input.MouseWorldPosition.");
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("Advanced"))
                {
                    Wrap("A <Name>.Scripts.csproj is generated in your project so VS Code, Rider or Visual Studio give full IntelliSense.");
                    Wrap("Physics is Aether.Physics2D (a Box2D port). Rigidbody2D.Body gives you the raw body for joints, raycasts and more; Scene.Physics.World is the raw world.");
                    Wrap("Code-first: reference DoopGames.Engine from any MonoGame project, subclass DoopGame and override CreateInitialScene() to build scenes in code. Write your own Renderer subclasses to draw anything with SpriteBatch.");
                    Wrap("Scenes and prefabs are plain JSON: diff them, generate them, merge them.");
                    ImGui.EndTabItem();
                }
                ImGui.EndTabBar();
            }
        }
        ImGui.End();
    }

    private static void Wrap(string text)
    {
        ImGui.TextWrapped(text);
        ImGui.Spacing();
    }

    private static void Code(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Num.Vector4(0, 0, 0, 0.3f));
        var lines = text.Split('\n').Length;
        ImGui.BeginChild("code" + text.GetHashCode(), new Num.Vector2(0, lines * ImGui.GetTextLineHeightWithSpacing() + 12), ImGuiChildFlags.Borders);
        ImGui.TextColored(new Num.Vector4(0.7f, 0.9f, 0.7f, 1f), text);
        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.Spacing();
    }
}
