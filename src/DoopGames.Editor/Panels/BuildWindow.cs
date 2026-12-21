using System.Diagnostics;
using DoopGames.Editor.Building;
using DoopGames.Runtime;
using ImGuiNET;
using Num = System.Numerics;

namespace DoopGames.Editor.Panels;

/// <summary>File > Build Game: a standalone copy of the game for this computer, Xbox on PC, or Xbox consoles.</summary>
public sealed class BuildWindow(EditorContext ctx, FolderBrowser browser, Action<string> openFolder)
{
    public bool Open;
    private readonly PropertyDrawer _drawer = new(ctx);
    private BuildTarget _target = BuildTarget.ThisComputer;
    private string _output = "";
    private string? _projectDir;
    private Task<BuildResult>? _task;
    private BuildResult? _last;
    private volatile string _progress = "";
    private bool _runAfter;
    private int _recenterFrames = 2;
    private bool _packageAfter = true;
    private List<BuildIssue> _issues = new();
    private double _issuesCheckedAt = -10;

    public bool IsBuilding => _task is { IsCompleted: false };

    public void Show()
    {
        Open = true;
        _recenterFrames = 2;
        if (ctx.Project != null && _projectDir != ctx.Project.Directory)
        {
            _projectDir = ctx.Project.Directory;
            _output = GameBuilder.DefaultOutputDirectory(ctx.Project, _target);
            _last = null;
        }
    }

