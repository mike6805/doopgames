using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Xna.Framework;

namespace DoopGames.Serialization;

/// <summary>
/// Saves and loads scenes and prefabs as readable JSON. Component data is read and written through
/// <see cref="SerializedMember"/>, so any public field/property on your scripts is saved automatically.
/// </summary>
public static class SceneSerializer
{
    public const int FormatVersion = 1;
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    // ---- scenes -----------------------------------------------------------------------

    public static string Serialize(Scene scene)
    {
        var root = new JsonObject
        {
            ["format"] = "doop.scene",
            ["version"] = FormatVersion,
            ["name"] = scene.Name,
            ["settings"] = WriteMembers(scene.Settings),
            ["objects"] = WriteObjectList(scene.RootObjects),
        };
        return root.ToJsonString(WriteOptions);
    }

    public static Scene Deserialize(string json, string? fallbackName = null)
    {
        var root = JsonNode.Parse(json)?.AsObject() ?? throw new InvalidDataException("Scene file is empty.");
        var scene = new Scene(root["name"]?.GetValue<string>() ?? fallbackName ?? "Untitled");
        if (root["settings"] is JsonObject settings) ReadMembers(scene.Settings, settings, null);
        if (root["objects"] is JsonArray objects) ReadObjectList(objects, scene, newIds: false, parent: null);
        return scene;
    }

