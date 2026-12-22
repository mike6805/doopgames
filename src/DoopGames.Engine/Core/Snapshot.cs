using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;

namespace DoopGames;

/// <summary>Leave this field alone when the game is rewound (e.g. a "best time" that should survive rewinding).</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class DontRewindAttribute : Attribute { }

/// <summary>
/// The complete state of a playing scene at one moment: every object, transform and component (private fields
/// included), the hierarchy, physics velocities and the game clock. Take one with <see cref="Scene.CaptureSnapshot"/>
/// and go back to it with <see cref="Scene.RestoreSnapshot"/>. Used by the editor's rewind timeline, and the
/// building block for rollback netcode.
/// </summary>
/// <remarks>
/// Objects are restored in place, so references between them (and event subscriptions) stay valid. Objects destroyed
/// after the snapshot come back; objects created after it disappear. Fields holding other kinds of objects keep
/// pointing at the same instance (lists, arrays, dictionaries and sets are copied).
/// </remarks>
public sealed class SceneSnapshot
{
    internal readonly List<ObjectState> States = new();
    internal readonly List<GameObject> Objects = new();
    internal readonly List<GameObject> Roots = new();
    internal readonly List<PhysicsWorld.BodyState> Bodies = new();
    internal double FixedAccumulator;
    internal float TimeScale;

    /// <summary>Time.FrameCount when the snapshot was taken.</summary>
    public long Frame { get; internal set; }

    /// <summary>Time.TotalTime (game seconds) when the snapshot was taken.</summary>
    public float Time { get; internal set; }

    /// <summary>Number of values saved (a rough measure of its size).</summary>
    public int ValueCount => States.Sum(s => s.Values.Length);
}

/// <summary>The saved fields of one object.</summary>
internal readonly record struct ObjectState(object Target, FieldInfo[] Fields, object?[] Values);

/// <summary>Reads and writes all the fields of engine and game objects for snapshots.</summary>
internal static class StateCopier
{
    private static readonly ConcurrentDictionary<Type, FieldInfo[]> Plans = new();

    /// <summary>Every instance field of the type and its base classes, except [DontRewind] ones.</summary>
    public static FieldInfo[] FieldsOf(Type type) => Plans.GetOrAdd(type, static t =>
    {
        var fields = new List<FieldInfo>();
        for (var c = t; c != null && c != typeof(object); c = c.BaseType)
            foreach (var f in c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (f.IsDefined(typeof(DontRewindAttribute), true)) continue;
                // An auto-property marked [DontRewind] puts the attribute on the property, not its backing field.
                if (f.Name.StartsWith('<') && f.Name.IndexOf('>') is var end and > 1
                    && c.GetProperty(f.Name[1..end], BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                        ?.IsDefined(typeof(DontRewindAttribute), true) == true)
                    continue;
                fields.Add(f);
            }
        return fields.ToArray();
    });

    public static ObjectState Capture(object target)
    {
        var fields = FieldsOf(target.GetType());
        var values = new object?[fields.Length];
        for (int i = 0; i < fields.Length; i++) values[i] = Copy(fields[i].GetValue(target));
        return new ObjectState(target, fields, values);
    }

    public static void Restore(in ObjectState state)
    {
        for (int i = 0; i < state.Fields.Length; i++)
        {
            var field = state.Fields[i];
            var saved = state.Values[i];
            // Refill lists in place so anything else holding the same list sees the change.
            if (saved is IList savedList && field.GetValue(state.Target) is IList current && current.GetType() == saved.GetType()
                && !current.IsFixedSize && !current.IsReadOnly)
            {
                current.Clear();
                foreach (var item in savedList) current.Add(item);
                continue;
            }
            field.SetValue(state.Target, Copy(saved));
        }
    }

    /// <summary>A copy that later changes can't reach: collections are copied (one level deep), everything else is shared.</summary>
    public static object? Copy(object? value)
    {
        switch (value)
        {
            case null or string or ValueType or Delegate: return value;
            case Array array: return array.Clone();
        }
        var type = value.GetType();
        if (type.IsGenericType)
        {
            var def = type.GetGenericTypeDefinition();
            if (def == typeof(List<>) || def == typeof(Dictionary<,>) || def == typeof(HashSet<>)
                || def == typeof(Queue<>) || def == typeof(Stack<>) || def == typeof(SortedDictionary<,>) || def == typeof(SortedSet<>))
            {
                // Keep a dictionary's or set's comparer (e.g. case-insensitive keys).
                var comparer = (def == typeof(Dictionary<,>) || def == typeof(HashSet<>)) ? type.GetProperty("Comparer")!.GetValue(value) : null;
                var copy = comparer != null ? Activator.CreateInstance(type, value, comparer)! : Activator.CreateInstance(type, value)!;
                // Stack<T>(IEnumerable) reverses the order; copy twice to keep it.
                return def == typeof(Stack<>) ? Activator.CreateInstance(type, copy) : copy;
            }
        }
        return value;
    }
}