    public void Draw()
    {
        if (_task is { IsCompleted: true })
        {
            _last = _task.IsFaulted ? new BuildResult(false, _output, null, _task.Exception!.GetBaseException().Message) : _task.Result;
            _task = null;
            if (_last.Success) Log.Info(_last.Message); else Log.Error("Build failed: " + _last.Message);
            if (_last.Success && _runAfter && _target == BuildTarget.ThisComputer) Run(_last);
        }
        if (!Open || ctx.Project is not { } p) return;
        // Fixed width, height that follows the content (it changes with the target), at most 90% of the screen.
        ImGui.SetNextWindowSizeConstraints(new Num.Vector2(620, 0), new Num.Vector2(620, ImGui.GetMainViewport().Size.Y * 0.9f));
        // Re-centre when the window opens or the target changes (its height changes with the target).
        if (_recenterFrames > 0) { ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.Always, new Num.Vector2(0.5f, 0.5f)); _recenterFrames--; }
        if (ImGui.Begin("Build Game", ref Open, ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize))
        {
            DrawTargets(p);
            ImGui.Spacing();
            ImGui.PushTextWrapPos(0);
            ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
            ImGui.TextWrapped(_target switch
            {
                BuildTarget.XboxPC => "For the Microsoft Store, the Xbox app and PC Game Pass. Makes a self-contained Windows build laid out for the " +
                                      "Microsoft GDK, with its config and artwork, plus scripts that package it as .msixvc and install it for testing.",
                BuildTarget.XboxConsole => "For Xbox Series X|S and Xbox One. Makes the same GDK layout around a console build of the player, which " +
                                           "you make with MonoGame's Xbox platform (approved Xbox console developers only), plus packaging and dev kit scripts.",
                _ => $"A folder that runs on {PlatformName} (this computer's system). Zip it and share it; " +
                     (PlayerProvider.IsSelfContained(GameBuilder.BundledPlayerDirectory)
                         ? "players don't need to install anything."
                         : $"players need the .NET {Environment.Version.Major} runtime (editors run from source make builds that rely on it)."),
            });
            ImGui.PopStyleColor();
            ImGui.PopTextWrapPos();

            if (_target != BuildTarget.ThisComputer)
            {
                ImGui.Spacing();
                DrawXboxSettings(p);
                DrawChecklist(p);
            }

            ImGui.Spacing();
            Gui.Label("Output folder");
            ImGui.SetNextItemWidth(-80);
            Gui.InputString("##out", ref _output, 1024);
            ImGui.SameLine();
            if (ImGui.Button("Browse...", new Num.Vector2(-1, 0)))
                browser.Open("Build into which folder?", Directory.Exists(_output) ? _output : p.Directory, dir => _output = dir);

            if (_target != BuildTarget.ThisComputer && FindMakePkg() != null)
            {
                Gui.Label("Package too", "makepkg was found, so the build can be packaged straight away.");
                ImGui.Checkbox("##pkg", ref _packageAfter);
            }

            ImGui.Spacing();
            bool blocked = _issues.Any(i => i.IsError) && _target != BuildTarget.ThisComputer;
            ImGui.BeginDisabled(IsBuilding || ctx.IsPlaying || blocked);
            if (ImGui.Button("Build", new Num.Vector2(120, 0))) Start(p, run: false);
            if (_target == BuildTarget.ThisComputer)
            {
                ImGui.SameLine();
                if (ImGui.Button("Build and Run", new Num.Vector2(140, 0))) Start(p, run: true);
            }
            ImGui.EndDisabled();
            if (ctx.IsPlaying) { ImGui.SameLine(); ImGui.TextDisabled("Stop play mode first."); }
            if (IsBuilding)
            {
                ImGui.SameLine();
                ImGui.TextColored(Gui.Accent, (_progress.Length > 0 ? _progress : "Building") + new string('.', (int)(ImGui.GetTime() * 3) % 4));
            }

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
                    if (r.Executable != null)
                    {
                        ImGui.SameLine();
                        if (ImGui.Button("Run")) Run(r);
                    }
                }
            }
        }
        ImGui.End();
    }

    private void DrawTargets(DoopProject p)
    {
        foreach (var (target, label) in new[]
                 {
                     (BuildTarget.ThisComputer, "This computer"),
                     (BuildTarget.XboxPC, "Xbox PC / Microsoft Store"),
                     (BuildTarget.XboxConsole, "Xbox console"),
                 })
        {
            if (ImGui.RadioButton(label, _target == target) && _target != target)
            {
                // Keep a custom output folder; swap the default one for the new target's.
                if (_output == GameBuilder.DefaultOutputDirectory(p, _target)) _output = GameBuilder.DefaultOutputDirectory(p, target);
                _target = target;
                _last = null;
                _recenterFrames = 3; // auto-resize settles over a couple of frames
                _issuesCheckedAt = -10;
            }
            ImGui.SameLine(0, 18);
        }
        ImGui.NewLine();
    }

    private void DrawXboxSettings(DoopProject p)
    {
        var x = p.Xbox;
        bool changed = false;
        void Text(string label, string tip, Func<string> get, Action<string> set)
        {
            var v = get();
            Gui.Label(label, tip);
            ImGui.PushID(label);
            if (Gui.InputString("##v", ref v, 256)) { set(v); changed = true; }
            ImGui.PopID();
        }

        if (ImGui.CollapsingHeader("Name and artwork", ImGuiTreeNodeFlags.DefaultOpen))
        {
            Text("Display name", "Shown in the Xbox app, the Start menu and the console. Empty = the project name.", () => x.DisplayName, v => x.DisplayName = v);
            Text("Publisher name", "Your name or studio, as players see it.", () => x.PublisherDisplayName, v => x.PublisherDisplayName = v);
            Text("Description", "A short description for the system's app list.", () => x.Description, v => x.Description = v);
            Gui.Label("Logo", "A square PNG, 480 x 480 or bigger. All the sizes Xbox needs are made from it.");
            if (_drawer.AssetField("##logo", AssetKind.Texture, x.Logo, out var logo)) { x.Logo = logo; changed = true; }
            Gui.Label("Splash screen", "Optional 1920 x 1080 PNG shown while the game starts. Empty = the logo on the background colour.");
            if (_drawer.AssetField("##splash", AssetKind.Texture, x.SplashScreen, out var splash)) { x.SplashScreen = splash; changed = true; }
            var bg = ImageTools.ParseHex(x.BackgroundColor);
            var col = new Num.Vector3(bg.r / 255f, bg.g / 255f, bg.b / 255f);
            Gui.Label("Background colour", "Behind the logo on tiles and the splash screen.");
            if (ImGui.ColorEdit3("##bg", ref col))
            {
                x.BackgroundColor = $"#{(int)(col.X * 255):X2}{(int)(col.Y * 255):X2}{(int)(col.Z * 255):X2}";
                changed = true;
            }
            bool dark = x.ForegroundText == "dark";
            Gui.Label("Dark tile text", "Use dark text on the tile (for light background colours).");
            if (ImGui.Checkbox("##dark", ref dark)) { x.ForegroundText = dark ? "dark" : "light"; changed = true; }
        }
        if (ImGui.CollapsingHeader("Store identity (from Partner Center)"))
        {
            ImGui.PushTextWrapPos(0);
            ImGui.TextDisabled("Register the game in Partner Center and copy these from its product identity and Xbox services pages. " +
                               "The test defaults are fine for installing on your own PC or dev kit.");
            ImGui.PopTextWrapPos();
            Text("Identity name", "Package/Identity/Name. Empty = a test name made from the project name.", () => x.IdentityName, v => x.IdentityName = v);
            Text("Publisher", "Package/Identity/Publisher, starting with CN=.", () => x.Publisher, v => x.Publisher = v);
            Text("Version", "Four numbers, e.g. 1.0.0.0. Raise it for every upload.", () => x.Version, v => x.Version = v);
            Text("Title ID", "For Xbox services (sign-in, achievements).", () => x.TitleId, v => x.TitleId = v);
            Text("MSA App ID", "For Xbox services.", () => x.MsaAppId, v => x.MsaAppId = v);
            Text("Store ID", "The game's Store ID.", () => x.StoreId, v => x.StoreId = v);
        }
        if (_target == BuildTarget.XboxConsole && ImGui.CollapsingHeader("Console", ImGuiTreeNodeFlags.DefaultOpen))
        {
            int family = (int)x.Console;
            Gui.Label("Console");
            if (ImGui.Combo("##family", ref family, "Xbox Series X|S\0Xbox One\0")) { x.Console = (XboxConsole)family; changed = true; }
            var dir = ctx.Settings.XboxConsolePlayerDirectory;
            Gui.Label("Console player", "A folder with the player built for Xbox using MonoGame's console platform " +
                                        "(only available to approved Xbox console developers). See docs/publishing/xbox.md.");
            ImGui.SetNextItemWidth(-80);
            if (Gui.InputString("##cp", ref dir, 1024)) { ctx.Settings.XboxConsolePlayerDirectory = dir; ctx.Settings.Save(); changed = true; }
            ImGui.SameLine();
            if (ImGui.Button("Browse...##cp", new Num.Vector2(-1, 0)))
                browser.Open("Folder with the console build of the player", Directory.Exists(dir) ? dir : null,
                    d => { ctx.Settings.XboxConsolePlayerDirectory = d; ctx.Settings.Save(); _issuesCheckedAt = -10; });
        }
        if (changed) _issuesCheckedAt = -10;
    }

    /// <summary>Errors and warnings for the chosen Xbox target, rechecked every second (the logo is read from disk).</summary>
    private void DrawChecklist(DoopProject p)
    {
        if (ImGui.GetTime() - _issuesCheckedAt > 1)
        {
            _issues = XboxPackage.Validate(p, _target);
            if (_target == BuildTarget.XboxConsole)
            {
                var dir = ctx.Settings.XboxConsolePlayerDirectory;
                if (string.IsNullOrWhiteSpace(dir) || !File.Exists(Path.Combine(dir, "DoopPlayer.exe")))
                    _issues.Insert(0, new BuildIssue(true, "Set the console player folder (it should contain DoopPlayer.exe built for Xbox)."));
            }
            if (FindMakePkg() == null)
                _issues.Add(new BuildIssue(false, OperatingSystem.IsWindows()
                    ? "The Microsoft GDK (makepkg) wasn't found: the build will include package.cmd to run once it's installed."
                    : "Packaging needs Windows with the Microsoft GDK: copy the build to a Windows PC and run package.cmd there."));
            _issuesCheckedAt = ImGui.GetTime();
        }
        if (_issues.Count == 0) { ImGui.TextColored(new Num.Vector4(0.5f, 0.9f, 0.5f, 1), "Ready to build."); return; }
        ImGui.PushTextWrapPos(0);
        foreach (var issue in _issues)
        {
            ImGui.TextColored(issue.IsError ? new Num.Vector4(1f, 0.45f, 0.4f, 1) : Gui.Warning, issue.IsError ? "x" : "!");
            ImGui.SameLine();
            ImGui.TextWrapped(issue.Message);
        }
        ImGui.PopTextWrapPos();
    }

    private static string PlatformName =>
        (OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : "this system")
        + " " + System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();

    private void Start(DoopProject project, bool run)
    {
        if (ctx.IsDirty)
        {
            if (ctx.SaveScene()) Log.Info("Saved the scene before building.");
            else Log.Warn("The open scene has unsaved changes that won't be in the build (save it with File > Save Scene As).");
        }
        project.Save();
        _runAfter = run;
        _last = null;
        _progress = "";
        var output = _output;
        var target = _target;
        string? player = target == BuildTarget.XboxConsole ? ctx.Settings.XboxConsolePlayerDirectory : null;
        bool package = target != BuildTarget.ThisComputer && _packageAfter && FindMakePkg() != null;
        _task = Task.Run(() =>
        {
            var result = GameBuilder.Build(project, output, player, target, msg => _progress = msg);
            if (!result.Success || !package) return result;
            _progress = "Packaging with makepkg";
            var (ok, log) = RunPackageScript(result.OutputDirectory);
            return result with
            {
                Success = ok,
                Message = ok ? $"Built and packaged '{project.Name}': the package is in {Path.Combine(result.OutputDirectory, "Packages")}."
                             : "Built, but packaging failed: " + log,
            };
        });
    }

    /// <summary>makepkg.exe from the PATH or the GDK's install folder (Windows only), or null.</summary>
    public static string? FindMakePkg()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var candidates = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(d => Path.Combine(d.Trim('"'), "makepkg.exe")).ToList();
        if (Environment.GetEnvironmentVariable("GameDK") is { Length: > 0 } gdk) candidates.Add(Path.Combine(gdk, "bin", "makepkg.exe"));
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        candidates.Add(Path.Combine(pf86, "Microsoft GDK", "bin", "makepkg.exe"));
        return candidates.FirstOrDefault(File.Exists);
    }

    private static (bool ok, string log) RunPackageScript(string buildDir)
    {
        var makepkg = FindMakePkg()!;
        var psi = new ProcessStartInfo("cmd.exe", "/c package.cmd")
        {
            WorkingDirectory = buildDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.Environment["PATH"] = Path.GetDirectoryName(makepkg) + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        var lastLines = string.Join(" ", output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(3));
        return (p.ExitCode == 0, lastLines);
    }

    private static void Run(BuildResult r)
    {
        try
        {
            var start = r.Executable != null
                ? new ProcessStartInfo(r.Executable)
                : new ProcessStartInfo("dotnet", $"\"{Path.Combine(r.OutputDirectory, "DoopPlayer.dll")}\"");
            start.WorkingDirectory = r.OutputDirectory;
            Process.Start(start);
        }
        catch (Exception ex) { Log.Exception(ex, "Running the build"); }
    }
}
