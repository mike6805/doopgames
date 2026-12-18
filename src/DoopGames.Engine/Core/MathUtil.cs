using Microsoft.Xna.Framework;

namespace DoopGames;

/// <summary>An axis-aligned rectangle in world space (floats, unlike MonoGame's Rectangle).</summary>
public readonly record struct Bounds(Vector2 Min, Vector2 Max)
{
    public Vector2 Center => (Min + Max) * 0.5f;
    public Vector2 Size => Max - Min;
    public bool Contains(Vector2 p) => p.X >= Min.X && p.X <= Max.X && p.Y >= Min.Y && p.Y <= Max.Y;

    public static Bounds FromPoints(ReadOnlySpan<Vector2> points)
    {
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var p in points)
        {
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
        return new Bounds(min, max);
    }

    public Bounds Encapsulate(Bounds other) => new(Vector2.Min(Min, other.Min), Vector2.Max(Max, other.Max));
}

public static class MathUtil
{
    public const float Deg2Rad = MathF.PI / 180f;
    public const float Rad2Deg = 180f / MathF.PI;

    public static Vector2 Rotate(Vector2 v, float radians)
    {
        float c = MathF.Cos(radians), s = MathF.Sin(radians);
        return new Vector2(v.X * c - v.Y * s, v.X * s + v.Y * c);
    }

    public static float MoveTowards(float current, float target, float maxDelta)
        => MathF.Abs(target - current) <= maxDelta ? target : current + MathF.Sign(target - current) * maxDelta;

    /// <summary>Frame-rate independent smoothing: use instead of Lerp(a, b, k) in Update.</summary>
    public static Vector2 Damp(Vector2 current, Vector2 target, float smoothing, float dt)
        => Vector2.Lerp(current, target, 1f - MathF.Exp(-smoothing * dt));
}
