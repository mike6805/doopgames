using ImGuiNET;
using Num = System.Numerics;

namespace DoopGames.Editor.Panels;

/// <summary>The scene's object tree. Drag objects onto each other to parent them.</summary>
public sealed class HierarchyPanel(EditorContext ctx) : Panel(ctx, "Hierarchy")
{
    private string _filter = "";
    private (GameObject dragged, GameObject? newParent, int index)? _pendingMove;
    private GameObject? _scrollTo;

    public void RevealSelection() => _scrollTo = Ctx.Selected;

    protected override void Draw()
    {
        var scene = Ctx.ActiveScene;
        if (scene == null) { Gui.CenteredText("No scene open.", Gui.Muted); return; }

        if (ImGui.Button("+")) ImGui.OpenPopup("create_menu");
        Gui.Tooltip("Create a new object");
        if (ImGui.BeginPopup("create_menu"))
        {
            EditorMenus.CreateObjectItems(Ctx, null);
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        Gui.InputString("##filter", ref _filter, 64);
        if (string.IsNullOrEmpty(_filter) && !ImGui.IsItemActive())
        {
            var min = ImGui.GetItemRectMin();
            ImGui.GetWindowDrawList().AddText(min + new Num.Vector2(6, 3), ImGui.GetColorU32(ImGuiCol.TextDisabled), "Search...");
        }

        ImGui.BeginChild("tree");
        ImGui.TextDisabled(scene.Name + (Ctx.IsDirty && !Ctx.IsPlaying ? " *" : ""));
        if (_filter.Length > 0)
        {
            foreach (var go in scene.HierarchyOrder().Where(g => g.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase)))
                DrawNode(go, flat: true);
        }
        else
        {
            var roots = scene.RootObjects.ToArray();
            for (int i = 0; i < roots.Length; i++) DrawNode(roots[i], flat: false);
        }

        // Empty space: drop to un-parent, click to deselect, right-click to create.
        var avail = ImGui.GetContentRegionAvail();
        ImGui.InvisibleButton("##empty", new Num.Vector2(Math.Max(1, avail.X), Math.Max(40, avail.Y)));
        if (ImGui.IsItemClicked()) Ctx.Select(null);
        if (Gui.AcceptObject() is { } dropped && dropped.Scene == scene)
            _pendingMove = (dropped, null, scene.RootObjects.Count);
        if (ImGui.BeginPopupContextItem("empty_menu"))
        {
            EditorMenus.CreateObjectItems(Ctx, null);
            if (Ctx.CanPaste && ImGui.MenuItem("Paste", "Ctrl+V")) Ctx.Paste();
            ImGui.EndPopup();
        }
        ImGui.EndChild();

        if (_pendingMove is { } move)
        {
            _pendingMove = null;
            ApplyMove(move.dragged, move.newParent, move.index);
        }
    }

    private void DrawNode(GameObject go, bool flat)
    {
        var flags = ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.OpenOnDoubleClick | ImGuiTreeNodeFlags.SpanAvailWidth;
        if (flat || go.Transform.ChildCount == 0) flags |= ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.NoTreePushOnOpen;
        if (go == Ctx.Selected) flags |= ImGuiTreeNodeFlags.Selected;

        if (_scrollTo != null && _scrollTo.Transform.IsChildOf(go.Transform)) ImGui.SetNextItemOpen(true);

        bool inactive = !go.ActiveInHierarchy;
        if (inactive) ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
        var label = go.Name;
        if (go.GetComponent<Serialization.MissingComponent>() != null) label += "  (!)";
        bool open = ImGui.TreeNodeEx($"{label}##{go.Id}", flags);
        if (inactive) ImGui.PopStyleColor();

        if (_scrollTo == go) { ImGui.SetScrollHereY(); _scrollTo = null; }
        if (ImGui.IsItemClicked(ImGuiMouseButton.Left) && !ImGui.IsItemToggledOpen()) Ctx.Select(go);
        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) Ctx.FocusWindowRequest = "frame-selected";

        Gui.DragObjectSource(go);
        if (Gui.AcceptObject() is { } dropped && dropped != go && !go.Transform.IsChildOf(dropped.Transform))
            _pendingMove = (dropped, go, -1);

        if (ImGui.BeginPopupContextItem())
        {
            Ctx.Select(go);
            if (ImGui.BeginMenu("Create Child"))
            {
                EditorMenus.CreateObjectItems(Ctx, go);
                ImGui.EndMenu();
            }
            ImGui.Separator();
            if (ImGui.MenuItem("Duplicate", "Ctrl+D")) Ctx.DuplicateSelected();
            if (ImGui.MenuItem("Copy", "Ctrl+C")) Ctx.CopySelected();
            if (Ctx.CanPaste && ImGui.MenuItem("Paste", "Ctrl+V")) Ctx.Paste();
            if (ImGui.MenuItem("Delete", "Del")) Ctx.DeleteSelected();
            ImGui.Separator();
            int sibling = go.Transform.GetSiblingIndex();
            if (ImGui.MenuItem("Move Up", null, false, sibling > 0)) _pendingMove = (go, go.Parent, sibling - 1);
            if (ImGui.MenuItem("Move Down")) _pendingMove = (go, go.Parent, sibling + 2);
            if (go.Parent != null && ImGui.MenuItem("Unparent")) _pendingMove = (go, null, -1);
            ImGui.Separator();
            if (ImGui.MenuItem("Save as Prefab...")) Ctx.FocusWindowRequest = "save-prefab";
            ImGui.EndPopup();
        }

        if (!flat && open && go.Transform.ChildCount > 0)
        {
            foreach (var child in go.Transform.Children.ToArray()) DrawNode(child.GameObject, false);
            ImGui.TreePop();
        }
    }

    private void ApplyMove(GameObject go, GameObject? parent, int index)
    {
        var scene = go.Scene;
        if (scene == null) return;
        Ctx.RecordUndo($"Move {go.Name}");
        try
        {
            if (parent == null)
            {
                if (go.Parent != null) go.Transform.SetParent(null);
                if (index >= 0) scene.SetRootIndex(go, index);
            }
            else go.Transform.SetParent(parent.Transform, keepWorldPosition: true, index);
        }
        catch (InvalidOperationException ex) { Log.Warn(ex.Message); }
    }
}
