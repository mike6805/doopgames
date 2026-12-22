using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DoopGames;

/// <summary>How a canvas shape combines with what's already drawn.</summary>
public enum CanvasBlend
{
    /// <summary>Paint over, respecting transparency.</summary>
    Normal,
    /// <summary>Add light: glows, fire, sparks.</summary>
    Additive,
    /// <summary>Darken by multiplying: shadows, tints.</summary>
    Multiply,
}

public enum CanvasAlign { Left, Center, Right }

/// <summary>
/// Immediate-mode vector drawing: shapes, curves, strokes, gradients, glows, text and textured quads, drawn in code
/// with no image files. Use it from a <see cref="CanvasRenderer"/>:
/// <code>
/// public override void DrawShapes(Canvas c)
/// {
///     c.FillCircle(0, 0, 40, Color.Gold);
///     c.Save(); c.Rotate(Time.TotalTime); c.FillRect(-5, -60, 10, 30, Color.White); c.Restore();
///     c.Glow(0, 0, 90, new Color(255, 200, 80, 120));
/// }
/// </code>
/// Coordinates are the object's own (0,0 = its position), so moving, rotating or scaling the object moves the drawing.
/// Everything becomes coloured triangles, batched for the GPU. Clipping cuts triangles on the CPU, so it works under any
/// rotation. Edges are smooth when the project's Antialiasing setting is on.
/// </summary>
public sealed class Canvas : IDisposable
{
    private readonly GraphicsDevice? _gd;
    private readonly BasicEffect? _solidEffect, _textureEffect;
    private readonly SpriteBatch? _textBatch;

    // The batch being built: solid triangles, or textured ones for one texture.
    private readonly List<VertexPositionColorTexture> _vertices = new(4096);
    private Texture2D? _batchTexture;
    private bool _batchTextured;

    private Matrix _view = Matrix.Identity;
    private float _pixelScale = 1f; // screen pixels per world unit, for choosing curve detail

    private State _state = State.Default;
    private readonly Stack<State> _saved = new();

    private struct State
    {
        public Matrix Transform;
        public float Alpha;
        public Color Tint;
        public CanvasBlend Blend;
        public List<Plane>? Clip; // shared and never changed once set: Save/Restore just keep the reference
        public FontSystem? Font;
        public static readonly State Default = new() { Transform = Matrix.Identity, Alpha = 1, Tint = Color.White };
    }

    /// <summary>Keeps points where dot(Normal, p) >= Offset.</summary>
    private readonly record struct Plane(Vector2 Normal, float Offset);

    private struct V
    {
        public Vector2 P;
        public Color C;
        public Vector2 UV;
        public V(Vector2 p, Color c, Vector2 uv = default) { P = p; C = c; UV = uv; }
        public static V Lerp(in V a, in V b, float t) =>
            new(Vector2.Lerp(a.P, b.P, t), Color.Lerp(a.C, b.C, t), Vector2.Lerp(a.UV, b.UV, t));
    }

