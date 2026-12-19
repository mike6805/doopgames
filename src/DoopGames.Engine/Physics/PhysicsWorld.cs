using Microsoft.Xna.Framework;
using nkast.Aether.Physics2D.Dynamics;
using nkast.Aether.Physics2D.Dynamics.Contacts;
using AetherWorld = nkast.Aether.Physics2D.Dynamics.World;

namespace DoopGames;

/// <summary>Information about a collision, from the point of view of the component receiving it.</summary>
public sealed class Collision
{
    /// <summary>The object we hit.</summary>
    public GameObject GameObject { get; init; } = null!;
    /// <summary>The collider we hit.</summary>
    public Collider2D Collider { get; init; } = null!;
    /// <summary>Our own collider that was involved.</summary>
    public Collider2D OwnCollider { get; init; } = null!;
    /// <summary>Points from us towards the other object.</summary>
    public Vector2 Normal { get; init; }
    /// <summary>Approximate contact point in world space (pixels).</summary>
    public Vector2 Point { get; init; }
}

public readonly record struct RaycastHit(Collider2D Collider, Vector2 Point, Vector2 Normal, float Distance)
{
    public GameObject GameObject => Collider.GameObject;
}

/// <summary>
/// The scene's physics, powered by Aether.Physics2D (a C# port of Box2D).
/// Doop works in pixels; this class converts to and from physics meters for you.
/// </summary>
public sealed class PhysicsWorld : IDisposable
{
    private readonly Scene _scene;
    private readonly Dictionary<GameObject, BodyEntry> _entries = new();
    private readonly HashSet<GameObject> _dirty = new();
    private readonly List<PendingEvent> _events = new();

    private sealed class BodyEntry
    {
        public Body Body = null!;
        public int TransformVersion;
        public Vector2 BuiltScale;
    }

    /// <summary>A body's motion, saved in snapshots (positions come from the transforms).</summary>
    internal readonly record struct BodyState(GameObject Owner, Vector2 LinearVelocity, float AngularVelocity, bool Awake);

    internal void CaptureBodies(List<BodyState> into)
    {
        Flush();
        foreach (var (go, e) in _entries)
            into.Add(new BodyState(go, e.Body.LinearVelocity, e.Body.AngularVelocity, e.Body.Awake));
    }

    /// <summary>Throws away every body and builds them again from the restored objects, with their saved motion.</summary>
    internal void RestoreBodies(List<BodyState> bodies)
    {
        foreach (var e in _entries.Values) World.Remove(e.Body);
        _entries.Clear();
        _dirty.Clear();
        _events.Clear();
        foreach (var go in _scene.AllObjects) _dirty.Add(go);
        Flush();
        foreach (var b in bodies)
            if (_entries.TryGetValue(b.Owner, out var e))
            {
                e.Body.LinearVelocity = b.LinearVelocity;
                e.Body.AngularVelocity = b.AngularVelocity;
                e.Body.Awake = b.Awake;
            }
    }

    private readonly record struct PendingEvent(bool Enter, Collider2D Self, Collider2D Other, Vector2 Normal, Vector2 Point);

    internal PhysicsWorld(Scene scene)
    {
        _scene = scene;
        PixelsPerMeter = scene.Settings.PixelsPerMeter <= 0 ? 64f : scene.Settings.PixelsPerMeter;
        World = new AetherWorld(scene.Settings.Gravity / PixelsPerMeter);
    }

    /// <summary>The underlying Aether world, for advanced use (joints, controllers, ...). Units are meters.</summary>
    public AetherWorld World { get; }
    public float PixelsPerMeter { get; }

    /// <summary>Gravity in pixels per second squared.</summary>
    public Vector2 Gravity
    {
        get => World.Gravity * PixelsPerMeter;
        set => World.Gravity = value / PixelsPerMeter;
    }

    public float ToMeters(float pixels) => pixels / PixelsPerMeter;
    public Vector2 ToMeters(Vector2 pixels) => pixels / PixelsPerMeter;
    public float ToPixels(float meters) => meters * PixelsPerMeter;
    public Vector2 ToPixels(Vector2 meters) => meters * PixelsPerMeter;

    internal Body? GetBody(GameObject go)
    {
        Flush();
        return _entries.TryGetValue(go, out var e) ? e.Body : null;
    }

