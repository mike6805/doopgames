using System.Collections;
using DoopGames.Assets;
using DoopGames.Serialization;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Num = System.Numerics;

namespace DoopGames.Editor.Panels;

/// <summary>Draws an ImGui widget for any value type Doop can save. Returns true when the user changed it.</summary>
public sealed class PropertyDrawer(EditorContext ctx)
{
    private string _assetFilter = "";

    public bool Draw(string label, Type type, object? value, SerializedMember? member, out object? newValue)
    {
        newValue = value;
        var id = "##" + label;
        float speed = DragSpeed(value);

        if (type == typeof(float))
        {
            float v = (float)(value ?? 0f);
            bool ch = member?.Range is { } r ? ImGui.SliderFloat(id, ref v, r.Min, r.Max, "%.4g") : ImGui.DragFloat(id, ref v, speed, 0, 0, "%.5g");
            if (ch) newValue = v;
            return ch;
        }
        if (type == typeof(double))
        {
            float v = (float)(double)(value ?? 0d);
            bool ch = ImGui.DragFloat(id, ref v, speed, 0, 0, "%.4g");
            if (ch) newValue = (double)v;
            return ch;
        }
        if (type == typeof(int))
        {
            int v = (int)(value ?? 0);
            bool ch = member?.Range is { } r ? ImGui.SliderInt(id, ref v, (int)r.Min, (int)r.Max) : ImGui.DragInt(id, ref v, 0.2f);
            if (ch) newValue = v;
            return ch;
        }
        if (type == typeof(long))
        {
            int v = (int)(long)(value ?? 0L);
            bool ch = ImGui.DragInt(id, ref v);
            if (ch) newValue = (long)v;
            return ch;
        }
        if (type == typeof(bool))
        {
            bool v = (bool)(value ?? false);
            bool ch = ImGui.Checkbox(id, ref v);
            if (ch) newValue = v;
            return ch;
        }
        if (type == typeof(string))
        {
            var s = (string?)value ?? "";
            if (member?.AssetPath is { } asset) return DrawAssetPicker(id, asset.Kind, s, out newValue);
            bool ch = member?.Multiline is { } ml
                ? ImGui.InputTextMultiline(id, ref s, 4096, new Num.Vector2(-1, ImGui.GetTextLineHeight() * (ml.Lines + 0.6f)))
                : Gui.InputString(id, ref s);
            if (ch) newValue = s;
            return ch;
        }
        if (type.IsEnum)
        {
            var names = Enum.GetNames(type);
            int idx = Array.IndexOf(names, value?.ToString());
            bool ch = false;
            if (ImGui.BeginCombo(id, idx >= 0 ? SerializedMember.Nicify(names[idx]) : value?.ToString() ?? ""))
            {
                for (int i = 0; i < names.Length; i++)
                    if (ImGui.Selectable(SerializedMember.Nicify(names[i]), i == idx))
                    {
                        newValue = Enum.Parse(type, names[i]);
                        ch = i != idx;
                    }
                ImGui.EndCombo();
            }
            return ch;
        }
        if (type == typeof(Vector2))
        {
            var v = ((Vector2)(value ?? Vector2.Zero)).ToNum();
            bool ch = ImGui.DragFloat2(id, ref v, speed, 0, 0, "%.5g");
            if (ch) newValue = v.ToXna();
            return ch;
        }
        if (type == typeof(Vector3))
        {
            var x = (Vector3)(value ?? Vector3.Zero);
            var v = new Num.Vector3(x.X, x.Y, x.Z);
            bool ch = ImGui.DragFloat3(id, ref v, speed, 0, 0, "%.5g");
            if (ch) newValue = new Vector3(v.X, v.Y, v.Z);
            return ch;
        }
        if (type == typeof(Color))
        {
            var v = ((Color)(value ?? Color.White)).ToNum();
            bool ch = ImGui.ColorEdit4(id, ref v, ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf);
            if (ch) newValue = v.ToXna();
            return ch;
        }
        if (type == typeof(Point))
        {
            var p = (Point)(value ?? Point.Zero);
            var arr = new[] { p.X, p.Y };
            bool ch = ImGui.DragInt2(id, ref arr[0]);
            if (ch) newValue = new Point(arr[0], arr[1]);
            return ch;
        }
        if (type == typeof(Rectangle))
        {
            var r = (Rectangle)(value ?? Rectangle.Empty);
            var arr = new[] { r.X, r.Y, r.Width, r.Height };
            bool ch = ImGui.DragInt4(id, ref arr[0]);
            if (ch) newValue = new Rectangle(arr[0], arr[1], arr[2], arr[3]);
            return ch;
        }
        if (type == typeof(GameObject)) return DrawObjectPicker(id, (GameObject?)value, out newValue);
        if (typeof(Component).IsAssignableFrom(type)) return DrawComponentPicker(id, type, (Component?)value, out newValue);
        if (ValueSerializer.IsList(type, out var element)) return DrawList(label, type, element, value as IList, member, out newValue);

        ImGui.TextDisabled($"({type.Name})");
        return false;
    }

    private static float DragSpeed(object? value) => value switch
    {
        float f => Math.Clamp(Math.Abs(f) * 0.01f, 0.05f, 10f),
        Vector2 v => Math.Clamp(Math.Max(Math.Abs(v.X), Math.Abs(v.Y)) * 0.01f, 0.1f, 10f),
        _ => 0.1f,
    };

    /// <summary>A file picker for one kind of asset (also accepts files dragged from the Assets panel).</summary>
    public bool AssetField(string id, AssetKind kind, string current, out string value)
    {
        bool changed = DrawAssetPicker(id, kind, current, out var v);
        value = v as string ?? "";
        return changed;
    }

