using System.Diagnostics;
using DoopGames.Assets;
using DoopGames.Editor.ImGuiSupport;
using ImGuiNET;
using Num = System.Numerics;

namespace DoopGames.Editor.Panels;

/// <summary>Browses the project folder. Drag images into the Scene view to make sprites; drop files from your OS onto the window to import them.</summary>
public sealed class AssetsPanel(EditorContext ctx, ImGuiRenderer imgui) : Panel(ctx, "Assets")
{
    private string _folder = "Assets";
    private string? _selectedFile;
    private string _newName = "";
    private string? _pendingDelete;
    private float _thumb = 64;
    private enum NewKind { None, Folder, Script, Scene, Animator }
    private NewKind _creating;

    public string CurrentFolder => _folder;

    protected override void Draw()
    {
        var project = Ctx.Project;
        if (project == null) { Gui.CenteredText("No project open.", Gui.Muted); return; }
        var root = project.Directory;

        // Left: folder tree.
        ImGui.BeginChild("folders", new Num.Vector2(180, 0), ImGuiChildFlags.ResizeX | ImGuiChildFlags.Borders);
        foreach (var top in new[] { "Assets", "Scenes", "Scripts" })
        {
            Directory.CreateDirectory(Path.Combine(root, top));
            DrawFolder(root, top);
        }
        ImGui.EndChild();
        ImGui.SameLine();

        // Right: files in the current folder.
        ImGui.BeginChild("files");
        DrawFilesToolbar();
        ImGui.Separator();
        ImGui.BeginChild("grid");
        var full = Path.Combine(root, _folder);
        if (!Directory.Exists(full)) _folder = "Assets";
        else DrawFiles(full);

        // Right-click on empty space.
        if (ImGui.BeginPopupContextWindow("files_ctx", ImGuiPopupFlags.MouseButtonRight | ImGuiPopupFlags.NoOpenOverItems))
        {
            CreateMenuItems();
            ImGui.Separator();
            if (ImGui.MenuItem("Open Folder in File Manager")) OpenExternally(full);
            if (ImGui.MenuItem("Refresh")) Ctx.Assets?.InvalidateAll();
            ImGui.EndPopup();
        }
        ImGui.EndChild();
        ImGui.EndChild();

        DrawCreatePopup(full);
        DrawDeletePopup();
    }

    private void DrawFolder(string root, string rel)
    {
        var full = Path.Combine(root, rel);
        string[] subdirs;
        try { subdirs = Directory.GetDirectories(full).Where(d => !Path.GetFileName(d).StartsWith('.')).OrderBy(d => d).ToArray(); }
        catch { subdirs = Array.Empty<string>(); }

        var flags = ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.DefaultOpen;
        if (subdirs.Length == 0) flags |= ImGuiTreeNodeFlags.Leaf;
        if (rel == _folder) flags |= ImGuiTreeNodeFlags.Selected;
        bool open = ImGui.TreeNodeEx(Path.GetFileName(rel) + "##" + rel, flags);
        if (ImGui.IsItemClicked() && !ImGui.IsItemToggledOpen()) _folder = rel;
        if (open)
        {
            foreach (var d in subdirs) DrawFolder(root, Path.Combine(rel, Path.GetFileName(d)).Replace('\\', '/'));
            ImGui.TreePop();
        }
    }