    public static void Save(Scene scene, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, Serialize(scene));
    }

    public static Scene Load(string path) => Deserialize(File.ReadAllText(path), Path.GetFileNameWithoutExtension(path));

    // ---- object subtrees (prefabs, copy/paste, Instantiate) ---------------------------

    /// <summary>Serializes the given objects and all their children.</summary>
    public static string SerializeObjects(IEnumerable<GameObject> roots)
    {
        var root = new JsonObject
        {
            ["format"] = "doop.objects",
            ["version"] = FormatVersion,
            ["objects"] = WriteObjectList(roots),
        };
        return root.ToJsonString(WriteOptions);
    }

    /// <summary>Creates objects from <see cref="SerializeObjects"/> output and adds them to the scene. Returns the root objects.</summary>
    public static List<GameObject> DeserializeObjects(string json, Scene scene, bool newIds, GameObject? parent = null)
    {
        var root = JsonNode.Parse(json)?.AsObject() ?? throw new InvalidDataException("Empty object data.");
        return root["objects"] is JsonArray objects ? ReadObjectList(objects, scene, newIds, parent) : new List<GameObject>();
    }

    // ---- writing ----------------------------------------------------------------------

    private static JsonArray WriteObjectList(IEnumerable<GameObject> roots)
    {
        var arr = new JsonArray();
        var included = new HashSet<GameObject>();
        foreach (var r in roots)
            foreach (var go in Scene.Flatten(r))
                if (included.Add(go)) arr.Add(WriteObject(go, included));
        return arr;
    }

    private static JsonObject WriteObject(GameObject go, HashSet<GameObject> included)
    {
        var obj = new JsonObject
        {
            ["id"] = go.Id.ToString(),
            ["name"] = go.Name,
        };
        if (go.Parent != null && included.Contains(go.Parent)) obj["parent"] = go.Parent.Id.ToString();
        if (!go.Active) obj["active"] = false;
        if (!string.IsNullOrEmpty(go.Tag)) obj["tag"] = go.Tag;

        var comps = new JsonArray();
        foreach (var c in go.Components)
        {
            if (c.IsDestroyed) continue;
            if (c is MissingComponent missing)
            {
                comps.Add(new JsonObject
                {
                    ["type"] = missing.TypeName,
                    ["enabled"] = missing.Enabled,
                    ["data"] = missing.Data?.DeepClone() ?? new JsonObject(),
                });
                continue;
            }
            var entry = new JsonObject { ["type"] = c.GetType().FullName };
            if (!c.Enabled) entry["enabled"] = false;
            entry["data"] = WriteMembers(c);
            comps.Add(entry);
        }
        obj["components"] = comps;
        return obj;
    }

    /// <summary>Writes every <see cref="SerializedMember"/> of an object to JSON.</summary>
    public static JsonObject WriteMembers(object target)
    {
        var data = new JsonObject();
        foreach (var m in SerializedMember.For(target.GetType()))
        {
            try { data[m.Name] = ToJson(m.GetValue(target), m.Type); }
            catch (Exception ex) { Log.Exception(ex, $"Saving {target.GetType().Name}.{m.Name}"); }
        }
        return data;
    }

    public static JsonNode? ToJson(object? value, Type type)
    {
        if (value == null) return null;
        switch (value)
        {
            case bool b: return b;
            case int i: return i;
            case long l: return l;
            case float f: return float.IsFinite(f) ? f : 0f;
            case double d: return double.IsFinite(d) ? d : 0d;
            case string s: return s;
            case Enum e: return e.ToString();
            case Vector2 v: return new JsonArray(v.X, v.Y);
            case Vector3 v3: return new JsonArray(v3.X, v3.Y, v3.Z);
            case Point p: return new JsonArray(p.X, p.Y);
            case Rectangle r: return new JsonArray(r.X, r.Y, r.Width, r.Height);
            case Color c: return $"#{c.R:X2}{c.G:X2}{c.B:X2}{c.A:X2}";
            case GameObject go: return go.IsDestroyed ? null : go.Id.ToString();
            case Component comp:
                return comp.IsDestroyed || comp.GameObject == null ? null
                    : new JsonObject { ["object"] = comp.GameObject.Id.ToString(), ["type"] = comp.GetType().FullName };
        }
        if (ValueSerializer.IsList(type, out var element) && value is IEnumerable list)
        {
            var arr = new JsonArray();
            foreach (var item in list) arr.Add(ToJson(item, element));
            return arr;
        }
        throw new NotSupportedException($"Can't save values of type {type.Name}.");
    }

    // ---- reading ----------------------------------------------------------------------

    /// <summary>References to other objects are resolved after everything has been created.</summary>
    private sealed class PendingRefs
    {
        public readonly List<Action<Func<Guid, GameObject?>>> Fixups = new();
    }

    private static List<GameObject> ReadObjectList(JsonArray objects, Scene scene, bool newIds, GameObject? parent)
    {
        var byOldId = new Dictionary<Guid, GameObject>();
        var created = new List<(GameObject go, Guid? parentId)>();
        var refs = new PendingRefs();

        foreach (var node in objects)
        {
            if (node is not JsonObject o) continue;
            var go = new GameObject(o["name"]?.GetValue<string>() ?? "GameObject");
            var oldId = Guid.TryParse(o["id"]?.GetValue<string>(), out var g) ? g : Guid.NewGuid();
            go.Id = newIds ? Guid.NewGuid() : oldId;
            go.Tag = o["tag"]?.GetValue<string>() ?? "";
            if (o["active"] is JsonValue av && av.TryGetValue<bool>(out var active) && !active) go.Active = false;
            byOldId[oldId] = go;

            if (o["components"] is JsonArray comps)
                foreach (var cn in comps)
                    if (cn is JsonObject co) ReadComponent(go, co, refs);

            Guid? parentId = Guid.TryParse(o["parent"]?.GetValue<string>(), out var pid) ? pid : null;
            created.Add((go, parentId));
        }

        // Hierarchy (still detached from the scene).
        var roots = new List<GameObject>();
        foreach (var (go, parentId) in created)
        {
            if (parentId is { } pid && byOldId.TryGetValue(pid, out var p)) go.Transform.SetParent(p.Transform, keepWorldPosition: false);
            else roots.Add(go);
        }

        // References: first to objects in this batch (by their saved id), then to objects already in the scene.
        GameObject? Lookup(Guid id) => byOldId.GetValueOrDefault(id) ?? scene.FindById(id);
        foreach (var fix in refs.Fixups) fix(Lookup);

        foreach (var root in roots) scene.Add(root, parent);

        foreach (var (go, _) in created)
            foreach (var c in go.Components)
                if (c is not MissingComponent) Scene.SafeCall(c, static x => x.OnValidate(), "OnValidate");
        return roots;
    }

    private static void ReadComponent(GameObject go, JsonObject co, PendingRefs refs)
    {
        var typeName = co["type"]?.GetValue<string>() ?? "";
        var data = co["data"] as JsonObject ?? new JsonObject();
        bool enabled = co["enabled"] is not JsonValue ev || !ev.TryGetValue<bool>(out var en) || en;

        if (typeName == typeof(Transform).FullName)
        {
            ReadMembers(go.Transform, data, refs);
            return;
        }

        var type = ComponentTypes.Resolve(typeName);
        if (type == null)
        {
            go.AttachComponent(new MissingComponent { TypeName = typeName, Data = (JsonObject)data.DeepClone(), Enabled = enabled });
            Log.Warn($"'{go.Name}' uses a component type that doesn't exist (yet?): {typeName}");
            return;
        }

        Component component;
        try { component = (Component)Activator.CreateInstance(type)!; }
        catch (Exception ex)
        {
            Log.Exception(ex, $"Creating {typeName}");
            go.AttachComponent(new MissingComponent { TypeName = typeName, Data = (JsonObject)data.DeepClone(), Enabled = enabled });
            return;
        }
        ReadMembers(component, data, refs);
        component.Enabled = enabled;
        go.AttachComponent(component);
    }

    /// <summary>Applies JSON values to an object's <see cref="SerializedMember"/>s. Unknown keys are ignored.</summary>
    public static void ReadMembers(object target, JsonObject data, object? pendingRefs)
    {
        var refs = pendingRefs as PendingRefs;
        foreach (var m in SerializedMember.For(target.GetType()))
        {
            if (!data.TryGetPropertyValue(m.Name, out var node)) continue;
            try
            {
                if (ValueSerializer.IsReference(m.Type))
                {
                    if (refs == null || node == null) continue;
                    var captured = node.DeepClone();
                    refs.Fixups.Add(lookup => m.SetValue(target, ResolveReference(captured, m.Type, lookup)));
                    continue;
                }
                if (ValueSerializer.IsList(m.Type, out var el) && ValueSerializer.IsReference(el) && refs != null && node is JsonArray refArr)
                {
                    var captured = (JsonArray)refArr.DeepClone();
                    refs.Fixups.Add(lookup => m.SetValue(target, BuildList(m.Type, el, captured.Select(n => ResolveReference(n, el, lookup)))));
                    continue;
                }
                m.SetValue(target, FromJson(node, m.Type));
            }
            catch (Exception ex)
            {
                Log.Warn($"Couldn't load {target.GetType().Name}.{m.Name}: {ex.Message}");
            }
        }
    }

    private static object? ResolveReference(JsonNode? node, Type type, Func<Guid, GameObject?> lookup)
    {
        if (node == null) return null;
        if (type == typeof(GameObject))
            return Guid.TryParse(node.GetValue<string>(), out var id) ? lookup(id) : null;
        if (node is JsonObject o && Guid.TryParse(o["object"]?.GetValue<string>(), out var oid))
        {
            var go = lookup(oid);
            var tn = o["type"]?.GetValue<string>();
            var t = (tn != null ? ComponentTypes.Resolve(tn) : null) ?? type;
            return go?.GetComponent(type.IsAssignableFrom(t) ? t : type);
        }
        return null;
    }

    public static object? FromJson(JsonNode? node, Type type)
    {
        if (node == null) return type.IsValueType ? Activator.CreateInstance(type) : null;
        if (type == typeof(bool)) return node.GetValue<bool>();
        if (type == typeof(int)) return (int)ReadDouble(node);
        if (type == typeof(long)) return (long)ReadDouble(node);
        if (type == typeof(float)) return (float)ReadDouble(node);
        if (type == typeof(double)) return ReadDouble(node);
        if (type == typeof(string)) return node.GetValue<string>();
        if (type.IsEnum) return Enum.Parse(type, node.GetValue<string>(), ignoreCase: true);
        if (type == typeof(Vector2)) { var a = node.AsArray(); return new Vector2(F(a[0]), F(a[1])); }
        if (type == typeof(Vector3)) { var a = node.AsArray(); return new Vector3(F(a[0]), F(a[1]), F(a[2])); }
        if (type == typeof(Point)) { var a = node.AsArray(); return new Point((int)F(a[0]), (int)F(a[1])); }
        if (type == typeof(Rectangle)) { var a = node.AsArray(); return new Rectangle((int)F(a[0]), (int)F(a[1]), (int)F(a[2]), (int)F(a[3])); }
        if (type == typeof(Color)) return ParseColor(node.GetValue<string>());
        if (ValueSerializer.IsList(type, out var element))
            return BuildList(type, element, node.AsArray().Select(n => FromJson(n, element)));
        throw new NotSupportedException($"Can't load values of type {type.Name}.");
    }

    private static object BuildList(Type listType, Type element, IEnumerable<object?> items)
    {
        var values = items.ToList();
        if (listType.IsArray)
        {
            var arr = Array.CreateInstance(element, values.Count);
            for (int i = 0; i < values.Count; i++) arr.SetValue(values[i], i);
            return arr;
        }
        var list = (IList)Activator.CreateInstance(listType)!;
        foreach (var v in values) list.Add(v);
        return list;
    }

    private static float F(JsonNode? n) => n == null ? 0f : (float)ReadDouble(n);

    private static double ReadDouble(JsonNode node)
    {
        var v = node.AsValue();
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
        return 0;
    }

    public static Color ParseColor(string s)
    {
        s = s.TrimStart('#');
        if (s.Length == 6) s += "FF";
        if (s.Length != 8) return Color.White;
        uint v = uint.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Color((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }
}