    /// <summary>Marks an object's body to be rebuilt before the next step (colliders or body settings changed).</summary>
    internal void MarkDirty(GameObject go) => _dirty.Add(go);

    /// <summary>Rebuilds the bodies of every object whose physics components changed.</summary>
    internal void Flush()
    {
        if (_dirty.Count == 0) return;
        foreach (var go in _dirty.ToArray()) Rebuild(go);
        _dirty.Clear();
    }

    private void Rebuild(GameObject go)
    {
        Vector2 keepVelocity = Vector2.Zero;
        float keepAngular = 0;
        if (_entries.Remove(go, out var old))
        {
            keepVelocity = old.Body.LinearVelocity;
            keepAngular = old.Body.AngularVelocity;
            World.Remove(old.Body);
        }
        if (go.IsDestroyed || go.Scene != _scene || !go.ActiveInHierarchy) return;

        var rb = go.GetComponent<Rigidbody2D>();
        if (rb is { IsActiveAndEnabled: false }) rb = null;
        var colliders = go.GetComponents<Collider2D>().Where(c => c.IsActiveAndEnabled).ToList();
        if (rb == null && colliders.Count == 0) return;

        var t = go.Transform;
        var body = World.CreateBody(ToMeters(t.Position), t.RotationRadians, rb == null ? BodyType.Static : ToAether(rb.BodyType));
        body.Tag = go;
        if (rb != null)
        {
            rb.ApplySettings(body);
            body.LinearVelocity = keepVelocity == Vector2.Zero ? ToMeters(rb.PendingVelocity ?? Vector2.Zero) : keepVelocity;
            body.AngularVelocity = keepAngular;
            rb.PendingVelocity = null;
        }

        var scale = t.Scale;
        foreach (var col in colliders)
        {
            foreach (var fixture in col.CreateFixtures(body, this, scale))
            {
                fixture.Tag = col;
                fixture.IsSensor = col.IsTrigger;
                fixture.Friction = col.Friction;
                fixture.Restitution = col.Bounciness;
                fixture.OnCollision += OnCollision;
                fixture.OnSeparation += OnSeparation;
            }
        }
        if (rb is { Mass: > 0 } && body.BodyType == BodyType.Dynamic)
            body.Mass = rb.Mass;

        _entries[go] = new BodyEntry { Body = body, TransformVersion = t.Version, BuiltScale = scale };
    }

    private static BodyType ToAether(RigidbodyType type) => type switch
    {
        RigidbodyType.Static => BodyType.Static,
        RigidbodyType.Kinematic => BodyType.Kinematic,
        _ => BodyType.Dynamic,
    };

    private bool OnCollision(Fixture sender, Fixture other, Contact contact)
    {
        if (sender.Tag is Collider2D self && other.Tag is Collider2D otherCol)
        {
            contact.GetWorldManifold(out var normal, out var points);
            if (contact.FixtureA != sender) normal = -normal;
            _events.Add(new PendingEvent(true, self, otherCol, normal, ToPixels(points[0])));
        }
        return true;
    }

    private void OnSeparation(Fixture sender, Fixture other, Contact? contact)
    {
        if (sender.Tag is Collider2D self && other.Tag is Collider2D otherCol)
            _events.Add(new PendingEvent(false, self, otherCol, Vector2.Zero, Vector2.Zero));
    }

    /// <summary>Called by the scene once per fixed step.</summary>
    internal void Step(float dt)
    {
        Flush();

        // Push transforms the game moved (and all kinematic/static bodies) into the physics world.
        foreach (var (go, e) in _entries)
        {
            var t = go.Transform;
            if (t.Scale != e.BuiltScale) { _dirty.Add(go); continue; }
            if (t.Version != e.TransformVersion)
            {
                e.Body.SetTransform(ToMeters(t.Position), t.RotationRadians);
                e.Body.Awake = true;
                e.TransformVersion = t.Version;
            }
        }
        Flush();

        // Gravity scale: Aether has no per-body gravity scale, so apply the difference as a force.
        foreach (var (go, e) in _entries)
        {
            if (e.Body.BodyType != BodyType.Dynamic) continue;
            var rb = go.GetComponent<Rigidbody2D>();
            if (rb == null) continue;
            e.Body.IgnoreGravity = rb.GravityScale == 0f;
            if (rb.GravityScale != 1f && rb.GravityScale != 0f)
                e.Body.ApplyForce(World.Gravity * (rb.GravityScale - 1f) * e.Body.Mass);
        }

        World.Step(dt);

        // Pull simulated positions back into the transforms.
        foreach (var (go, e) in _entries)
        {
            if (e.Body.BodyType != BodyType.Dynamic) continue;
            var t = go.Transform;
            t.Position = ToPixels(e.Body.Position);
            t.RotationRadians = e.Body.Rotation;
            e.TransformVersion = t.Version;
        }

        DispatchEvents();
    }