    /// <param name="graphicsDevice">Null makes a canvas that only records triangles (see <see cref="Recorded"/>), for tests and tools.</param>
    public Canvas(GraphicsDevice? graphicsDevice)
    {
        _gd = graphicsDevice;
        if (_gd == null) return;
        _solidEffect = new BasicEffect(_gd) { VertexColorEnabled = true, TextureEnabled = false, LightingEnabled = false };
        _textureEffect = new BasicEffect(_gd) { VertexColorEnabled = true, TextureEnabled = true, LightingEnabled = false };
        _textBatch = new SpriteBatch(_gd);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDevice, Canvas> Shared = new();

    /// <summary>The canvas renderers share, one per graphics device.</summary>
    public static Canvas For(GraphicsDevice gd) => Shared.GetValue(gd, static d => new Canvas(d));

    // ---- frame ------------------------------------------------------------------------

    /// <summary>Starts drawing through <paramref name="view"/> (world to screen). Resets transform, alpha, clip and blend.</summary>
    public void Begin(Matrix view)
    {
        _view = view;
        _pixelScale = MathF.Max(0.0001f, new Vector2(view.M11, view.M12).Length());
        _state = State.Default;
        _saved.Clear();
        DrawnBounds = null;
    }

    /// <summary>Draws whatever is still waiting.</summary>
    public void End()
    {
        Flush();
    }

    /// <summary>The area (world space) covered by everything drawn since <see cref="Begin"/>, or null if nothing was.</summary>
    public Bounds? DrawnBounds { get; private set; }

    /// <summary>With no graphics device: every triangle drawn, in world space. For tests and tools.</summary>
    public List<(Vector2 A, Vector2 B, Vector2 C, Color Color)> Recorded { get; } = new();

    /// <summary>Total area of <see cref="Recorded"/> triangles.</summary>
    public float RecordedArea => Recorded.Sum(t => MathF.Abs((t.B.X - t.A.X) * (t.C.Y - t.A.Y) - (t.C.X - t.A.X) * (t.B.Y - t.A.Y)) / 2);

    // ---- state ------------------------------------------------------------------------

    /// <summary>Local to world. Starts as the identity; renderers set it to their object's transform.</summary>
    public Matrix Transform { get => _state.Transform; set => _state.Transform = value; }

    /// <summary>Multiplies the opacity of everything drawn (0..1).</summary>
    public float Alpha { get => _state.Alpha; set => _state.Alpha = Math.Clamp(value, 0, 1); }

    /// <summary>Multiplies the colour of everything drawn (white = unchanged).</summary>
    public Color Tint { get => _state.Tint; set => _state.Tint = value; }

    public CanvasBlend Blend
    {
        get => _state.Blend;
        set { if (value != _state.Blend) { Flush(); _state.Blend = value; } }
    }

    /// <summary>The font for <see cref="Text"/> (null = the built-in one).</summary>
    public FontSystem? Font { get => _state.Font; set => _state.Font = value; }

    /// <summary>Remembers transform, alpha, tint, blend, clip and font, until <see cref="Restore"/>.</summary>
    public void Save() => _saved.Push(_state);

    public void Restore()
    {
        if (_saved.Count == 0) return;
        var blend = _state.Blend;
        _state = _saved.Pop();
        if (blend != _state.Blend) { var b = _state.Blend; _state.Blend = blend; Blend = b; }
    }

    public void Translate(float x, float y) => _state.Transform = Matrix.CreateTranslation(x, y, 0) * _state.Transform;

    /// <summary>Turns everything drawn after this by <paramref name="radians"/> (clockwise on screen).</summary>
    public void Rotate(float radians) => _state.Transform = Matrix.CreateRotationZ(radians) * _state.Transform;

    public void Scale(float x, float y) => _state.Transform = Matrix.CreateScale(x, y, 1) * _state.Transform;
    public void Scale(float s) => Scale(s, s);

    /// <summary>Slants: x moves by y·tan(<paramref name="xRadians"/>), y by x·tan(<paramref name="yRadians"/>).</summary>
    public void Skew(float xRadians, float yRadians)
    {
        var m = Matrix.Identity;
        m.M21 = MathF.Tan(xRadians);
        m.M12 = MathF.Tan(yRadians);
        _state.Transform = m * _state.Transform;
    }

    private Vector2 W(float x, float y) => Vector2.Transform(new Vector2(x, y), _state.Transform);
    private Vector2 W(Vector2 p) => Vector2.Transform(p, _state.Transform);

    /// <summary>World units per local unit (average), for curve detail.</summary>
    private float LocalScale
    {
        get
        {
            var m = _state.Transform;
            return MathF.Sqrt(MathF.Abs(m.M11 * m.M22 - m.M12 * m.M21));
        }
    }

    /// <summary>How many straight pieces a circle of radius <paramref name="r"/> (local units) needs to look round.</summary>
    private int CircleSegments(float r)
    {
        float px = MathF.Max(0.5f, r * LocalScale * _pixelScale);
        float step = 2 * MathF.Acos(MathF.Max(-1, 1 - 0.25f / px));
        return Math.Clamp((int)MathF.Ceiling(MathF.Tau / MathF.Max(0.01f, step)), 8, 256);
    }

    private float Tolerance => 0.25f / MathF.Max(0.0001f, LocalScale * _pixelScale);

    // ---- clipping -----------------------------------------------------------------------

    /// <summary>
    /// Only draw inside this rectangle (local coordinates, so it turns with the transform), within any clip already set.
    /// Undone by <see cref="Restore"/> or <see cref="ResetClip"/>.
    /// </summary>
    public void ClipRect(float x, float y, float w, float h) =>
        ClipConvex(new[] { new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h) });

