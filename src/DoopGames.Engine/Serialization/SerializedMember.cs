using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Xna.Framework;

namespace DoopGames.Serialization;

/// <summary>
/// A public field or property that Doop saves and shows in the inspector.
/// Rules: public, readable and writable, of a supported type, and not marked [DontSerialize].
/// </summary>
public sealed class SerializedMember
{
    private readonly PropertyInfo? _property;
    private readonly FieldInfo? _field;

    private SerializedMember(MemberInfo member, Type type)
    {
        Member = member;
        Type = type;
        _property = member as PropertyInfo;
        _field = member as FieldInfo;
        Name = member.Name;
        DisplayName = Nicify(member.Name);
        Range = member.GetCustomAttribute<RangeAttribute>();
        Tooltip = member.GetCustomAttribute<TooltipAttribute>()?.Text;
        Header = member.GetCustomAttribute<HeaderAttribute>()?.Text;
        AssetPath = member.GetCustomAttribute<AssetPathAttribute>();
        Hidden = member.IsDefined(typeof(HideInInspectorAttribute), true);
        Multiline = member.GetCustomAttribute<MultilineAttribute>();
    }

    public MemberInfo Member { get; }
    public string Name { get; }
    public string DisplayName { get; }
    public Type Type { get; }
    public RangeAttribute? Range { get; }
    public string? Tooltip { get; }
    public string? Header { get; }
    public AssetPathAttribute? AssetPath { get; }
    public bool Hidden { get; }
    public MultilineAttribute? Multiline { get; }

    public object? GetValue(object target) => _property != null ? _property.GetValue(target) : _field!.GetValue(target);
    public void SetValue(object target, object? value)
    {
        if (_property != null) _property.SetValue(target, value);
        else _field!.SetValue(target, value);
    }

    // ---- discovery --------------------------------------------------------------------

    private static readonly ConcurrentDictionary<Type, IReadOnlyList<SerializedMember>> Cache = new();

    /// <summary>The saved members of a type, base class members first, in declaration order.</summary>
    public static IReadOnlyList<SerializedMember> For(Type type) => Cache.GetOrAdd(type, Discover);

    /// <summary>Forget cached members (after scripts are recompiled).</summary>
    public static void ClearCache() => Cache.Clear();

    private static IReadOnlyList<SerializedMember> Discover(Type type)
    {
        var chain = new List<Type>();
        for (var t = type; t != null && t != typeof(object) && t != typeof(Component); t = t.BaseType) chain.Insert(0, t);

        var result = new List<SerializedMember>();
        foreach (var t in chain)
        {
            var members = new List<MemberInfo>();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            foreach (var p in t.GetProperties(flags))
            {
                if (p.GetIndexParameters().Length > 0 || p.GetMethod?.IsPublic != true || p.SetMethod?.IsPublic != true) continue;
                if (p.IsDefined(typeof(DontSerializeAttribute), true) || !ValueSerializer.IsSupported(p.PropertyType)) continue;
                members.Add(p);
            }
            foreach (var f in t.GetFields(flags))
            {
                if (f.IsInitOnly || f.IsLiteral || f.IsDefined(typeof(DontSerializeAttribute), true) || f.IsDefined(typeof(NonSerializedAttribute))) continue;
                if (!ValueSerializer.IsSupported(f.FieldType)) continue;
                members.Add(f);
            }
            foreach (var m in members.OrderBy(m => m.MetadataToken))
                result.Add(new SerializedMember(m, m is PropertyInfo pi ? pi.PropertyType : ((FieldInfo)m).FieldType));
        }
        return result;
    }

    /// <summary>"jumpSpeed" / "JumpSpeed" / "_jumpSpeed" → "Jump Speed".</summary>
    public static string Nicify(string name)
    {
        name = name.TrimStart('_');
        if (name.Length == 0) return name;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (i == 0) { sb.Append(char.ToUpperInvariant(c)); continue; }
            bool nextLower = i + 1 < name.Length && char.IsLower(name[i + 1]);
            // "Rigidbody2D" -> "Rigidbody 2D", but "Level2Boss" -> "Level 2 Boss".
            bool boundary = char.IsUpper(c)
                            && (char.IsDigit(name[i - 1]) ? nextLower : (!char.IsUpper(name[i - 1]) || nextLower));
            if (boundary || (char.IsDigit(c) && !char.IsDigit(name[i - 1]))) sb.Append(' ');
            sb.Append(c);
        }
        return sb.ToString();
    }
}

/// <summary>The value types Doop can save and edit.</summary>
public static class ValueSerializer
{
    public static bool IsSupported(Type t)
    {
        if (t == typeof(bool) || t == typeof(int) || t == typeof(float) || t == typeof(double) || t == typeof(long) || t == typeof(string)) return true;
        if (t.IsEnum) return true;
        if (t == typeof(Vector2) || t == typeof(Vector3) || t == typeof(Color) || t == typeof(Point) || t == typeof(Rectangle)) return true;
        if (t == typeof(GameObject) || typeof(Component).IsAssignableFrom(t)) return true;
        if (t.IsArray && t.GetArrayRank() == 1) return IsSupported(t.GetElementType()!) && !t.GetElementType()!.IsArray;
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) return IsSupported(t.GetGenericArguments()[0]);
        return false;
    }

    public static bool IsList(Type t, out Type element)
    {
        if (t.IsArray) { element = t.GetElementType()!; return true; }
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) { element = t.GetGenericArguments()[0]; return true; }
        element = typeof(object);
        return false;
    }

    public static bool IsReference(Type t) => t == typeof(GameObject) || typeof(Component).IsAssignableFrom(t);
}
