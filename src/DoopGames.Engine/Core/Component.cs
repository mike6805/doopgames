using Microsoft.Xna.Framework;

namespace DoopGames;

/// <summary>
/// Base class for everything you attach to a <see cref="GameObject"/>.
/// Override the lifecycle methods you need; the scene calls them during the game loop:
/// Awake → OnEnable → Start → (FixedUpdate → Update → LateUpdate)* → OnDisable → OnDestroy.
/// </summary>
public abstract class Component
{
    private bool _enabled = true;

    /// <summary>The GameObject this component is attached to.</summary>
    [DontSerialize] public GameObject GameObject { get; internal set; } = null!;
    public Transform Transform => GameObject.Transform;
    public Scene? Scene => GameObject.Scene;
    public string Name => GameObject.Name;

    internal bool Awoken;
    internal bool Started;
    internal bool EnabledCalled;
    internal bool IsDestroyed;

    /// <summary>Disabled components are not updated or drawn.</summary>
    [DontSerialize]
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            GameObject?.Scene?.RefreshEnabledState(this);
        }
    }

    public bool IsActiveAndEnabled => _enabled && !IsDestroyed && GameObject != null && GameObject.ActiveInHierarchy;

    // ---- lifecycle (override any of these) --------------------------------------------

    /// <summary>Called once, when the scene starts playing or when the component is added during play.</summary>
    public virtual void Awake() { }
    /// <summary>Called whenever the component becomes active and enabled.</summary>
    public virtual void OnEnable() { }
    /// <summary>Called once, right before the component's first Update.</summary>
    public virtual void Start() { }
    /// <summary>Called every frame. Use <see cref="Time.DeltaTime"/>.</summary>
    public virtual void Update() { }
    /// <summary>Called at a fixed rate (<see cref="Time.FixedDeltaTime"/>) right before each physics step.</summary>
    public virtual void FixedUpdate() { }
    /// <summary>Called every frame after all Updates. Good for cameras.</summary>
    public virtual void LateUpdate() { }
    /// <summary>Called whenever the component becomes disabled or inactive.</summary>
    public virtual void OnDisable() { }
    /// <summary>Called when the component or its GameObject is destroyed.</summary>
    public virtual void OnDestroy() { }

    /// <summary>Called by the editor after a value is changed in the inspector, and after loading.</summary>
    public virtual void OnValidate() { }

    // ---- physics callbacks ------------------------------------------------------------

    public virtual void OnCollisionEnter(Collision collision) { }
    public virtual void OnCollisionExit(Collision collision) { }
    public virtual void OnTriggerEnter(Collider2D other) { }
    public virtual void OnTriggerExit(Collider2D other) { }

    /// <summary>Draw debug shapes in the Scene view (and in the game when gizmos are on).</summary>
    public virtual void OnDrawGizmos(Gizmos gizmos) { }

    // ---- helpers ----------------------------------------------------------------------

    public T? GetComponent<T>() where T : class => GameObject.GetComponent<T>();
    public bool TryGetComponent<T>(out T component) where T : class => GameObject.TryGetComponent(out component!);
    public T AddComponent<T>() where T : Component, new() => GameObject.AddComponent<T>();
    public T? GetComponentInChildren<T>() where T : class => GameObject.GetComponentInChildren<T>();
    public T? GetComponentInParent<T>() where T : class => GameObject.GetComponentInParent<T>();

    /// <summary>The scene's physics world. Only available while playing.</summary>
    protected PhysicsWorld Physics => Scene?.Physics ?? throw new InvalidOperationException("Not in a scene.");

    /// <summary>Finds a GameObject in the scene by name.</summary>
    public GameObject? Find(string name) => Scene?.Find(name);

    /// <summary>Clones a GameObject (with children) into the scene.</summary>
    public GameObject Instantiate(GameObject original, Vector2? position = null) =>
        (Scene ?? throw new InvalidOperationException("Not in a scene.")).Instantiate(original, position);

    /// <summary>Spawns a prefab asset (e.g. "Assets/Prefabs/Bullet.prefab") into the scene.</summary>
    public GameObject Instantiate(string prefabPath, Vector2? position = null) =>
        (Scene ?? throw new InvalidOperationException("Not in a scene.")).InstantiatePrefab(prefabPath, position);

    /// <summary>Destroys a GameObject at the end of the frame.</summary>
    public static void Destroy(GameObject gameObject) => gameObject.Destroy();
    /// <summary>Removes a component at the end of the frame.</summary>
    public static void Destroy(Component component) => component.GameObject.RemoveComponent(component);

    public override string ToString() => $"{GetType().Name} ({GameObject?.Name})";
}
