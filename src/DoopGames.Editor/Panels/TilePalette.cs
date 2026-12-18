using DoopGames.Editor.ImGuiSupport;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Num = System.Numerics;

namespace DoopGames.Editor.Panels;

/// <summary>The tile picker and brush tools shown in the Inspector under a Tilemap.</summary>
public static class TilePalette
{
    public static string ToolName(TileTool tool) => tool switch
    {
        TileTool.Paint => "Brush",
        TileTool.Erase => "Eraser",
        TileTool.Rectangle => "Rectangle",
        _ => "Picker",
    };

    public static void Draw(EditorContext ctx, ImGuiRenderer imgui, Tilemap map)
    {
        var state = ctx.TilePaint;
        ImGui.Spacing();
        ImGui.TextColored(Gui.Accent, "Paint");

        // Big on/off switch, then the tools.
        bool active = state.Active;
        if (active) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.ButtonActive));
        if (ImGui.Button(active ? "Painting (Esc to stop)" : "Paint in Scene view (B)", new Num.Vector2(-1, 0))) state.Active = !active;
        if (active) ImGui.PopStyleColor();

        foreach (var (tool, label, tip) in new[]
                 {
                     (TileTool.Paint, ToolName(TileTool.Paint), "Click or drag to paint the chosen tile. Hold Shift to erase."),
                     (TileTool.Erase, ToolName(TileTool.Erase), "Click or drag to empty cells."),
                     (TileTool.Rectangle, ToolName(TileTool.Rectangle), "Drag a box to fill it. Hold Shift to erase a box."),
                     (TileTool.Pick, ToolName(TileTool.Pick), "Click a painted cell to choose its tile."),
                 })
        {
            bool on = state.Active && state.Tool == tool;
            if (on) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.ButtonActive));
            if (ImGui.Button(label)) { state.Tool = tool; state.Active = true; }
            if (on) ImGui.PopStyleColor();
            Gui.Tooltip(tip);
            ImGui.SameLine();
        }
        ImGui.NewLine();

        var tex = ctx.Assets?.GetTexture(map.Tileset);
        if (tex == null || string.IsNullOrEmpty(map.Tileset))
        {
            ImGui.TextWrapped("Pick a Tileset image above to see its tiles here.");
            return;
        }

        var grid = map.GetTilesetGrid();
        int count = grid.X * grid.Y;
        if (state.Tile >= count) state.Tile = 0;

        // The tileset image, scaled to fit, with a grid and the chosen tile highlighted.
        float avail = ImGui.GetContentRegionAvail().X - 4;
        float zoom = Math.Min(avail / tex.Width, 4f);
        if (zoom >= 1) zoom = MathF.Floor(zoom);
        var size = new Num.Vector2(tex.Width * zoom, tex.Height * zoom);
        var origin = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, origin + size, ImGui.GetColorU32(new Num.Vector4(0.12f, 0.12f, 0.14f, 1)));
        dl.AddImage(imgui.BindTexture(tex), origin, origin + size);
        ImGui.InvisibleButton("##tiles", Num.Vector2.Max(size, new Num.Vector2(1)));
        var cell = new Num.Vector2(map.TileSize.X * zoom, map.TileSize.Y * zoom);
        uint lines = ImGui.GetColorU32(new Num.Vector4(1, 1, 1, 0.15f));
        for (int x = 1; x < grid.X; x++) dl.AddLine(origin + new Num.Vector2(x * cell.X, 0), origin + new Num.Vector2(x * cell.X, grid.Y * cell.Y), lines);
        for (int y = 1; y < grid.Y; y++) dl.AddLine(origin + new Num.Vector2(0, y * cell.Y), origin + new Num.Vector2(grid.X * cell.X, y * cell.Y), lines);

        if (ImGui.IsItemHovered())
        {
            var local = ImGui.GetMousePos() - origin;
            int hx = (int)(local.X / cell.X), hy = (int)(local.Y / cell.Y);
            if (hx >= 0 && hy >= 0 && hx < grid.X && hy < grid.Y)
            {
                var min = origin + new Num.Vector2(hx * cell.X, hy * cell.Y);
                dl.AddRect(min, min + cell, ImGui.GetColorU32(new Num.Vector4(1, 1, 1, 0.6f)));
                ImGui.SetTooltip($"Tile {hy * grid.X + hx}");
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    state.Tile = hy * grid.X + hx;
                    state.Active = true;
                    if (state.Tool is TileTool.Erase or TileTool.Pick) state.Tool = TileTool.Paint;
                }
            }
        }
        var sel = origin + new Num.Vector2(state.Tile % grid.X * cell.X, state.Tile / grid.X * cell.Y);
        dl.AddRect(sel - new Num.Vector2(1), sel + cell + new Num.Vector2(1), ImGui.GetColorU32(Gui.Accent), 0, 0, 3);

        ImGui.TextDisabled($"Tile {state.Tile} of {count}  -  {map.Count} cells painted");
        if (map.Count > 0)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Clear All")) { ctx.RecordUndo("Clear Tilemap"); map.Clear(); }
        }
    }

    /// <summary>The part of the tileset texture (as 0-1 UVs) that shows a tile.</summary>
    public static (Num.Vector2 uv0, Num.Vector2 uv1) TileUv(Tilemap map, int tile, Microsoft.Xna.Framework.Graphics.Texture2D tex)
    {
        var grid = map.GetTilesetGrid();
        var r = map.GetSourceRect(tile, Math.Max(1, grid.X));
        return (new Num.Vector2(r.X / (float)tex.Width, r.Y / (float)tex.Height),
                new Num.Vector2(r.Right / (float)tex.Width, r.Bottom / (float)tex.Height));
    }
}