    /// <summary>Only draw inside this convex shape (local coordinates).</summary>
    public void ClipConvex(IReadOnlyList<Vector2> points)
    {
        if (points.Count < 3) return;
        var world = points.Select(W).ToArray();
        float area = 0;
        for (int i = 0; i < world.Length; i++)
        {
            var a = world[i]; var b = world[(i + 1) % world.Length];
            area += a.X * b.Y - b.X * a.Y;
        }
        var planes = _state.Clip != null ? new List<Plane>(_state.Clip) : new List<Plane>();
        for (int i = 0; i < world.Length; i++)
        {
            var a = world[i]; var b = world[(i + 1) % world.Length];
            var e = b - a;
            if (e.LengthSquared() < 1e-12f) continue;
            // Inward normal: depends on the winding (which a mirroring transform flips).
            var n = area > 0 ? new Vector2(-e.Y, e.X) : new Vector2(e.Y, -e.X);
            n.Normalize();
            planes.Add(new Plane(n, Vector2.Dot(n, a)));
        }
        _state.Clip = planes;
    }

    public void ResetClip() => _state.Clip = null;

    /// <summary>Back to the identity transform, keeping the clip (which is already fixed in world space).</summary>
    public void ResetTransformKeepClip() => _state.Transform = Matrix.Identity;

    // ---- emitting triangles -------------------------------------------------------------

    private Color Paint(Color c)
    {
        // Straight colour * tint * alpha, premultiplied (what the blend states expect).
        var t = _state.Tint;
        float a = c.A / 255f * t.A / 255f * _state.Alpha;
        return new Color(c.R / 255f * t.R / 255f * a, c.G / 255f * t.G / 255f * a, c.B / 255f * t.B / 255f * a, a);
    }

    private void UseBatch(bool textured, Texture2D? texture)
    {
        if (_vertices.Count > 0 && (textured != _batchTextured || texture != _batchTexture)) Flush();
        _batchTextured = textured;
        _batchTexture = texture;
        if (_vertices.Count > 60000) Flush();
    }

    private void Triangle(in V a, in V b, in V c)
    {
        if (_state.Clip is not { } planes) { Emit(a, b, c); return; }
        // Sutherland–Hodgman: cut the triangle by each clip plane, then fan what's left.
        Span<V> poly = stackalloc V[3 + planes.Count + 2];
        Span<V> next = stackalloc V[3 + planes.Count + 2];
        poly[0] = a; poly[1] = b; poly[2] = c;
        int n = 3;
        foreach (var plane in planes)
        {
            int m = 0;
            for (int i = 0; i < n; i++)
            {
                var p = poly[i]; var q = poly[(i + 1) % n];
                float dp = Vector2.Dot(plane.Normal, p.P) - plane.Offset, dq = Vector2.Dot(plane.Normal, q.P) - plane.Offset;
                if (dp >= 0) next[m++] = p;
                if ((dp >= 0) != (dq >= 0)) next[m++] = V.Lerp(p, q, dp / (dp - dq));
            }
            if (m < 3) return;
            next[..m].CopyTo(poly);
            n = m;
        }
        for (int i = 1; i < n - 1; i++) Emit(poly[0], poly[i], poly[i + 1]);
    }

    private void Emit(in V a, in V b, in V c)
    {
        Grow(a.P); Grow(b.P); Grow(c.P);
        if (_gd == null)
        {
            Recorded.Add((a.P, b.P, c.P, a.C));
            return;
        }
        _vertices.Add(new VertexPositionColorTexture(new Vector3(a.P, 0), a.C, a.UV));
        _vertices.Add(new VertexPositionColorTexture(new Vector3(b.P, 0), b.C, b.UV));
        _vertices.Add(new VertexPositionColorTexture(new Vector3(c.P, 0), c.C, c.UV));
    }

    private void Grow(Vector2 p)
    {
        DrawnBounds = DrawnBounds is { } b ? new Bounds(Vector2.Min(b.Min, p), Vector2.Max(b.Max, p)) : new Bounds(p, p);
    }

