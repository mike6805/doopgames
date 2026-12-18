using ImGuiNET;

namespace DoopGames.Editor;

public static class EditorMenus
{
    /// <summary>The "create object" items used by the GameObject menu and the Hierarchy.</summary>
    public static void CreateObjectItems(EditorContext ctx, GameObject? parent)
    {
        void Item(string label, EditorContext.NewObjectKind kind, string? tip = null)
        {
            if (ImGui.MenuItem(label)) ctx.CreateObject(kind, parent?.Transform.Position, parent);
            if (tip != null && ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
        }
        Item("Empty", EditorContext.NewObjectKind.Empty, "An object with only a Transform. Good as a parent/group.");
        ImGui.Separator();
        Item("Sprite", EditorContext.NewObjectKind.Sprite, "Shows an image. Pick the texture in the Inspector.");
        Item("Tilemap", EditorContext.NewObjectKind.Tilemap, "A grid of tiles you paint in the Scene view. Solid by default (remove its Tilemap Collider 2D for decoration).");
        Item("Text", EditorContext.NewObjectKind.Text, "Shows text. Put it under the Camera to make a HUD that follows the view.");
        Item("Rectangle", EditorContext.NewObjectKind.Rectangle, "A solid-colour rectangle.");
        Item("Circle", EditorContext.NewObjectKind.Circle, "A solid-colour circle.");
        Item("Camera", EditorContext.NewObjectKind.Camera);
        ImGui.Separator();
        Item("Player (platformer)", EditorContext.NewObjectKind.Player, "A character that runs (A/D, arrows) and jumps (Space).");
        Item("Physics Box", EditorContext.NewObjectKind.PhysicsBox, "A box that falls and collides.");
        Item("Physics Ball", EditorContext.NewObjectKind.PhysicsCircle, "A bouncy ball.");
        Item("Wall / Platform", EditorContext.NewObjectKind.StaticWall, "A solid object that never moves.");
        Item("Trigger Zone", EditorContext.NewObjectKind.Trigger, "An invisible area that calls OnTriggerEnter when something enters.");
    }
}
