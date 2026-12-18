using Microsoft.Xna.Framework;
using nkast.Aether.Physics2D.Dynamics;

namespace DoopGames;

public enum RigidbodyType
{
    /// <summary>Moved by physics: falls, bounces, gets pushed.</summary>
    Dynamic,
    /// <summary>Moved only by your code (or velocity), pushes dynamic bodies but is not pushed.</summary>
    Kinematic,
    /// <summary>Never moves. Walls and floors.</summary>
    Static,
}

/// <summary>Makes a GameObject take part in the physics simulation. Add colliders to give it a shape.</summary>
[AddComponentMenu("Physics/Rigidbody 2D")]
[DisallowMultiple]
public sealed class Rigidbody2D : Component
{
    private RigidbodyType _bodyType = RigidbodyType.Dynamic;
    private bool _fixedRotation;
    private float _linearDamping;
    private float _angularDamping = 0.05f;
    private bool _continuous;
    private float _mass;

    internal Vector2? PendingVelocity;

    public RigidbodyType BodyType { get => _bodyType; set { _bodyType = value; Dirty(); } }

    [Tooltip("1 = normal gravity, 0 = floats, 2 = falls twice as fast.")]
    public float GravityScale { get; set; } = 1f;

    [Tooltip("Stops the body from rotating. Usually on for player characters.")]
    public bool FixedRotation { get => _fixedRotation; set { _fixedRotation = value; Apply(b => b.FixedRotation = value); } }

    [Range(0, 10)]
    public float LinearDamping { get => _linearDamping; set { _linearDamping = value; Apply(b => b.LinearDamping = value); } }

    [Range(0, 10)]
    public float AngularDamping { get => _angularDamping; set { _angularDamping = value; Apply(b => b.AngularDamping = value); } }

    [Tooltip("0 = work it out from the colliders' density.")]
    public float Mass { get => _mass; set { _mass = MathF.Max(0, value); Dirty(); } }

    [Tooltip("Continuous collision detection, for fast objects like bullets.")]
    public bool Continuous { get => _continuous; set { _continuous = value; Apply(b => b.IsBullet = value); } }

    /// <summary>The underlying Aether body (meters!). Null when not playing.</summary>
    public Body? Body => Scene?.Physics?.GetBody(GameObject);

    /// <summary>Velocity in pixels per second.</summary>
    [DontSerialize]
    public Vector2 Velocity
    {
        get => Body is { } b && Scene?.Physics is { } p ? p.ToPixels(b.LinearVelocity) : PendingVelocity ?? Vector2.Zero;
        set
        {
            if (Body is { } b && Scene?.Physics is { } p) { b.LinearVelocity = p.ToMeters(value); b.Awake = true; }
            else PendingVelocity = value;
        }
    }

    /// <summary>Angular velocity in degrees per second.</summary>
    [DontSerialize]
    public float AngularVelocity
    {
        get => (Body?.AngularVelocity ?? 0) * MathUtil.Rad2Deg;
        set { if (Body is { } b) b.AngularVelocity = value * MathUtil.Deg2Rad; }
    }

    /// <summary>Pushes the body continuously (call every FixedUpdate). Force in pixel units.</summary>
    public void AddForce(Vector2 force)
    {
        if (Body is { } b && Scene?.Physics is { } p) b.ApplyForce(p.ToMeters(force));
    }

    /// <summary>An instant kick, e.g. a jump. Changes velocity by impulse / mass.</summary>
    public void AddImpulse(Vector2 impulse)
    {
        if (Body is { } b && Scene?.Physics is { } p) b.ApplyLinearImpulse(p.ToMeters(impulse));
    }

    public void AddTorque(float torque) => Body?.ApplyTorque(torque);

    /// <summary>Moves the body to a position (pixels), resetting physics interpolation.</summary>
    public void MovePosition(Vector2 position) => Transform.Position = position;

    internal void ApplySettings(Body body)
    {
        body.FixedRotation = _fixedRotation;
        body.LinearDamping = _linearDamping;
        body.AngularDamping = _angularDamping;
        body.IsBullet = _continuous;
        body.IgnoreGravity = GravityScale == 0f;
    }

    public override void OnEnable() => Dirty();
    public override void OnDisable() => Dirty();
    public override void OnDestroy() => Dirty();

    private void Dirty()
    {
        if (GameObject?.Scene?.Physics is { } p) p.MarkDirty(GameObject);
    }

    private void Apply(Action<Body> set)
    {
        if (GameObject?.Scene?.Physics?.GetBody(GameObject) is { } b) set(b);
    }
}