    /// <summary>Sends the waiting triangles to the GPU.</summary>
    public void Flush()
    {
        if (_vertices.Count == 0 || _gd == null) { _vertices.Clear(); return; }
        var vp = _gd.Viewport;
        var effect = _batchTextured ? _textureEffect! : _solidEffect!;
        effect.World = Matrix.Identity;
        effect.View = _view;
        effect.Projection = Matrix.CreateOrthographicOffCenter(0, vp.Width, vp.Height, 0, 0, 1);
        if (_batchTextured) effect.Texture = _batchTexture;
        _gd.BlendState = _state.Blend switch
        {
            CanvasBlend.Additive => BlendState.Additive,
            CanvasBlend.Multiply => MultiplyBlend,
            _ => BlendState.AlphaBlend,
        };
        _gd.DepthStencilState = DepthStencilState.None;
        _gd.RasterizerState = RasterizerState.CullNone;
        _gd.SamplerStates[0] = Sampler;
        var array = _vertices.ToArray();
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            _gd.DrawUserPrimitives(PrimitiveType.TriangleList, array, 0, array.Length / 3);
        }
        _vertices.Clear();
    }

    /// <summary>Sampling for textures drawn with <see cref="TexQuad"/> (Point for crisp pixel art).</summary>
    public SamplerState Sampler { get; set; } = SamplerState.LinearClamp;

    private static readonly BlendState MultiplyBlend = new()
    {
        Name = "Canvas.Multiply",
        ColorSourceBlend = Microsoft.Xna.Framework.Graphics.Blend.DestinationColor,
        ColorDestinationBlend = Microsoft.Xna.Framework.Graphics.Blend.InverseSourceAlpha,
        AlphaSourceBlend = Microsoft.Xna.Framework.Graphics.Blend.Zero,
        AlphaDestinationBlend = Microsoft.Xna.Framework.Graphics.Blend.One,
    };

    // ---- fills ----------------------------------------------------------------------------

    public void FillRect(float x, float y, float w, float h, Color color)
    {
        UseBatch(false, null);
        var c = Paint(color);
        var a = new V(W(x, y), c); var b = new V(W(x + w, y), c); var d = new V(W(x + w, y + h), c); var e = new V(W(x, y + h), c);
        Triangle(a, b, d);
        Triangle(a, d, e);
    }

    public void FillRoundRect(float x, float y, float w, float h, float radius, Color color) =>
        FillConvex(RoundRectPoints(x, y, w, h, radius), color);

    public void FillCircle(float cx, float cy, float radius, Color color) => FillEllipse(cx, cy, radius, radius, color);

    public void FillEllipse(float cx, float cy, float rx, float ry, Color color)
    {
        UseBatch(false, null);
        int n = CircleSegments(MathF.Max(rx, ry));
        var c = Paint(color);
        var centre = new V(W(cx, cy), c);
        var prev = new V(W(cx + rx, cy), c);
        for (int i = 1; i <= n; i++)
        {
            float t = i / (float)n * MathF.Tau;
            var p = new V(W(cx + MathF.Cos(t) * rx, cy + MathF.Sin(t) * ry), c);
            Triangle(centre, prev, p);
            prev = p;
        }
    }

    /// <summary>A pie slice from angle <paramref name="from"/> to <paramref name="to"/> (radians): timers, health wheels.</summary>
    public void FillPie(float cx, float cy, float radius, float from, float to, Color color)
    {
        UseBatch(false, null);
        int n = Math.Max(1, (int)MathF.Ceiling(CircleSegments(radius) * MathF.Abs(to - from) / MathF.Tau));
        var c = Paint(color);
        var centre = new V(W(cx, cy), c);
        var prev = new V(W(cx + MathF.Cos(from) * radius, cy + MathF.Sin(from) * radius), c);
        for (int i = 1; i <= n; i++)
        {
            float t = from + (to - from) * i / n;
            var p = new V(W(cx + MathF.Cos(t) * radius, cy + MathF.Sin(t) * radius), c);
            Triangle(centre, prev, p);
            prev = p;
        }
    }

    /// <summary>A convex shape (every corner pointing outwards), one colour.</summary>
    public void FillConvex(IReadOnlyList<Vector2> points, Color color)
    {
        if (points.Count < 3) return;
        UseBatch(false, null);
        var c = Paint(color);
        var first = new V(W(points[0]), c);
        for (int i = 1; i < points.Count - 1; i++) Triangle(first, new V(W(points[i]), c), new V(W(points[i + 1]), c));
    }

    /// <summary>A convex shape with a colour per corner, blended across: gradients of any shape.</summary>
    public void FillConvex(IReadOnlyList<Vector2> points, IReadOnlyList<Color> colors)
    {
        if (points.Count < 3) return;
        UseBatch(false, null);
        var first = new V(W(points[0]), Paint(colors[0]));
        for (int i = 1; i < points.Count - 1; i++)
            Triangle(first, new V(W(points[i]), Paint(colors[Math.Min(i, colors.Count - 1)])), new V(W(points[i + 1]), Paint(colors[Math.Min(i + 1, colors.Count - 1)])));
    }

    /// <summary>Any simple shape, concave too (an outline that doesn't cross itself). Triangulated by ear clipping.</summary>
    public void FillPolygon(IReadOnlyList<Vector2> points, Color color)
    {
        if (points.Count < 3) return;
        UseBatch(false, null);
        var c = Paint(color);
        foreach (var (i, j, k) in Triangulate(points))
            Triangle(new V(W(points[i]), c), new V(W(points[j]), c), new V(W(points[k]), c));
    }

    public void FillPath(CanvasPath path, Color color)
    {
        foreach (var (pts, _) in path.Flatten(Tolerance)) FillPolygon(pts, color);
    }

    // ---- gradients and glows --------------------------------------------------------------

    /// <summary>A rectangle fading from <paramref name="from"/> to <paramref name="to"/>, top to bottom (or left to right).</summary>
    public void GradientRect(float x, float y, float w, float h, Color from, Color to, bool horizontal = false)
    {
        var pts = new[] { new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h) };
        FillConvex(pts, horizontal ? new[] { from, to, to, from } : new[] { from, from, to, to });
    }

    /// <summary>
    /// A soft round light: <paramref name="color"/> in the middle fading smoothly to nothing at <paramref name="radius"/>.
    /// Usually drawn with <see cref="CanvasBlend.Additive"/>.
    /// </summary>
    public void Glow(float cx, float cy, float radius, Color color)
    {
        // Rings with a smooth (quadratic) falloff look like light rather than a flat cone.
        float[] radii = { 0, 0.25f, 0.5f, 0.75f, 1f };
        for (int i = 0; i < radii.Length - 1; i++)
        {
            float t0 = radii[i], t1 = radii[i + 1];
            var c0 = color * ((1 - t0) * (1 - t0));
            var c1 = color * ((1 - t1) * (1 - t1));
            Ring(cx, cy, radius * t0, radius * t1, c0, c1);
        }
    }

    /// <summary>A band between two radii, colour blending from inner to outer edge (rings, halos, shockwaves).</summary>
    public void Ring(float cx, float cy, float innerRadius, float outerRadius, Color inner, Color outer) =>
        EllipseRing(cx, cy, innerRadius, innerRadius, outerRadius, outerRadius, inner, outer);

    /// <summary>An elliptical band (e.g. a squashed halo or a shadow under a character).</summary>
    public void EllipseRing(float cx, float cy, float innerRx, float innerRy, float outerRx, float outerRy, Color inner, Color outer)
    {
        UseBatch(false, null);
        int n = CircleSegments(MathF.Max(outerRx, outerRy));
        Color ci = Paint(inner), co = Paint(outer);
        for (int i = 0; i < n; i++)
        {
            float a0 = i / (float)n * MathF.Tau, a1 = (i + 1) / (float)n * MathF.Tau;
            var i0 = new V(W(cx + MathF.Cos(a0) * innerRx, cy + MathF.Sin(a0) * innerRy), ci);
            var i1 = new V(W(cx + MathF.Cos(a1) * innerRx, cy + MathF.Sin(a1) * innerRy), ci);
            var o0 = new V(W(cx + MathF.Cos(a0) * outerRx, cy + MathF.Sin(a0) * outerRy), co);
            var o1 = new V(W(cx + MathF.Cos(a1) * outerRx, cy + MathF.Sin(a1) * outerRy), co);
            Triangle(i0, o0, o1);
            if (innerRx > 0 || innerRy > 0) Triangle(i0, o1, i1); // with no hole, i0 and i1 are both the centre
        }
    }

    // ---- strokes ----------------------------------------------------------------------------

    /// <summary>A line <paramref name="width"/> thick, with round ends unless <paramref name="roundCaps"/> is false.</summary>
    public void Line(float x0, float y0, float x1, float y1, float width, Color color, bool roundCaps = true) =>
        Stroke(new[] { new Vector2(x0, y0), new Vector2(x1, y1) }, width, width, color, color, false, roundCaps);

    /// <summary>Connected lines with mitred corners. <paramref name="closed"/> joins the last point back to the first.</summary>
    public void Polyline(IReadOnlyList<Vector2> points, float width, Color color, bool closed = false, bool roundCaps = true) =>
        Stroke(points, width, width, color, color, closed, roundCaps && !closed);

    /// <summary>
    /// A stroke that changes width (and colour) along its length: brush strokes, tails, hair, speed lines.
    /// A width of 0 at an end makes a point.
    /// </summary>
    public void Taper(IReadOnlyList<Vector2> points, float startWidth, float endWidth, Color startColor, Color? endColor = null) =>
        Stroke(points, startWidth, endWidth, startColor, endColor ?? startColor, false, true);

    public void StrokeRect(float x, float y, float w, float h, float width, Color color) =>
        Polyline(new[] { new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h) }, width, color, closed: true);

    public void StrokeRoundRect(float x, float y, float w, float h, float radius, float width, Color color) =>
        Polyline(RoundRectPoints(x, y, w, h, radius), width, color, closed: true);

    public void StrokeCircle(float cx, float cy, float radius, float width, Color color) =>
        Ring(cx, cy, MathF.Max(0, radius - width / 2), radius + width / 2, color, color);

    public void StrokeEllipse(float cx, float cy, float rx, float ry, float width, Color color) =>
        EllipseRing(cx, cy, MathF.Max(0, rx - width / 2), MathF.Max(0, ry - width / 2), rx + width / 2, ry + width / 2, color, color);

    public void StrokePolygon(IReadOnlyList<Vector2> points, float width, Color color) => Polyline(points, width, color, closed: true);

    public void StrokePath(CanvasPath path, float width, Color color)
    {
        foreach (var (pts, closed) in path.Flatten(Tolerance)) Polyline(pts, width, color, closed);
    }

    private void Stroke(IReadOnlyList<Vector2> pts, float w0, float w1, Color c0, Color c1, bool closed, bool roundCaps)
    {
        // Drop repeated points: they have no direction.
        var p = new List<Vector2>(pts.Count);
        foreach (var q in pts) if (p.Count == 0 || Vector2.DistanceSquared(p[^1], q) > 1e-8f) p.Add(q);
        if (closed && p.Count > 2 && Vector2.DistanceSquared(p[0], p[^1]) < 1e-8f) p.RemoveAt(p.Count - 1);
        if (p.Count < 2) return;
        UseBatch(false, null);

        int n = p.Count;
        float total = 0;
        var along = new float[n + 1];
        for (int i = 1; i <= n; i++)
        {
            if (i == n && !closed) break;
            total += Vector2.Distance(p[i - 1], p[i % n]);
            along[i] = total;
        }
        float Width(float d) => MathHelper.Lerp(w0, w1, total <= 0 ? 0 : d / total) / 2;
        Color Col(float d) => Paint(Color.Lerp(c0, c1, total <= 0 ? 0 : d / total));

        // Offset points either side of each corner, mitred (and limited, so sharp corners don't spike).
        int count = closed ? n + 1 : n;
        var left = new Vector2[count];
        var right = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            int idx = i % n;
            Vector2 dirIn = Vector2.Zero, dirOut = Vector2.Zero;
            if (closed || idx > 0) dirIn = Vector2.Normalize(p[idx] - p[(idx - 1 + n) % n]);
            if (closed || idx < n - 1) dirOut = Vector2.Normalize(p[(idx + 1) % n] - p[idx]);
            if (dirIn == Vector2.Zero) dirIn = dirOut;
            if (dirOut == Vector2.Zero) dirOut = dirIn;
            var nIn = new Vector2(-dirIn.Y, dirIn.X);
            var nOut = new Vector2(-dirOut.Y, dirOut.X);
            var miter = nIn + nOut;
            miter = miter.LengthSquared() < 1e-6f ? nOut : Vector2.Normalize(miter);
            float hw = Width(along[i]);
            float len = hw / MathF.Max(0.25f, Vector2.Dot(miter, nOut));
            left[i] = p[idx] + miter * len;
            right[i] = p[idx] - miter * len;
        }
        for (int i = 0; i < count - 1; i++)
        {
            var ca = Col(along[i]);
            var cb = Col(along[i + 1]);
            var l0 = new V(W(left[i]), ca); var r0 = new V(W(right[i]), ca);
            var l1 = new V(W(left[i + 1]), cb); var r1 = new V(W(right[i + 1]), cb);
            Triangle(l0, r0, r1);
            Triangle(l0, r1, l1);
        }
        if (roundCaps)
        {
            Cap(p[0], Vector2.Normalize(p[0] - p[1]), Width(0), Col(0));
            Cap(p[n - 1], Vector2.Normalize(p[n - 1] - p[n - 2]), Width(total), Col(total));
        }
    }

    /// <summary>A half circle on the end of a stroke, facing <paramref name="outward"/>.</summary>
    private void Cap(Vector2 at, Vector2 outward, float radius, Color c)
    {
        if (radius <= 0) return;
        int n = Math.Max(4, CircleSegments(radius) / 2);
        float start = MathF.Atan2(outward.Y, outward.X) - MathF.PI / 2;
        var centre = new V(W(at), c);
        var prev = new V(W(at + new Vector2(MathF.Cos(start), MathF.Sin(start)) * radius), c);
        for (int i = 1; i <= n; i++)
        {
            float t = start + MathF.PI * i / n;
            var q = new V(W(at + new Vector2(MathF.Cos(t), MathF.Sin(t)) * radius), c);
            Triangle(centre, prev, q);
            prev = q;
        }
    }

    // ---- textures ----------------------------------------------------------------------------

    /// <summary>
    /// Draws (part of) a texture onto any four corners, given clockwise from top-left in local coordinates. Follows the
    /// transform, alpha, tint, blend and clip like every shape. Textures should be premultiplied (the engine's are).
    /// </summary>
    public void TexQuad(Texture2D texture, Vector2 topLeft, Vector2 topRight, Vector2 bottomRight, Vector2 bottomLeft,
                        Rectangle? source = null, Color? color = null)
    {
        UseBatch(true, texture);
        var src = source ?? new Rectangle(0, 0, texture.Width, texture.Height);
        float u0 = src.Left / (float)texture.Width, u1 = src.Right / (float)texture.Width;
        float v0 = src.Top / (float)texture.Height, v1 = src.Bottom / (float)texture.Height;
        var c = Paint(color ?? Color.White);
        var a = new V(W(topLeft), c, new Vector2(u0, v0));
        var b = new V(W(topRight), c, new Vector2(u1, v0));
        var d = new V(W(bottomRight), c, new Vector2(u1, v1));
        var e = new V(W(bottomLeft), c, new Vector2(u0, v1));
        Triangle(a, b, d);
        Triangle(a, d, e);
    }

    /// <summary>Draws (part of) a texture into a rectangle.</summary>
    public void Image(Texture2D texture, float x, float y, float w, float h, Rectangle? source = null, Color? color = null) =>
        TexQuad(texture, new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h), source, color);

    // ---- text ----------------------------------------------------------------------------------

    private static FontSystem? _builtInFont;
    private static FontSystem BuiltInFont
    {
        get
        {
            if (_builtInFont != null) return _builtInFont;
            var fonts = new FontSystem(new FontSystemSettings { FontResolutionFactor = 2f, KernelWidth = 2, KernelHeight = 2 });
            fonts.AddFont(Assets.AssetManager.DefaultFontData);
            return _builtInFont = fonts;
        }
    }

    /// <summary>
    /// Font sizes rounded to a few steps, so animated text doesn't make the font library build a new glyph atlas for
    /// every size (the difference is made up by scaling).
    /// </summary>
    public static float QuantizeSize(float size) => size <= 24 ? MathF.Max(4, MathF.Round(size)) : size <= 64 ? MathF.Round(size / 2) * 2 : MathF.Round(size / 4) * 4;

    /// <summary>The size of <paramref name="text"/> at <paramref name="size"/> pixels, in local units.</summary>
    public Vector2 Measure(string text, float size)
    {
        if (string.IsNullOrEmpty(text)) return Vector2.Zero;
        float q = QuantizeSize(size);
        return (Font ?? BuiltInFont).GetFont(q).MeasureString(text) * (size / q);
    }

    /// <summary>
    /// Writes text with its top at <paramref name="y"/> and its left, centre or right at <paramref name="x"/>.
    /// Follows the transform (rotation, scale), alpha and tint. Not clipped by <see cref="ClipRect"/>. Returns its width.
    /// </summary>
    public float Text(string text, float x, float y, float size, Color color, CanvasAlign align = CanvasAlign.Left)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        float q = QuantizeSize(size);
        var font = (Font ?? BuiltInFont).GetFont(q);
        float k = size / q;
        var measured = font.MeasureString(text) * k;
        float offset = align switch { CanvasAlign.Center => measured.X / 2, CanvasAlign.Right => measured.X, _ => 0 };
        var topLeft = new Vector2(x - offset, y);
        Grow(W(topLeft)); Grow(W(topLeft + measured));
        if (_gd == null || _textBatch == null) return measured.X;

        Flush();
        var m = _state.Transform;
        float rotation = MathF.Atan2(m.M12, m.M11);
        var scale = new Vector2(new Vector2(m.M11, m.M12).Length(), new Vector2(m.M21, m.M22).Length()) * k;
        _textBatch.Begin(SpriteSortMode.Deferred, _state.Blend == CanvasBlend.Additive ? BlendState.Additive : BlendState.AlphaBlend,
            SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, null, _view);
        font.DrawText(_textBatch, text, W(topLeft), Paint(color), rotation, Vector2.Zero, scale);
        _textBatch.End();
        return measured.X;
    }

    // ---- shape helpers ---------------------------------------------------------------------------

    private List<Vector2> RoundRectPoints(float x, float y, float w, float h, float r)
    {
        r = Math.Clamp(r, 0, MathF.Min(w, h) / 2);
        var pts = new List<Vector2>();
        if (r <= 0)
        {
            pts.AddRange(new[] { new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h) });
            return pts;
        }
        int n = Math.Max(2, CircleSegments(r) / 4);
        void Corner(float cx, float cy, float start)
        {
            for (int i = 0; i <= n; i++)
            {
                float t = start + MathF.PI / 2 * i / n;
                pts.Add(new Vector2(cx + MathF.Cos(t) * r, cy + MathF.Sin(t) * r));
            }
        }
        Corner(x + w - r, y + r, -MathF.PI / 2);
        Corner(x + w - r, y + h - r, 0);
        Corner(x + r, y + h - r, MathF.PI / 2);
        Corner(x + r, y + r, MathF.PI);
        return pts;
    }

    /// <summary>Ear-clipping triangulation of a simple polygon (either winding). Returns index triples.</summary>
    public static List<(int, int, int)> Triangulate(IReadOnlyList<Vector2> points)
    {
        var result = new List<(int, int, int)>();
        int n = points.Count;
        if (n < 3) return result;
        float area = 0;
        for (int i = 0; i < n; i++)
        {
            var a = points[i]; var b = points[(i + 1) % n];
            area += a.X * b.Y - b.X * a.Y;
        }
        bool ccw = area > 0;
        var idx = Enumerable.Range(0, n).ToList();
        int guard = 0;
        while (idx.Count > 3 && guard++ < n * n)
        {
            bool clipped = false;
            for (int i = 0; i < idx.Count; i++)
            {
                int ia = idx[(i - 1 + idx.Count) % idx.Count], ib = idx[i], ic = idx[(i + 1) % idx.Count];
                var a = points[ia]; var b = points[ib]; var c = points[ic];
                float cross = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                if (ccw ? cross <= 1e-9f : cross >= -1e-9f) continue; // reflex (or flat) corner: not an ear
                bool inside = false;
                foreach (int j in idx)
                {
                    if (j == ia || j == ib || j == ic) continue;
                    if (InTriangle(points[j], a, b, c)) { inside = true; break; }
                }
                if (inside) continue;
                result.Add((ia, ib, ic));
                idx.RemoveAt(i);
                clipped = true;
                break;
            }
            if (!clipped) break; // self-intersecting or degenerate: fan what's left
        }
        for (int i = 1; i < idx.Count - 1; i++) result.Add((idx[0], idx[i], idx[i + 1]));
        return result;
    }

    private static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float d1 = (p.X - b.X) * (a.Y - b.Y) - (a.X - b.X) * (p.Y - b.Y);
        float d2 = (p.X - c.X) * (b.Y - c.Y) - (b.X - c.X) * (p.Y - c.Y);
        float d3 = (p.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (p.Y - a.Y);
        bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(neg && pos);
    }

    public void Dispose()
    {
        _solidEffect?.Dispose();
        _textureEffect?.Dispose();
        _textBatch?.Dispose();
    }
}
