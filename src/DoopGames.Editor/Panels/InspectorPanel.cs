using DoopGames.Serialization;
using ImGuiNET;
using Num = System.Numerics;

namespace DoopGames.Editor.Panels;

/// <summary>Shows and edits the selected GameObject's components (or the scene settings when nothing is selected).</summary>
public sealed class InspectorPanel : Panel
{
    private readonly PropertyDrawer _drawer;
    private readonly ImGuiSupport.ImGuiRenderer _imgui;
    private string _componentSearch = "";

    public InspectorPanel(EditorContext ctx, ImGuiSupport.ImGuiRenderer imgui) : base(ctx, "Inspector")
    {
        _drawer = new PropertyDrawer(ctx);
        _imgui = imgui;
    }

    protected override void Draw()
    {
        var go = Ctx.Selected;
        if (go == null || go.IsDestroyed)
        {
            DrawSceneSettings();
            return;
        }

        if (Ctx.IsPlaying)
            ImGui.TextColored(Gui.Warning, "Playing: changes here are undone when you press Stop.");

        // Header: active, name, tag.
        bool active = go.Active;
        if (ImGui.Checkbox("##active", ref active)) { Ctx.RecordUndoForWidget("Toggle Active"); go.Active = active; }
        Gui.Tooltip("Active: inactive objects (and their children) don't update or draw.");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        var name = go.Name;
        if (Gui.InputString("##name", ref name, 128)) { Ctx.RecordUndoForWidget("Rename"); go.Name = name; }

        Gui.Label("Tag", "A label scripts can search for, e.g. Scene.FindWithTag(\"Player\").");
        var tag = go.Tag;
        if (Gui.InputString("##tag", ref tag, 64)) { Ctx.RecordUndoForWidget("Change Tag"); go.Tag = tag; }
        ImGui.Separator();

        Component? remove = null;
        int moveFrom = -1, moveTo = -1;
        var components = go.Components.ToArray();
        for (int i = 0; i < components.Length; i++)
        {
            var c = components[i];
            ImGui.PushID(i);
            var res = DrawComponent(c, i, components.Length);
            if (res == ComponentAction.Remove) remove = c;
            else if (res == ComponentAction.MoveUp) { moveFrom = i; moveTo = i - 1; }
            else if (res == ComponentAction.MoveDown) { moveFrom = i; moveTo = i + 1; }
            ImGui.PopID();
        }
        if (remove != null)
        {
            Ctx.RecordUndo($"Remove {remove.GetType().Name}");
            if (Ctx.IsPlaying) go.RemoveComponent(remove); else go.RemoveComponentImmediate(remove);
        }
        if (moveFrom >= 0)
        {
            Ctx.RecordUndo("Reorder Components");
            go.MoveComponent(components[moveFrom], moveTo);
        }

        ImGui.Spacing();
        DrawAddComponent(go);
    }

    private enum ComponentAction { None, Remove, MoveUp, MoveDown }

