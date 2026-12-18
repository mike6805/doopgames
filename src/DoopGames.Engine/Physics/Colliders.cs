using Microsoft.Xna.Framework;
using nkast.Aether.Physics2D.Common;
using nkast.Aether.Physics2D.Dynamics;

namespace DoopGames;

/// <summary>Base class for collision shapes. Without a Rigidbody2D, a collider is a static wall.</summary>
public abstract class Collider2D : Component
{
    private Vector2 _offset;
    private bool _isTrigger;
    private float _friction = 0.4f;
    private float _bounciness;
    private float _density = 1f;

    /// <summary>Shift of the shape from the object's position, in pixels.</summary>
    public Vector2 Offset { get => _offset; set { _offset = value; Dirty(); } }

    [Tooltip("Triggers detect overlaps (OnTriggerEnter) but don't block movement.")]
    public bool IsTrigger { get => _isTrigger; set { _isTrigger = value; Dirty(); } }

    [Range(0, 1)]
    public float Friction { get => _friction; set { _friction = value; Dirty(); } }

    [Range(0, 1), Tooltip("0 = no bounce, 1 = bounces back with full speed.")]
    public float Bounciness { get => _bounciness; set { _bounciness = value; Dirty(); } }

    [Tooltip("Used to work out the body's mass.")]
    public float Density { get => _density; set { _density = MathF.Max(0.0001f, value); Dirty(); } }

    public Rigidbody2D? AttachedRigidbody => GetComponent<Rigidbody2D>();

    /// <summary>Creates the Aether fixtures for this shape. <paramref name="scale"/> is the object's world scale.</summary>
    internal abstract IEnumerable<Fixture> CreateFixtures(Body body, PhysicsWorld world, Vector2 scale);

    /// <summary>The shape outline in world space (pixels), for gizmos and picking.</summary>
    public abstract Vector2[] GetWorldOutline();

    public Bounds GetBounds() => Bounds.FromPoints(GetWorldOutline());

    public override void OnEnable() => Dirty();
    public override void OnDisable() => Dirty();
    public override void OnDestroy() => Dirty();

    protected void Dirty()
    {
        if (GameObject?.Scene?.Physics is { } p) p.MarkDirty(GameObject);
    }

    public override void OnDrawGizmos(Gizmos gizmos)
    {
        gizmos.Polygon(GetWorldOutline(), IsTrigger ? new Color(255, 200, 60) : new Color(80, 255, 120));
    }
}

/// <summary>A rectangle collision shape.</summary>
[AddComponentMenu("Physics/Box Collider 2D")]
public sealed class BoxCollider2D : Collider2D
{
    private Vector2 _size = new(64, 64);

    /// <summary>Width and height in pixels (before the object's scale).</summary>
    public Vector2 Size { get => _size; set { _size = Vector2.Max(value, new Vector2(0.01f)); Dirty(); } }

    internal override IEnumerable<Fixture> CreateFixtures(Body body, PhysicsWorld world, Vector2 scale)
    {
        var size = world.ToMeters(_size * Abs(scale));
        var offset = world.ToMeters(Offset * scale);
        yield return body.CreateRectangle(MathF.Max(size.X, 0.001f), MathF.Max(size.Y, 0.001f), Density, offset);
    }

    public override Vector2[] GetWorldOutline()
    {
        var h = _size / 2;
        var m = Transform.WorldMatrix;
        return new[]
        {
            Vector2.Transform(Offset + new Vector2(-h.X, -h.Y), m),
            Vector2.Transform(Offset + new Vector2(h.X, -h.Y), m),
            Vector2.Transform(Offset + new Vector2(h.X, h.Y), m),
            Vector2.Transform(Offset + new Vector2(-h.X, h.Y), m),
        };
    }

    private static Vector2 Abs(Vector2 v) => new(MathF.Abs(v.X), MathF.Abs(v.Y));
}

/// <summary>A circle collision shape.</summary>
[AddComponentMenu("Physics/Circle Collider 2D")]
public sealed class CircleCollider2D : Collider2D
{
    private float _radius = 32;

    /// <summary>Radius in pixels (scaled by the larger of the object's X/Y scale).</summary>
    public float Radius { get => _radius; set { _radius = MathF.Max(0.01f, value); Dirty(); } }

    internal override IEnumerable<Fixture> CreateFixtures(Body body, PhysicsWorld world, Vector2 scale)
    {
        float s = MathF.Max(MathF.Abs(scale.X), MathF.Abs(scale.Y));
        yield return body.CreateCircle(world.ToMeters(_radius * s), Density, world.ToMeters(Offset * scale));
    }

    public override Vector2[] GetWorldOutline()
    {
        var scale = Transform.Scale;
        float r = _radius * MathF.Max(MathF.Abs(scale.X), MathF.Abs(scale.Y));
        var center = Transform.TransformPoint(Offset);
        var pts = new Vector2[32];
        for (int i = 0; i < pts.Length; i++)
        {
            float a = i / (float)pts.Length * MathF.Tau;
            pts[i] = center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
        }
        return pts;
    }
}

/// <summary>A convex polygon collision shape (up to 8 points), e.g. a slope or a triangle.</summary>
[AddComponentMenu("Physics/Polygon Collider 2D")]
public sealed class PolygonCollider2D : Collider2D
{
    private Vector2[] _points = { new(-32, 32), new(32, 32), new(0, -32) };

    /// <summary>Points in pixels, relative to the object. Must form a convex shape.</summary>
    public Vector2[] Points { get => _points; set { _points = value ?? Array.Empty<Vector2>(); Dirty(); } }

    internal override IEnumerable<Fixture> CreateFixtures(Body body, PhysicsWorld world, Vector2 scale)
    {
        if (_points.Length < 3) yield break;
        var verts = new Vertices(_points.Take(8).Select(p => world.ToMeters((p + Offset) * scale)));
        if (verts.GetSignedArea() < 0) verts.Reverse(); // Aether wants counter-clockwise
        yield return body.CreatePolygon(verts, Density);
    }

    public override Vector2[] GetWorldOutline()
    {
        var m = Transform.WorldMatrix;
        return _points.Select(p => Vector2.Transform(p + Offset, m)).ToArray();
    }
}
