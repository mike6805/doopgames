using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace DoopGames.Behaviours;

// Ready-made components so you can build a game without writing code.
// They're also short, readable examples of how to write your own.

/// <summary>Side-on movement: run left/right and jump. Needs a Rigidbody2D and a collider.</summary>
[AddComponentMenu("Behaviours/Platformer Controller")]
[RequireComponent(typeof(Rigidbody2D))]
public sealed class PlatformerController : Component
{
    [Tooltip("Running speed in pixels per second.")]
    public float MoveSpeed = 320f;

    [Tooltip("Upward speed when jumping, in pixels per second.")]
    public float JumpSpeed = 620f;

    [Range(0, 1), Tooltip("How much you can steer while in the air.")]
    public float AirControl = 0.8f;

    [Tooltip("How many jumps before you must land. 2 = double jump.")]
    public int MaxJumps = 1;

    [Tooltip("Flip the sprite to face the direction of travel.")]
    public bool FlipSprite = true;

    [DontSerialize] public bool IsGrounded { get; private set; }

    private Rigidbody2D? _body;
    private int _jumpsLeft;
    private bool _jumpQueued;

    public override void Awake()
    {
        _body = GetComponent<Rigidbody2D>();
        if (_body != null) _body.FixedRotation = true;
    }

    public override void Update()
    {
        if (Input.GetButtonDown("Jump")) _jumpQueued = true;

        // Feed an Animator, if there is one, with the standard parameter names.
        if (_body != null && GetComponent<Animator>() is { } anim)
        {
            AnimatorFeed.Float(anim, "Speed", MathF.Abs(_body.Velocity.X));
            AnimatorFeed.Float(anim, "VelocityY", _body.Velocity.Y);
            AnimatorFeed.Bool(anim, "Grounded", IsGrounded);
        }
    }

    public override void FixedUpdate()
    {
        if (_body == null) return;
        IsGrounded = CheckGrounded();
        if (IsGrounded && _body.Velocity.Y >= -1f) _jumpsLeft = MaxJumps;

        var v = _body.Velocity;
        float target = Input.GetAxis("Horizontal") * MoveSpeed;
        float control = IsGrounded ? 1f : AirControl;
        v.X = MathHelper.Lerp(v.X, target, control);

        if (_jumpQueued && _jumpsLeft > 0)
        {
            v.Y = -JumpSpeed;
            _jumpsLeft--;
            IsGrounded = false;
            if (GetComponent<Animator>() is { } anim && anim.HasParameter("Jump")) anim.SetTrigger("Jump");
        }
        _jumpQueued = false;
        _body.Velocity = v;

        if (FlipSprite && MathF.Abs(target) > 0.01f && GetComponent<SpriteRenderer>() is { } sprite)
            sprite.FlipX = target < 0;
    }

    private bool CheckGrounded()
    {
        var col = GetComponent<Collider2D>();
        if (col == null || Scene?.Physics == null) return false;
        var b = col.GetBounds();
        float y = b.Max.Y;
        // Three short rays down from the bottom edge: left, middle, right.
        for (int i = 0; i < 3; i++)
        {
            float x = MathHelper.Lerp(b.Min.X + 2, b.Max.X - 2, i / 2f);
            if (Physics.Raycast(new Vector2(x, y - 2), new Vector2(x, y + 4), out _, ignore: GameObject))
                return true;
        }
        return false;
    }
}

/// <summary>Top-down movement in 8 directions (WASD / arrows / left stick).</summary>
[AddComponentMenu("Behaviours/Top-Down Controller")]
public sealed class TopDownController : Component
{
    public float Speed = 250f;
    [Tooltip("Turn to face the direction of movement.")]
    public bool RotateToDirection;

    public override void Update()
    {
        var move = Input.GetMovement() * Speed;
        if (GetComponent<Rigidbody2D>() is { } rb && Scene?.Physics != null) rb.Velocity = move;
        else Transform.Translate(move * Time.DeltaTime);
        if (RotateToDirection && move.LengthSquared() > 1)
            Transform.RotationRadians = MathF.Atan2(move.Y, move.X);
        if (GetComponent<Animator>() is { } anim)
        {
            AnimatorFeed.Float(anim, "Speed", move.Length());
            AnimatorFeed.Float(anim, "MoveX", move.X / MathF.Max(1, Speed));
            AnimatorFeed.Float(anim, "MoveY", move.Y / MathF.Max(1, Speed));
        }
    }
}

