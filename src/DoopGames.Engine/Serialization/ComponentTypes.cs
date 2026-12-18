using System.Reflection;

namespace DoopGames.Serialization;

/// <summary>Knows every Component type the engine and the project's scripts define, by full name.</summary>
public static class ComponentTypes
{
    private static readonly Dictionary<string, Type> _byName = new();
    private static readonly List<Assembly> _assemblies = new();
    private static readonly object _lock = new();

    static ComponentTypes() => Register(typeof(Component).Assembly);

    /// <summary>Raised when assemblies are registered or removed (e.g. scripts recompiled).</summary>
    public static event Action? Changed;

    public static IReadOnlyList<Type> All
    {
        get { lock (_lock) return _byName.Values.OrderBy(t => t.Name).ToList(); }
    }

    public static void Register(Assembly assembly)
    {
        lock (_lock)
        {
            if (_assemblies.Contains(assembly)) return;
            _assemblies.Add(assembly);
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray()!; }
            foreach (var t in types)
                if (IsUsable(t)) _byName[t.FullName!] = t;
        }
        SerializedMember.ClearCache();
        Changed?.Invoke();
    }

    public static void Unregister(Assembly assembly)
    {
        lock (_lock)
        {
            if (!_assemblies.Remove(assembly)) return;
            foreach (var key in _byName.Where(kv => kv.Value.Assembly == assembly).Select(kv => kv.Key).ToList())
                _byName.Remove(key);
        }
        SerializedMember.ClearCache();
        Changed?.Invoke();
    }

    public static Type? Resolve(string fullName)
    {
        lock (_lock) return _byName.GetValueOrDefault(fullName);
    }

    public static bool IsUsable(Type t) =>
        typeof(Component).IsAssignableFrom(t) && !t.IsAbstract && t.IsPublic && !t.ContainsGenericParameters
        && t != typeof(Transform) && t != typeof(MissingComponent) && t.GetConstructor(Type.EmptyTypes) != null;

    /// <summary>The "Add Component" menu path, e.g. "Physics/Rigidbody 2D", or "Scripts/MyThing" for user scripts.</summary>
    public static string MenuPath(Type t)
    {
        var attr = t.GetCustomAttribute<AddComponentMenuAttribute>();
        if (attr != null) return attr.Path;
        return (t.Assembly == typeof(Component).Assembly ? "Misc/" : "Scripts/") + SerializedMember.Nicify(t.Name);
    }
}

/// <summary>
/// Stands in for a component whose script no longer exists or failed to compile.
/// It keeps the saved data so nothing is lost; fix the script and it comes back.
/// </summary>
public sealed class MissingComponent : Component
{
    [DontSerialize] public string TypeName { get; internal set; } = "";
    [DontSerialize] public System.Text.Json.Nodes.JsonObject? Data { get; internal set; }
}