    private bool DrawAssetPicker(string id, AssetKind kind, string current, out object? newValue)
    {
        newValue = current;
        bool changed = false;
        var exts = kind switch
        {
            AssetKind.Texture => AssetManager.TextureExtensions,
            AssetKind.Sound => AssetManager.SoundExtensions,
            AssetKind.Prefab => new[] { ".prefab" },
            AssetKind.Scene => new[] { ".scene" },
            AssetKind.Font => AssetManager.FontExtensions,
            AssetKind.Animator => new[] { AnimatorController.Extension },
            _ => Array.Empty<string>(),
        };
        string preview = string.IsNullOrEmpty(current) ? "(none)" : Path.GetFileName(current);
        if (ImGui.BeginCombo(id, preview, ImGuiComboFlags.HeightLarge))
        {
            ImGui.SetNextItemWidth(-1);
            if (ImGui.IsWindowAppearing()) { ImGui.SetKeyboardFocusHere(); _assetFilter = ""; }
            Gui.InputString("##filter", ref _assetFilter, 128);
            if (ImGui.Selectable("(none)", string.IsNullOrEmpty(current))) { newValue = ""; changed = current != ""; }
            if (ctx.Project != null)
                foreach (var file in FindAssets(ctx.Project.Directory, exts))
                {
                    var rel = ctx.Project.ToRelative(file);
                    if (_assetFilter.Length > 0 && !rel.Contains(_assetFilter, StringComparison.OrdinalIgnoreCase)) continue;
                    if (ImGui.Selectable(rel, rel == current)) { newValue = rel; changed = rel != current; }
                }
            ImGui.EndCombo();
        }
        Gui.Tooltip(string.IsNullOrEmpty(current) ? "Pick a file, or drag one here from the Assets panel." : current);
        if (Gui.AcceptAsset() is { } dropped && (exts.Length == 0 || exts.Contains(Path.GetExtension(dropped).ToLowerInvariant())))
        {
            newValue = dropped;
            changed = dropped != current;
        }
        return changed;
    }

    private static IEnumerable<string> FindAssets(string root, string[] exts)
    {
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories); }
        catch { yield break; }
        foreach (var f in files.OrderBy(f => f))
        {
            var rel = Path.GetRelativePath(root, f);
            if (DoopGames.Runtime.DoopProject.IsGeneratedPath(rel)) continue;
            if (exts.Length == 0 || exts.Contains(Path.GetExtension(f).ToLowerInvariant())) yield return f;
        }
    }

    private bool DrawObjectPicker(string id, GameObject? current, out object? newValue)
    {
        newValue = current;
        bool changed = false;
        if (ImGui.BeginCombo(id, current?.Name ?? "(none)", ImGuiComboFlags.HeightLarge))
        {
            if (ImGui.Selectable("(none)", current == null)) { newValue = null; changed = current != null; }
            foreach (var go in ctx.ActiveScene?.HierarchyOrder() ?? Enumerable.Empty<GameObject>())
                if (ImGui.Selectable($"{go.Name}##{go.Id}", go == current)) { newValue = go; changed = go != current; }
            ImGui.EndCombo();
        }
        Gui.Tooltip("Pick an object, or drag one here from the Hierarchy.");
        if (Gui.AcceptObject() is { } dropped) { newValue = dropped; changed = dropped != current; }
        return changed;
    }

    private bool DrawComponentPicker(string id, Type type, Component? current, out object? newValue)
    {
        newValue = current;
        bool changed = false;
        if (ImGui.BeginCombo(id, current == null ? $"(none: {type.Name})" : $"{current.GameObject.Name} ({type.Name})"))
        {
            if (ImGui.Selectable("(none)", current == null)) { newValue = null; changed = current != null; }
            foreach (var go in ctx.ActiveScene?.HierarchyOrder() ?? Enumerable.Empty<GameObject>())
                if (go.GetComponent(type) is { } c && ImGui.Selectable($"{go.Name}##{go.Id}", c == current)) { newValue = c; changed = c != current; }
            ImGui.EndCombo();
        }
        if (Gui.AcceptObject() is { } dropped && dropped.GetComponent(type) is { } dc) { newValue = dc; changed = dc != current; }
        return changed;
    }

    private bool DrawList(string label, Type listType, Type element, IList? list, SerializedMember? member, out object? newValue)
    {
        newValue = list;
        var items = list?.Cast<object?>().ToList() ?? new List<object?>();
        bool changed = false;
        bool open = ImGui.TreeNodeEx($"{items.Count} item(s)##{label}", ImGuiTreeNodeFlags.SpanAvailWidth);
        if (open)
        {
            int remove = -1;
            for (int i = 0; i < items.Count; i++)
            {
                ImGui.PushID(i);
                if (ImGui.SmallButton("x")) remove = i;
                ImGui.SameLine();
                ImGui.SetNextItemWidth(-1);
                if (Draw($"{label}[{i}]", element, items[i], member, out var nv)) { items[i] = nv; changed = true; }
                ImGui.PopID();
            }
            if (remove >= 0) { items.RemoveAt(remove); changed = true; }
            if (ImGui.SmallButton("+ Add"))
            {
                items.Add(items.Count > 0 ? items[^1] : element.IsValueType ? Activator.CreateInstance(element) : element == typeof(string) ? "" : null);
                changed = true;
            }
            ImGui.TreePop();
        }
        if (changed)
        {
            if (listType.IsArray)
            {
                var arr = Array.CreateInstance(element, items.Count);
                for (int i = 0; i < items.Count; i++) arr.SetValue(items[i], i);
                newValue = arr;
            }
            else
            {
                var l = (IList)Activator.CreateInstance(listType)!;
                foreach (var it in items) l.Add(it);
                newValue = l;
            }
        }
        return changed;
    }
}
