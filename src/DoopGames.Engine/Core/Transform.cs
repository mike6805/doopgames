using Microsoft.Xna.Framework;

namespace DoopGames;

/// <summary>Position, rotation and scale. Every GameObject has exactly one, and it forms the parent/child hierarchy.</summary>
[DisallowMultiple]
public sealed class Transform : Component
{
    private Vector2 _localPosition;
    private float _localRotation; // radians
    private Vector2 _localScale = Vector2.One;
    private Transform? _parent;
    private readonly List<Transform> _children = new();
    private Matrix _worldMatrix = Matrix.Identity;
    private bool _dirty = true;

    /// <summary>Raised when this transform (or a parent) moves. Used to keep physics in sync.</summary>
    internal int Version { get; private set; }

    public Vector2 LocalPosition
    {
        get => _localPosition;
        set { if (_localPosition != value) { _localPosition = value; MarkDirty(); } }
    }

    /// <summary>Rotation relative to the parent, in degrees (clockwise, since +Y is down).</summary>
    public float LocalRotation
    {
        get => _localRotation * MathUtil.Rad2Deg;
        set => LocalRotationRadians = value * MathUtil.Deg2Rad;
    }

    [DontSerialize]
    public float LocalRotationRadians
    {
        get => _localRotation;
        set { if (_localRotation != value) { _localRotation = value; MarkDirty(); } }
    }

    public Vector2 LocalScale
    {
        get => _localScale;
        set { if (_localScale != value) { _localScale = value; MarkDirty(); } }
    }

    [DontSerialize]
    public Transform? Parent => _parent;
    public IReadOnlyList<Transform> Children => _children;
    public int ChildCount => _children.Count;

    // ---- world space ------------------------------------------------------------------

    public Matrix WorldMatrix
    {
        get
        {
            if (_dirty)
            {
                var local = Matrix.CreateScale(_localScale.X, _localScale.Y, 1f)
                          * Matrix.CreateRotationZ(_localRotation)
                          * Matrix.CreateTranslation(_localPosition.X, _localPosition.Y, 0f);
                _worldMatrix = _parent != null ? local * _parent.WorldMatrix : local;
                _dirty = false;
            }
            return _worldMatrix;
        }
    }

    /// <summary>Position in world space (pixels).</summary>
    [DontSerialize]
    public Vector2 Position
    {
        get { var m = WorldMatrix; return new Vector2(m.M41, m.M42); }
        set => LocalPosition = _parent == null ? value : Vector2.Transform(value, Matrix.Invert(_parent.WorldMatrix));
    }

    /// <summary>Rotation in world space, in degrees.</summary>
    [DontSerialize]
    public float Rotation
    {
        get => RotationRadians * MathUtil.Rad2Deg;
        set => RotationRadians = value * MathUtil.Deg2Rad;
    }

    [DontSerialize]
    public float RotationRadians
    {
        get => _parent == null ? _localRotation : _parent.RotationRadians + _localRotation;
        set => LocalRotationRadians = _parent == null ? value : value - _parent.RotationRadians;
    }

    /// <summary>Approximate world scale (exact unless a parent is rotated and non-uniformly scaled).</summary>
    [DontSerialize]
    public Vector2 Scale
    {
        get => _parent == null ? _localScale : _parent.Scale * _localScale;
        set
        {
            var ps = _parent?.Scale ?? Vector2.One;
            LocalScale = new Vector2(ps.X == 0 ? 0 : value.X / ps.X, ps.Y == 0 ? 0 : value.Y / ps.Y);
        }
    }

    public Vector2 Right => MathUtil.Rotate(Vector2.UnitX, RotationRadians);
    public Vector2 Up => MathUtil.Rotate(-Vector2.UnitY, RotationRadians);

    public Vector2 TransformPoint(Vector2 local) => Vector2.Transform(local, WorldMatrix);
    public Vector2 InverseTransformPoint(Vector2 world) => Vector2.Transform(world, Matrix.Invert(WorldMatrix));

    public void Translate(Vector2 delta) => Position += delta;
    public void Rotate(float degrees) => LocalRotation += degrees;

    // ---- hierarchy --------------------------------------------------------------------

    /// <summary>Re-parents this transform. With <paramref name="keepWorldPosition"/> it stays where it is on screen.</summary>
    public void SetParent(Transform? parent, bool keepWorldPosition = true, int index = -1)
    {
        if (parent == this) throw new InvalidOperationException("A transform cannot be its own parent.");
        if (parent != null && parent.IsChildOf(this)) throw new InvalidOperationException("Cannot parent a transform to one of its own children.");
        if (parent != null && parent.GameObject.Scene != GameObject.Scene) throw new InvalidOperationException("Parent must be in the same scene.");

        var worldPos = Position;
        var worldRot = RotationRadians;
        var worldScale = Scale;
        var oldParent = _parent;

        if (oldParent != parent)
        {
            oldParent?._children.Remove(this);
            _parent = parent;
            if (parent != null)
            {
                if (index < 0 || index > parent._children.Count) parent._children.Add(this);
                else parent._children.Insert(index, this);
            }
        }
        else if (parent != null && index >= 0)
        {
            int cur = parent._children.IndexOf(this);
            parent._children.RemoveAt(cur);
            if (cur < index) index--;
            parent._children.Insert(Math.Clamp(index, 0, parent._children.Count), this);
        }

        MarkDirty();
        if (keepWorldPosition)
        {
            Position = worldPos;
            RotationRadians = worldRot;
            Scale = worldScale;
        }
        GameObject.Scene?.OnHierarchyChanged(GameObject, oldParent?.GameObject);
    }

    public bool IsChildOf(Transform other)
    {
        for (var p = _parent; p != null; p = p._parent)
            if (p == other) return true;
        return false;
    }

    public int GetSiblingIndex() => _parent?._children.IndexOf(this) ?? GameObject.Scene?.RootIndexOf(GameObject) ?? 0;

    public Transform? FindChild(string name)
    {
        foreach (var c in _children)
            if (c.GameObject.Name == name) return c;
        return null;
    }

    internal void DetachForDestroy()
    {
        _parent?._children.Remove(this);
        _parent = null;
    }

    private void MarkDirty()
    {
        _dirty = true;
        Version++;
        foreach (var c in _children) c.MarkDirty();
    }
}