    private void DrawFilesToolbar()
    {
        ImGui.TextDisabled(_folder);
        ImGui.SameLine();
        if (ImGui.SmallButton("New...")) ImGui.OpenPopup("new_menu");
        if (ImGui.BeginPopup("new_menu"))
        {
            CreateMenuItems();
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(100);
        ImGui.SliderFloat("##thumb", ref _thumb, 40, 128, "size");
        ImGui.SameLine();
        ImGui.TextDisabled("Tip: drop files onto the window to import them here.");
    }

    private void CreateMenuItems()
    {
        if (ImGui.MenuItem("Folder")) Begin(NewKind.Folder, "New Folder");
        if (ImGui.MenuItem("C# Script")) Begin(NewKind.Script, "NewScript");
        if (ImGui.MenuItem("Scene")) Begin(NewKind.Scene, "New Scene");
        if (ImGui.MenuItem("Animator Controller")) Begin(NewKind.Animator, "New Animator");
    }

    private void Begin(NewKind kind, string name)
    {
        _creating = kind;
        _newName = name;
    }

    private void DrawCreatePopup(string folderFull)
    {
        if (_creating != NewKind.None && !ImGui.IsPopupOpen("Create")) ImGui.OpenPopup("Create");
        if (!ImGui.BeginPopupModal("Create", ImGuiWindowFlags.AlwaysAutoResize)) return;
        ImGui.Text(_creating switch { NewKind.Folder => "Folder name", NewKind.Script => "Script (class) name", NewKind.Animator => "Controller name", _ => "Scene name" });
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        bool enter = Gui.InputString("##name", ref _newName, 128, ImGuiInputTextFlags.EnterReturnsTrue);
        if (enter || ImGui.Button("Create"))
        {
            try
            {
                switch (_creating)
                {
                    case NewKind.Folder:
                        Directory.CreateDirectory(Path.Combine(folderFull, _newName));
                        break;
                    case NewKind.Script when Ctx.Scripts != null:
                        var folder = _folder.StartsWith("Scripts") ? folderFull : null;
                        var path = Ctx.Scripts.CreateScript(_newName, folder);
                        Log.Info($"Created {Ctx.Project!.ToRelative(path)}. It compiles automatically; add it with Add Component > Scripts.");
                        OpenExternally(path);
                        break;
                    case NewKind.Animator:
                        var animFolder = _folder.StartsWith("Assets") ? _folder : "Assets/Animations";
                        var animPath = $"{animFolder}/{_newName}{AnimatorController.Extension}";
                        Directory.CreateDirectory(Path.GetDirectoryName(Ctx.Project!.ToFull(animPath))!);
                        File.WriteAllText(Ctx.Project.ToFull(animPath), AnimatorController.CreateDefault().ToJson());
                        Ctx.FocusWindowRequest = "open-animator:" + animPath;
                        break;
                    case NewKind.Scene:
                        var scenePath = _folder.StartsWith("Scenes") ? $"{_folder}/{_newName}.scene" : $"Scenes/{_newName}.scene";
                        Serialization.SceneSerializer.Save(Runtime.StarterScene.Create(), Ctx.Project!.ToFull(scenePath));
                        Ctx.OpenScene(scenePath);
                        break;
                }
            }
            catch (Exception ex) { Log.Exception(ex, "Create"); }
            _creating = NewKind.None;
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel")) { _creating = NewKind.None; ImGui.CloseCurrentPopup(); }
        ImGui.EndPopup();
    }

    private void DrawFiles(string folderFull)
    {
        string[] files;
        try { files = Directory.GetFiles(folderFull).Where(f => !Path.GetFileName(f).StartsWith('.')).OrderBy(f => f).ToArray(); }
        catch { return; }
        if (files.Length == 0)
        {
            ImGui.TextDisabled(_folder.StartsWith("Scripts")
                ? "No scripts yet. Right-click > C# Script to write your own component."
                : "Empty. Drop PNG/WAV files onto the window to import them.");
            return;
        }

        float cell = _thumb + 16;
        int columns = Math.Max(1, (int)(ImGui.GetContentRegionAvail().X / cell));
        if (ImGui.BeginTable("files", columns))
        {
            foreach (var file in files)
            {
                ImGui.TableNextColumn();
                DrawFile(file, cell);
            }
            ImGui.EndTable();
        }
    }

    private void DrawFile(string file, float cell)
    {
        var rel = Ctx.Project!.ToRelative(file);
        var ext = Path.GetExtension(file).ToLowerInvariant();
        ImGui.PushID(rel);
        var start = ImGui.GetCursorScreenPos();
        bool selected = _selectedFile == rel;
        if (ImGui.Selectable("##sel", selected, ImGuiSelectableFlags.AllowDoubleClick, new Num.Vector2(cell - 8, _thumb + 22)))
        {
            _selectedFile = rel;
            if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) OpenAsset(rel, file, ext);
        }
        Gui.DragAssetSource(rel);
        Gui.Tooltip(rel + Hint(ext));

        if (ImGui.BeginPopupContextItem())
        {
            if (ImGui.MenuItem("Open")) OpenAsset(rel, file, ext);
            if (ImGui.MenuItem("Open with System App")) OpenExternally(file);
            if (ImGui.MenuItem("Delete...")) _pendingDelete = file;
            ImGui.EndPopup();
        }

        // Icon / thumbnail.
        var dl = ImGui.GetWindowDrawList();
        var iconMin = start + new Num.Vector2((cell - 8 - _thumb) / 2, 2);
        var iconMax = iconMin + new Num.Vector2(_thumb, _thumb);
        if (AssetManager.TextureExtensions.Contains(ext) && Ctx.Assets?.GetTexture(rel) is { } tex)
        {
            float k = Math.Min(_thumb / tex.Width, _thumb / tex.Height);
            var sz = new Num.Vector2(tex.Width * k, tex.Height * k);
            var m = iconMin + (new Num.Vector2(_thumb) - sz) / 2;
            dl.AddImage(imgui.BindTexture(tex), m, m + sz);
        }
        else
        {
            var (label, color) = ext switch
            {
                ".scene" => ("SCENE", new Num.Vector4(0.4f, 0.65f, 1f, 1f)),
                ".prefab" => ("PREFAB", new Num.Vector4(0.45f, 0.85f, 1f, 1f)),
                ".cs" => ("C#", new Num.Vector4(0.6f, 0.85f, 0.4f, 1f)),
                ".wav" or ".ogg" => ("SOUND", new Num.Vector4(1f, 0.6f, 0.8f, 1f)),
                ".ttf" or ".otf" => ("FONT", new Num.Vector4(1f, 0.85f, 0.4f, 1f)),
                ".animator" => ("ANIM", new Num.Vector4(0.55f, 0.95f, 0.6f, 1f)),
                _ => ("FILE", new Num.Vector4(0.6f, 0.6f, 0.6f, 1f)),
            };
            dl.AddRectFilled(iconMin, iconMax, ImGui.GetColorU32(color with { W = 0.18f }), 6);
            dl.AddRect(iconMin, iconMax, ImGui.GetColorU32(color with { W = 0.6f }), 6);
            var ts = ImGui.CalcTextSize(label);
            dl.AddText(iconMin + (new Num.Vector2(_thumb) - ts) / 2, ImGui.GetColorU32(color), label);
        }
        var name = Path.GetFileName(file);
        var nameSize = ImGui.CalcTextSize(name);
        if (nameSize.X > cell - 10)
        {
            while (name.Length > 4 && ImGui.CalcTextSize(name + "...").X > cell - 10) name = name[..^1];
            name += "...";
            nameSize = ImGui.CalcTextSize(name);
        }
        dl.AddText(new Num.Vector2(start.X + (cell - 8 - nameSize.X) / 2, iconMax.Y + 2), ImGui.GetColorU32(ImGuiCol.Text), name);
        ImGui.PopID();
    }

    private static string Hint(string ext) => ext switch
    {
        ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" => "\nDrag into the Scene view to create a sprite, or onto a Texture field.",
        ".prefab" => "\nDrag into the Scene view to place a copy.",
        ".scene" => "\nDouble-click to open.",
        ".ttf" or ".otf" => "\nDrag onto a Text Renderer's Font field.",
        ".animator" => "\nDouble-click to edit in the Animator panel. Drag onto an Animator's Controller field.",
        ".cs" => "\nDouble-click to edit. Add it to an object with Add Component > Scripts.",
        _ => "",
    };

    private void OpenAsset(string rel, string full, string ext)
    {
        switch (ext)
        {
            case ".scene": Ctx.OpenScene(rel); break;
            case ".prefab": Ctx.InstantiatePrefab(rel, Microsoft.Xna.Framework.Vector2.Zero); break;
            case ".animator": Ctx.FocusWindowRequest = "open-animator:" + rel; break;
            default: OpenExternally(full); break;
        }
    }

    private void DrawDeletePopup()
    {
        if (_pendingDelete != null && !ImGui.IsPopupOpen("Delete?")) ImGui.OpenPopup("Delete?");
        if (!ImGui.BeginPopupModal("Delete?", ImGuiWindowFlags.AlwaysAutoResize)) return;
        ImGui.Text($"Delete {Path.GetFileName(_pendingDelete)}? This can't be undone.");
        if (ImGui.Button("Delete"))
        {
            try
            {
                File.Delete(_pendingDelete!);
                Ctx.Assets?.Invalidate(Ctx.Project!.ToRelative(_pendingDelete!));
            }
            catch (Exception ex) { Log.Exception(ex, "Delete"); }
            _pendingDelete = null;
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel")) { _pendingDelete = null; ImGui.CloseCurrentPopup(); }
        ImGui.EndPopup();
    }

    /// <summary>Copies files dropped onto the window into the current folder.</summary>
    public void ImportFiles(IEnumerable<string> paths)
    {
        if (Ctx.Project == null) return;
        var dest = Path.Combine(Ctx.Project.Directory, _folder);
        foreach (var src in paths)
        {
            try
            {
                if (Directory.Exists(src)) continue;
                var target = Path.Combine(dest, Path.GetFileName(src));
                if (Path.GetFullPath(src) == Path.GetFullPath(target)) continue;
                File.Copy(src, target, overwrite: true);
                Ctx.Assets?.Invalidate(Ctx.Project.ToRelative(target));
                Log.Info($"Imported {Ctx.Project.ToRelative(target)}");
            }
            catch (Exception ex) { Log.Exception(ex, $"Importing {src}"); }
        }
    }

    public void OpenExternally(string path)
    {
        try
        {
            var editor = Ctx.Settings.ExternalEditor;
            if (path.EndsWith(".cs") && !string.IsNullOrWhiteSpace(editor))
                Process.Start(new ProcessStartInfo(editor, $"\"{path}\"") { UseShellExecute = true });
            else if (OperatingSystem.IsLinux())
                Process.Start("xdg-open", path);
            else if (OperatingSystem.IsMacOS())
                Process.Start("open", path);
            else
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn($"Couldn't open {path}: {ex.Message}"); }
    }
}
