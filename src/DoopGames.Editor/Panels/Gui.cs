using ImGuiNET;
using Microsoft.Xna.Framework;
using Num = System.Numerics;

namespace DoopGames.Editor.Panels;

/// <summary>Small helpers shared by the panels.</summary>
public static unsafe class Gui
{
    public const string ObjectPayload = "DOOP_OBJECT";
    public const string AssetPayload = "DOOP_ASSET";

    /// <summary>What's being dragged right now (ImGui payloads carry bytes; we keep the real object here).</summary>
    public static GameObject? DraggedObject;
    public static string? DraggedAsset;

    public static Num.Vector2 ToNum(this Vector2 v) => new(v.X, v.Y);
    public static Vector2 ToXna(this Num.Vector2 v) => new(v.X, v.Y);
    public static Num.Vector4 ToNum(this Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
    public static Color ToXna(this Num.Vector4 v) => new(v.X, v.Y, v.Z, v.W);
    public static uint ToU32(this Color c) => ImGui.GetColorU32(c.ToNum());

    public static readonly Num.Vector4 Muted = new(0.6f, 0.6f, 0.65f, 1f);
    public static readonly Num.Vector4 Warning = new(1f, 0.8f, 0.3f, 1f);
    public static readonly Num.Vector4 Error = new(1f, 0.42f, 0.42f, 1f);
    public static readonly Num.Vector4 Accent = new(0.45f, 0.7f, 1f, 1f);

    public static bool Accepted(ImGuiPayloadPtr payload) => payload.NativePtr != null;

    public static void DragObjectSource(GameObject go)
    {
        if (ImGui.BeginDragDropSource())
        {
            DraggedObject = go;
            ImGui.SetDragDropPayload(ObjectPayload, IntPtr.Zero, 0);
            ImGui.Text(go.Name);
            ImGui.EndDragDropSource();
        }
    }

    public static void DragAssetSource(string relativePath)
    {
        if (ImGui.BeginDragDropSource())
        {
            DraggedAsset = relativePath;
            ImGui.SetDragDropPayload(AssetPayload, IntPtr.Zero, 0);
            ImGui.Text(Path.GetFileName(relativePath));
            ImGui.EndDragDropSource();
        }
    }

    /// <summary>Call right after an item; returns the object dropped on it, if any.</summary>
    public static GameObject? AcceptObject()
    {
        GameObject? result = null;
        if (ImGui.BeginDragDropTarget())
        {
            if (Accepted(ImGui.AcceptDragDropPayload(ObjectPayload))) result = DraggedObject;
            ImGui.EndDragDropTarget();
        }
        return result;
    }

    public static string? AcceptAsset()
    {
        string? result = null;
        if (ImGui.BeginDragDropTarget())
        {
            if (Accepted(ImGui.AcceptDragDropPayload(AssetPayload))) result = DraggedAsset;
            ImGui.EndDragDropTarget();
        }
        return result;
    }

    public static void Tooltip(string? text)
    {
        if (!string.IsNullOrEmpty(text) && ImGui.IsItemHovered(ImGuiHoveredFlags.DelayShort))
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(ImGui.GetFontSize() * 30);
            ImGui.TextUnformatted(text);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
    }

    public static void HelpMarker(string text)
    {
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        Tooltip(text);
    }

    /// <summary>A label column on the left and the widget filling the rest, like a property grid.</summary>
    public static void Label(string label, string? tooltip = null)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        Tooltip(tooltip);
        ImGui.SameLine(LabelWidth);
        ImGui.SetNextItemWidth(-1);
    }

    public static float LabelWidth => Math.Max(110, ImGui.GetContentRegionAvail().X * 0.38f);

    public static bool InputString(string id, ref string value, uint max = 512, ImGuiInputTextFlags flags = 0)
    {
        value ??= "";
        return ImGui.InputText(id, ref value, max, flags);
    }

    /// <summary>Centred text, e.g. empty-state hints.</summary>
    public static void CenteredText(string text, Num.Vector4? color = null)
    {
        var avail = ImGui.GetContentRegionAvail();
        var size = ImGui.CalcTextSize(text, false, avail.X - 20);
        ImGui.SetCursorPos(ImGui.GetCursorPos() + new Num.Vector2(Math.Max(0, (avail.X - size.X) / 2), Math.Max(0, (avail.Y - size.Y) / 2)));
        ImGui.PushTextWrapPos(ImGui.GetCursorPos().X + avail.X - 20);
        if (color.HasValue) ImGui.TextColored(color.Value, text);
        else ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }
}

public abstract class Panel(EditorContext ctx, string title)
{
    protected EditorContext Ctx { get; } = ctx;
    public string Title { get; } = title;
    public bool Open = true;

    /// <summary>True while this window (or a child of it) has keyboard focus.</summary>
    public bool HasFocus { get; private set; }

    /// <summary>Where a window that isn't in the saved layout yet first docks (0 = floating).</summary>
    protected virtual uint DefaultDockId => 0;

    public void DrawWindow()
    {
        if (!Open) { HasFocus = false; return; }
        ImGui.SetNextWindowSize(new Num.Vector2(400, 300), ImGuiCond.FirstUseEver);
        if (DefaultDockId != 0) ImGui.SetNextWindowDockID(DefaultDockId, ImGuiCond.FirstUseEver);
        PushStyle();
        bool visible = ImGui.Begin(Title, ref Open, WindowFlags);
        PopStyle();
        HasFocus = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        if (visible) Draw();
        ImGui.End();
    }

    protected virtual ImGuiWindowFlags WindowFlags => ImGuiWindowFlags.None;
    protected virtual void PushStyle() { }
    protected virtual void PopStyle() { }
    protected abstract void Draw();
}