    private void DispatchEvents()
    {
        if (_events.Count == 0) return;
        var events = _events.ToArray();
        _events.Clear();
        foreach (var ev in events)
        {
            if (ev.Self.IsDestroyed || ev.Other.IsDestroyed) continue;
            var go = ev.Self.GameObject;
            if (go.IsDestroyed) continue;
            bool trigger = ev.Self.IsTrigger || ev.Other.IsTrigger;
            var collision = trigger ? null : new Collision
            {
                GameObject = ev.Other.GameObject,
                Collider = ev.Other,
                OwnCollider = ev.Self,
                Normal = ev.Normal,
                Point = ev.Point,
            };
            foreach (var c in go.Components.ToArray())
            {
                if (!c.IsActiveAndEnabled) continue;
                if (trigger)
                {
                    if (ev.Enter) Scene.SafeCall(c, x => x.OnTriggerEnter(ev.Other), "OnTriggerEnter");
                    else Scene.SafeCall(c, x => x.OnTriggerExit(ev.Other), "OnTriggerExit");
                }
                else
                {
                    if (ev.Enter) Scene.SafeCall(c, x => x.OnCollisionEnter(collision!), "OnCollisionEnter");
                    else Scene.SafeCall(c, x => x.OnCollisionExit(collision!), "OnCollisionExit");
                }
            }
        }
    }

    // ---- queries ----------------------------------------------------------------------

    /// <summary>Casts a ray from <paramref name="from"/> to <paramref name="to"/> (pixels) and returns the closest hit.</summary>
    public bool Raycast(Vector2 from, Vector2 to, out RaycastHit hit, GameObject? ignore = null, bool includeTriggers = false)
    {
        Flush();
        RaycastHit best = default;
        bool found = false;
        float length = Vector2.Distance(from, to);
        if (length <= 0.0001f) { hit = default; return false; }

        World.RayCast((fixture, point, normal, fraction) =>
        {
            if (fixture.Tag is not Collider2D col) return -1;
            if (ignore != null && col.GameObject == ignore) return -1;
            if (fixture.IsSensor && !includeTriggers) return -1;
            best = new RaycastHit(col, ToPixels(point), normal, fraction * length);
            found = true;
            return fraction; // clip the ray: keep looking for anything closer
        }, ToMeters(from), ToMeters(to));

        hit = best;
        return found;
    }

    /// <summary>Returns every collider overlapping the point (pixels).</summary>
    public List<Collider2D> OverlapPoint(Vector2 point)
    {
        Flush();
        var result = new List<Collider2D>();
        var p = ToMeters(point);
        var aabb = new nkast.Aether.Physics2D.Collision.AABB(p - new Vector2(0.001f), p + new Vector2(0.001f));
        World.QueryAABB(fixture =>
        {
            if (fixture.Tag is Collider2D col && fixture.TestPoint(ref p) && !result.Contains(col)) result.Add(col);
            return true;
        }, ref aabb);
        return result;
    }

    /// <summary>Returns every collider whose bounds overlap the rectangle (pixels).</summary>
    public List<Collider2D> OverlapArea(Vector2 min, Vector2 max)
    {
        Flush();
        var result = new List<Collider2D>();
        var aabb = new nkast.Aether.Physics2D.Collision.AABB(ToMeters(min), ToMeters(max));
        World.QueryAABB(fixture =>
        {
            if (fixture.Tag is Collider2D col && !result.Contains(col)) result.Add(col);
            return true;
        }, ref aabb);
        return result;
    }

    public void Dispose()
    {
        World.Clear();
        _entries.Clear();
        _dirty.Clear();
        _events.Clear();
    }
}