/// <summary>Smoothly follows a target. Put it on the camera.</summary>
[AddComponentMenu("Behaviours/Camera Follow")]
public sealed class CameraFollow : Component
{
    public GameObject? Target;
    public Vector2 Offset;
    [Range(0, 30), Tooltip("0 = snap instantly; higher = tighter follow.")]
    public float Smoothing = 8f;

    [Header("Limits"), Tooltip("Clamp the camera inside the rectangle below.")]
    public bool UseLimits;
    public Vector2 MinPosition = new(-10000, -10000);
    public Vector2 MaxPosition = new(10000, 10000);

    public override void LateUpdate()
    {
        if (Target == null || Target.IsDestroyed) return;
        var goal = Target.Transform.Position + Offset;
        var pos = Smoothing <= 0 ? goal : MathUtil.Damp(Transform.Position, goal, Smoothing, Time.DeltaTime);
        if (UseLimits) pos = Vector2.Clamp(pos, MinPosition, MaxPosition);
        Transform.Position = pos;
    }
}

/// <summary>Spins the object.</summary>
[AddComponentMenu("Behaviours/Rotator")]
[ExecuteInEditMode]
public sealed class Rotator : Component
{
    public float DegreesPerSecond = 90f;
    [Tooltip("Also spin in the editor, not just while playing.")]
    public bool PreviewInEditor;

    public override void Update()
    {
        if (Scene is { IsEditMode: true } && !PreviewInEditor) return;
        Transform.Rotate(DegreesPerSecond * Time.DeltaTime);
    }
}

/// <summary>Moves back and forth between its start position and an offset. Moving platforms, patrolling enemies.</summary>
[AddComponentMenu("Behaviours/Ping-Pong Mover")]
public sealed class PingPongMover : Component
{
    public Vector2 Travel = new(200, 0);
    [Tooltip("Seconds for one full trip there and back.")]
    public float Period = 4f;

    private Vector2 _start;

    public override void Start() => _start = Transform.Position;

    public override void FixedUpdate()
    {
        float t = (1 - MathF.Cos(Time.TotalTime / MathF.Max(0.01f, Period) * MathF.Tau)) / 2;
        var target = _start + Travel * t;
        if (GetComponent<Rigidbody2D>() is { BodyType: RigidbodyType.Kinematic } rb)
            rb.Velocity = (target - Transform.Position) / Time.FixedDeltaTime;
        else
            Transform.Position = target;
    }

    public override void OnDrawGizmos(Gizmos g)
    {
        var from = Scene is { IsPlaying: true } ? _start : Transform.Position;
        g.Arrow(from, from + Travel, new Color(120, 180, 255));
    }
}

/// <summary>Destroys the object after a delay. Good for bullets and effects.</summary>
[AddComponentMenu("Behaviours/Destroy After")]
public sealed class DestroyAfter : Component
{
    public float Seconds = 2f;
    private float _t;

    public override void Update()
    {
        _t += Time.DeltaTime;
        if (_t >= Seconds) GameObject.Destroy();
    }
}

/// <summary>Loads another scene when something enters this trigger (or when a key is pressed).</summary>
[AddComponentMenu("Behaviours/Scene Loader")]
public sealed class SceneLoader : Component
{
    [AssetPath(AssetKind.Scene)] public string TargetScene = "";
    [Tooltip("Only objects with this tag trigger the load. Empty = anything.")]
    public string RequiredTag = "Player";
    [Tooltip("Also load when this key is pressed. None = disabled.")]
    public Keys Key = Keys.None;

    public override void Update()
    {
        if (Key != Keys.None && Input.WasPressed(Key)) Load();
    }

    public override void OnTriggerEnter(Collider2D other)
    {
        if (string.IsNullOrEmpty(RequiredTag) || other.GameObject.Tag == RequiredTag) Load();
    }

    private void Load()
    {
        if (!string.IsNullOrEmpty(TargetScene)) Scene?.LoadScene(TargetScene);
    }
}

/// <summary>Sets Animator parameters only when the controller has them, so behaviours work with any controller.</summary>
internal static class AnimatorFeed
{
    public static void Float(Animator anim, string name, float value)
    {
        if (anim.HasParameter(name)) anim.SetFloat(name, value);
    }

    public static void Bool(Animator anim, string name, bool value)
    {
        if (anim.HasParameter(name)) anim.SetBool(name, value);
    }
}
