using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DoopGames;

/// <summary>Draws debug lines and shapes in world space. Line widths are in screen pixels.</summary>
public sealed class Gizmos
{
    private readonly SpriteBatch _batch;
    private readonly Texture2D _pixel;
    private readonly Texture2D _circle;

    public Gizmos(RenderContext ctx)
    {
        _batch = ctx.SpriteBatch;
        _pixel = ctx.Primitives.Pixel;
        _circle = ctx.Primitives.Circle;
        PixelSize = ctx.PixelSize;
    }

    /// <summary>Gizmo colours are given with straight alpha; SpriteBatch wants premultiplied.</summary>
    private static Color Pm(Color c) => Color.FromNonPremultiplied(c.R, c.G, c.B, c.A);

    /// <summary>Size of one screen pixel in world units.</summary>
    public float PixelSize { get; }

    public void Line(Vector2 a, Vector2 b, Color color, float width = 1.5f)
    {
        var d = b - a;
        float len = d.Length();
        if (len < 0.0001f) return;
        _batch.Draw(_pixel, a, null, Pm(color), MathF.Atan2(d.Y, d.X), new Vector2(0, 0.5f),
            new Vector2(len, width * PixelSize), SpriteEffects.None, 0);
    }

    public void Polygon(IReadOnlyList<Vector2> points, Color color, float width = 1.5f, bool closed = true)
    {
        for (int i = 0; i < points.Count - 1; i++) Line(points[i], points[i + 1], color, width);
        if (closed && points.Count > 2) Line(points[^1], points[0], color, width);
    }

    public void Rect(Bounds b, Color color, float width = 1.5f) =>
        Polygon(new[] { b.Min, new Vector2(b.Max.X, b.Min.Y), b.Max, new Vector2(b.Min.X, b.Max.Y) }, color, width);

    public void FilledRect(Vector2 center, Vector2 size, Color color, float rotation = 0) =>
        _batch.Draw(_pixel, center, null, Pm(color), rotation, new Vector2(0.5f), size, SpriteEffects.None, 0);

    public void Circle(Vector2 center, float radius, Color color, float width = 1.5f, int segments = 40)
    {
        var pts = new Vector2[segments];
        for (int i = 0; i < segments; i++)
        {
            float a = i / (float)segments * MathF.Tau;
            pts[i] = center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius;
        }
        Polygon(pts, color, width);
    }

    public void FilledCircle(Vector2 center, float radius, Color color) =>
        _batch.Draw(_circle, center, null, Pm(color), 0, new Vector2(_circle.Width / 2f), radius * 2 / _circle.Width, SpriteEffects.None, 0);

    public void Arrow(Vector2 from, Vector2 to, Color color, float width = 2f)
    {
        Line(from, to, color, width);
        var dir = to - from;
        if (dir.LengthSquared() < 0.0001f) return;
        dir.Normalize();
        float head = 10 * PixelSize;
        var side = new Vector2(-dir.Y, dir.X);
        Line(to, to - dir * head + side * head * 0.5f, color, width);
        Line(to, to - dir * head - side * head * 0.5f, color, width);
    }
}