    private ComponentAction DrawComponent(Component c, int index, int count)
    {
        var action = ComponentAction.None;
        var type = c.GetType();
        bool isTransform = c is Transform;
        string title = c is MissingComponent mc ? $"Missing: {mc.TypeName}" : SerializedMember.Nicify(type.Name);

        float right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        ImGui.SetNextItemOpen(true, ImGuiCond.FirstUseEver);
        bool open = ImGui.CollapsingHeader($"{title}###comp", ImGuiTreeNodeFlags.AllowOverlap);

        if (ImGui.BeginPopupContextItem("comp_menu"))
        {
            if (!isTransform && ImGui.MenuItem("Remove Component")) action = ComponentAction.Remove;
            if (!isTransform && index > 1 && ImGui.MenuItem("Move Up")) action = ComponentAction.MoveUp;
            if (!isTransform && index < count - 1 && ImGui.MenuItem("Move Down")) action = ComponentAction.MoveDown;
            if (!isTransform && c is not MissingComponent && ImGui.MenuItem("Reset to Defaults"))
            {
                Ctx.RecordUndo($"Reset {type.Name}");
                var fresh = Activator.CreateInstance(type)!;
                foreach (var m in SerializedMember.For(type)) m.SetValue(c, m.GetValue(fresh));
                Validate(c);
            }
            if (!Ctx.IsPlaying && Scripting.ComponentEjector.CanEject(type))
            {
                ImGui.Separator();
                if (ImGui.MenuItem("Eject to Script...")) Ctx.FocusWindowRequest = "eject:" + type.FullName;
                Gui.Tooltip("Copy this built-in's code into your Scripts folder as your own component, and use it here instead. " +
                            "Then change anything about how it works.");
            }
            if (c.GetType().Assembly != typeof(Component).Assembly && ImGui.MenuItem("Edit Script"))
                Ctx.FocusWindowRequest = "open-script:" + type.Name;
            ImGui.EndPopup();
        }

        // Enabled toggle and remove button on the header line.
        if (!isTransform)
        {
            ImGui.SameLine(right - 52);
            bool enabled = c.Enabled;
            if (ImGui.Checkbox("##enabled", ref enabled)) { Ctx.RecordUndoForWidget("Toggle Component"); c.Enabled = enabled; }
            Gui.Tooltip("Enabled");
            ImGui.SameLine(right - 22);
            if (ImGui.SmallButton("x")) action = ComponentAction.Remove;
            Gui.Tooltip("Remove component");
        }

        if (!open) return action;

        ImGui.Indent(4);
        if (c is MissingComponent missing)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Gui.Warning, $"The script '{missing.TypeName}' can't be found or has compile errors. " +
                                           "Its saved values are kept; fix or restore the script and they come back.");
            ImGui.PopTextWrapPos();
        }
        else
        {
            foreach (var m in SerializedMember.For(type))
            {
                if (m.Hidden) continue;
                if (m.Header != null)
                {
                    ImGui.Spacing();
                    ImGui.TextColored(Gui.Accent, m.Header);
                }
                ImGui.PushID(m.Name);
                Gui.Label(m.DisplayName, m.Tooltip);
                object? value;
                try { value = m.GetValue(c); }
                catch (Exception ex) { ImGui.TextColored(Gui.Error, ex.GetBaseException().Message); ImGui.PopID(); continue; }

                if (_drawer.Draw(m.DisplayName, m.Type, value, m, out var newValue))
                {
                    Ctx.RecordUndoForWidget($"Edit {m.DisplayName}");
                    try
                    {
                        m.SetValue(c, newValue);
                        Validate(c);
                    }
                    catch (Exception ex) { Log.Exception(ex, $"Setting {type.Name}.{m.Name}"); }
                }
                ImGui.PopID();
            }
            if (c is SpriteRenderer sr && Ctx.Assets?.GetTexture(sr.Texture) is { } tex && !string.IsNullOrEmpty(sr.Texture))
                ImGui.TextDisabled($"{tex.Width} x {tex.Height} px, frame {sr.FrameSize.X} x {sr.FrameSize.Y}");
            if (c is Tilemap map) TilePalette.Draw(Ctx, _imgui, map);
            if (c is Animator anim)
            {
                if (Ctx.IsPlaying && anim.CurrentState.Length > 0)
                    ImGui.TextColored(new Num.Vector4(0.5f, 0.95f, 0.55f, 1), $"Playing: {anim.CurrentState} ({anim.NormalizedTime % 1:P0})");
                if (string.IsNullOrEmpty(anim.Controller))
                {
                    if (ImGui.Button("Create Controller...")) Ctx.FocusWindowRequest = "Animator";
                    Gui.Tooltip("Opens the Animator panel, where you can create a controller for this object.");
                }
                else if (ImGui.Button("Open in Animator panel")) Ctx.FocusWindowRequest = "open-animator:" + anim.Controller;
            }
        }
        ImGui.Unindent(4);
        ImGui.Spacing();
        return action;
    }

    private static void Validate(Component c)
    {
        try { c.OnValidate(); }
        catch (Exception ex) { Log.Exception(ex, $"{c.GetType().Name}.OnValidate"); }
    }

    private void DrawAddComponent(GameObject go)
    {
        float w = Math.Min(260, ImGui.GetContentRegionAvail().X);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (ImGui.GetContentRegionAvail().X - w) / 2);
        if (ImGui.Button("Add Component", new Num.Vector2(w, 0)))
        {
            _componentSearch = "";
            ImGui.OpenPopup("add_component");
        }
        if (!ImGui.BeginPopup("add_component")) return;

        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(260);
        Gui.InputString("##search", ref _componentSearch, 64);
        ImGui.Separator();

        var types = ComponentTypes.All.Select(t => (type: t, path: ComponentTypes.MenuPath(t))).OrderBy(x => x.path).ToList();
        Type? chosen = null;
        if (_componentSearch.Length > 0)
        {
            foreach (var (t, path) in types)
                if (path.Contains(_componentSearch, StringComparison.OrdinalIgnoreCase) && ImGui.Selectable(path))
                    chosen = t;
        }
        else
        {
            foreach (var group in types.GroupBy(x => x.path.Contains('/') ? x.path[..x.path.LastIndexOf('/')] : "Misc"))
            {
                if (!ImGui.BeginMenu(group.Key)) continue;
                foreach (var (t, path) in group)
                {
                    if (ImGui.MenuItem(path[(path.LastIndexOf('/') + 1)..])) chosen = t;
                    if (ImGui.IsItemHovered() && System.Reflection.CustomAttributeExtensions.GetCustomAttribute<TooltipAttribute>(t) is { } tt)
                        ImGui.SetTooltip(tt.Text);
                }
                ImGui.EndMenu();
            }
            if (!types.Any(x => x.path.StartsWith("Scripts/")))
                ImGui.TextDisabled("Your scripts appear under Scripts.");
        }

        if (chosen != null)
        {
            Ctx.RecordUndo($"Add {chosen.Name}");
            try { go.AddComponent(chosen); }
            catch (Exception ex) { Log.Error(ex.Message); }
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    private void DrawSceneSettings()
    {
        var scene = Ctx.ActiveScene;
        if (scene == null)
        {
            Gui.CenteredText("No scene open.", Gui.Muted);
            return;
        }
        ImGui.TextColored(Gui.Accent, $"Scene: {scene.Name}");
        ImGui.TextDisabled("Select an object to edit it. These settings apply to the whole scene.");
        ImGui.Separator();
        foreach (var m in SerializedMember.For(typeof(SceneSettings)))
        {
            ImGui.PushID(m.Name);
            Gui.Label(m.DisplayName);
            if (_drawer.Draw(m.DisplayName, m.Type, m.GetValue(scene.Settings), m, out var nv))
            {
                Ctx.RecordUndoForWidget($"Edit {m.DisplayName}");
                m.SetValue(scene.Settings, nv);
            }
            ImGui.PopID();
        }
    }
}
