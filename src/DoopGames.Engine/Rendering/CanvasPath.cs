using Microsoft.Xna.Framework;

namespace DoopGames;

/// <summary>
/// An outline built from lines, curves and arcs, for <see cref="Canvas.FillPath"/> and <see cref="Canvas.StrokePath"/>.
/// <code>
/// var leaf = new CanvasPath().MoveTo(0, 0).QuadTo(40, -30, 80, 0).QuadTo(40, 30, 0, 0).Close();
/// canvas.FillPath(leaf, Color.Green);
/// </code>
/// A path can hold several pieces (each MoveTo starts one); each piece is filled on its own (holes aren't cut out).
/// </summary>
public sealed class CanvasPath
{
    internal enum Kind { Move, Line, Quad, Cubic, Close }
    internal readonly record struct Command(Kind Kind, Vector2 A, Vector2 B, Vector2 C);

    internal readonly List<Command> Commands = new();
    private Vector2 _current, _start;

    public CanvasPath MoveTo(float x, float y) { _current = _start = new Vector2(x, y); Commands.Add(new(Kind.Move, _current, default, default)); return this; }
    public CanvasPath MoveTo(Vector2 p) => MoveTo(p.X, p.Y);

    public CanvasPath LineTo(float x, float y) { _current = new Vector2(x, y); Commands.Add(new(Kind.Line, _current, default, default)); return this; }
    public CanvasPath LineTo(Vector2 p) => LineTo(p.X, p.Y);

    /// <summary>A quadratic curve bending towards (cx, cy) and ending at (x, y).</summary>
    public CanvasPath QuadTo(float cx, float cy, float x, float y)
    {
        Commands.Add(new(Kind.Quad, new Vector2(cx, cy), new Vector2(x, y), default));
        _current = new Vector2(x, y);
        return this;
    }

    /// <summary>A cubic curve with two control points, ending at (x, y).</summary>
    public CanvasPath CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        Commands.Add(new(Kind.Cubic, new Vector2(c1x, c1y), new Vector2(c2x, c2y), new Vector2(x, y)));
        _current = new Vector2(x, y);
        return this;
    }

    /// <summary>
    /// A circular arc around (cx, cy) from angle <paramref name="from"/> to <paramref name="to"/> (radians, clockwise
    /// on screen since +Y is down). Joined to the current point with a line.
    /// </summary>
    public CanvasPath Arc(float cx, float cy, float radius, float from, float to)
    {
        // Stored as cubic Bézier pieces of at most 90°, which flatten like any other curve.
        var start = new Vector2(cx + MathF.Cos(from) * radius, cy + MathF.Sin(from) * radius);
        if (Commands.Count == 0 || Commands[^1].Kind == Kind.Close) MoveTo(start);
        else LineTo(start);
        float sweep = to - from;
        int pieces = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(sweep) / (MathF.PI / 2) - 1e-4f));
        float step = sweep / pieces;
        float k = 4f / 3f * MathF.Tan(step / 4) * radius;
        float a = from;
        for (int i = 0; i < pieces; i++)
        {
            float b = a + step;
            var p0 = new Vector2(cx + MathF.Cos(a) * radius, cy + MathF.Sin(a) * radius);
            var p3 = new Vector2(cx + MathF.Cos(b) * radius, cy + MathF.Sin(b) * radius);
            var c1 = p0 + new Vector2(-MathF.Sin(a), MathF.Cos(a)) * k;
            var c2 = p3 - new Vector2(-MathF.Sin(b), MathF.Cos(b)) * k;
            CubicTo(c1.X, c1.Y, c2.X, c2.Y, p3.X, p3.Y);
            a = b;
        }
        return this;
    }

    public CanvasPath Close()
    {
        Commands.Add(new(Kind.Close, _start, default, default));
        _current = _start;
        return this;
    }

    /// <summary>
    /// The path as point lists (one per piece), with curves cut into straight segments no more than
    /// <paramref name="tolerance"/> away from the true curve. Closed pieces don't repeat their first point.
    /// </summary>
    public List<(List<Vector2> Points, bool Closed)> Flatten(float tolerance = 0.25f)
    {
        var result = new List<(List<Vector2>, bool)>();
        List<Vector2>? piece = null;
        var cur = Vector2.Zero;
        void Finish(bool closed)
        {
            if (piece is { Count: > 1 }) result.Add((piece, closed));
            piece = null;
        }
        foreach (var c in Commands)
        {
            switch (c.Kind)
            {
                case Kind.Move:
                    Finish(false);
                    piece = new List<Vector2> { c.A };
                    cur = c.A;
                    break;
                case Kind.Line:
                    (piece ??= new List<Vector2> { cur }).Add(c.A);
                    cur = c.A;
                    break;
                case Kind.Quad:
                    piece ??= new List<Vector2> { cur };
                    AddCurve(piece, Segments(Vector2.Distance(cur, c.A) + Vector2.Distance(c.A, c.B), tolerance),
                        t => Quad(cur, c.A, c.B, t));
                    cur = c.B;
                    break;
                case Kind.Cubic:
                    piece ??= new List<Vector2> { cur };
                    var p0 = cur;
                    AddCurve(piece, Segments(Vector2.Distance(p0, c.A) + Vector2.Distance(c.A, c.B) + Vector2.Distance(c.B, c.C), tolerance),
                        t => Cubic(p0, c.A, c.B, c.C, t));
                    cur = c.C;
                    break;
                case Kind.Close:
                    if (piece != null && piece.Count > 1 && Vector2.DistanceSquared(piece[0], piece[^1]) < 1e-6f) piece.RemoveAt(piece.Count - 1);
                    Finish(true);
                    cur = c.A;
                    break;
            }
        }
        Finish(false);
        return result;
    }

    /// <summary>How many straight pieces a curve of about this length needs to stay within the tolerance.</summary>
    private static int Segments(float length, float tolerance) =>
        Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(length / Math.Max(0.01f, tolerance)) * 0.9f), 2, 256);

    private static void AddCurve(List<Vector2> into, int segments, Func<float, Vector2> at)
    {
        for (int i = 1; i <= segments; i++) into.Add(at(i / (float)segments));
    }

    private static Vector2 Quad(Vector2 a, Vector2 b, Vector2 c, float t) => (1 - t) * (1 - t) * a + 2 * (1 - t) * t * b + t * t * c;

    private static Vector2 Cubic(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t)
    {
        float u = 1 - t;
        return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
    }
}
