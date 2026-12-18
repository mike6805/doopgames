namespace DoopGames;

/// <summary>Hides a public field or property from the inspector. It is still saved.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class HideInInspectorAttribute : Attribute { }

/// <summary>A runtime-only value: not saved with the scene and not shown in the inspector.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class DontSerializeAttribute : Attribute { }

/// <summary>Shows a slider in the inspector, clamped between <paramref name="min"/> and <paramref name="max"/>.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class RangeAttribute(float min, float max) : Attribute
{
    public float Min { get; } = min;
    public float Max { get; } = max;
}

/// <summary>Shows a hover tooltip for the value in the inspector.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class TooltipAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}

/// <summary>Draws a bold header above the value in the inspector.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class HeaderAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}

public enum AssetKind { Any, Texture, Sound, Prefab, Scene, Font, Animator }

/// <summary>Shows a string as a multi-line text box in the inspector.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class MultilineAttribute(int lines = 3) : Attribute
{
    public int Lines { get; } = lines;
}

/// <summary>Marks a string as a path to a project asset, so the inspector shows an asset picker.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class AssetPathAttribute(AssetKind kind) : Attribute
{
    public AssetKind Kind { get; } = kind;
}

/// <summary>Where the component appears in the editor's "Add Component" menu, e.g. "Physics/Rigidbody 2D".</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AddComponentMenuAttribute(string path) : Attribute
{
    public string Path { get; } = path;
}

/// <summary>Adding this component also adds the listed components if they are missing.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class RequireComponentAttribute(params Type[] types) : Attribute
{
    public Type[] Types { get; } = types;
}

/// <summary>Only one component of this type may be on a GameObject.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class DisallowMultipleAttribute : Attribute { }

/// <summary>Runs Update and draws in the editor even when the game is not playing.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ExecuteInEditModeAttribute : Attribute { }
