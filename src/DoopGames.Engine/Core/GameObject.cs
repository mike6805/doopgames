using System.Reflection;

namespace DoopGames;

/// <summary>
/// An object in a scene. On its own it only has a <see cref="Transform"/>; behaviour comes from the
/// <see cref="Component"/>s you attach to it.
/// </summary>
public sealed class GameObject
{
    private readonly List<Component> _components = new();
    private bool _active = true;
    private string _name;

    public GameObject(string name = "GameObject")
    {
        _name = name;
        Id = Guid.NewGuid();
        Transform = new Transform { GameObject = this };
        _components.Add(Transform);
    }

    /// <summary>Unique, stable id (saved with the scene). Used for references between objects.</summary>
    public Guid Id { get; internal set; }

    public string Name
    {
        get => _name;
        set => _name = string.IsNullOrWhiteSpace(value) ? "GameObject" : value;
    }

    /// <summary>A free-form label, e.g. "Player" or "Enemy". Use <see cref="Scene.FindWithTag"/> to look it up.</summary>
    public string Tag { get; set; } = "";

    public Transform Transform { get; }
    public Scene? Scene { get; internal set; }
    public IReadOnlyList<Component> Components => _components;
    public bool IsDestroyed { get; internal set; }

    /// <summary>This object's own active flag. Inactive objects (and their children) are not updated or drawn.</summary>
    public bool Active
    {
        get => _active;
        set => SetActive(value);
    }

    /// <summary>True when this object and all of its parents are active.</summary>
    public bool ActiveInHierarchy => _active && !IsDestroyed && (Transform.Parent?.GameObject.ActiveInHierarchy ?? true);

    public GameObject? Parent => Transform.Parent?.GameObject;
    public IEnumerable<GameObject> Children => Transform.Children.Select(c => c.GameObject);

    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        Scene?.OnActiveChanged(this);
    }

    // ---- components -------------------------------------------------------------------

    public T AddComponent<T>() where T : Component, new() => (T)AddComponent(typeof(T));

    public Component AddComponent(Type type)
    {
        if (!typeof(Component).IsAssignableFrom(type) || type.IsAbstract)
            throw new ArgumentException($"{type.Name} is not a concrete Component type.", nameof(type));
        if (type == typeof(Transform))
            throw new InvalidOperationException("Every GameObject already has a Transform.");
        if (type.GetCustomAttribute<DisallowMultipleAttribute>() != null && _components.Any(c => c.GetType() == type))
            throw new InvalidOperationException($"{type.Name} can only be added once per GameObject.");

        foreach (var req in type.GetCustomAttributes<RequireComponentAttribute>().SelectMany(r => r.Types))
            if (!_components.Any(c => req.IsInstanceOfType(c)))
                AddComponent(req);

        var component = (Component)(Activator.CreateInstance(type)
            ?? throw new InvalidOperationException($"Could not create {type.Name}."));
        AttachComponent(component);
        return component;
    }

    /// <summary>Attaches an already constructed component (used by the loader).</summary>
    internal void AttachComponent(Component component, int index = -1)
    {
        component.GameObject = this;
        if (index < 0 || index > _components.Count) _components.Add(component);
        else _components.Insert(index, component);
        Scene?.OnComponentAdded(component);
    }

    public T? GetComponent<T>() where T : class
    {
        foreach (var c in _components)
            if (c is T t && !c.IsDestroyed) return t;
        return null;
    }

    public Component? GetComponent(Type type) => _components.FirstOrDefault(c => type.IsInstanceOfType(c) && !c.IsDestroyed);

    public bool TryGetComponent<T>(out T? component) where T : class => (component = GetComponent<T>()) != null;

    public IEnumerable<T> GetComponents<T>() where T : class
    {
        foreach (var c in _components)
            if (c is T t && !c.IsDestroyed) yield return t;
    }

    public T? GetComponentInChildren<T>() where T : class
    {
        var own = GetComponent<T>();
        if (own != null) return own;
        foreach (var child in Children)
        {
            var found = child.GetComponentInChildren<T>();
            if (found != null) return found;
        }
        return null;
    }

    public IEnumerable<T> GetComponentsInChildren<T>() where T : class
    {
        foreach (var c in GetComponents<T>()) yield return c;
        foreach (var child in Children)
            foreach (var c in child.GetComponentsInChildren<T>()) yield return c;
    }

    public T? GetComponentInParent<T>() where T : class
    {
        for (var go = this; go != null; go = go.Parent)
        {
            var c = go.GetComponent<T>();
            if (c != null) return c;
        }
        return null;
    }

    /// <summary>Removes a component. While playing this happens at the end of the frame.</summary>
    public void RemoveComponent(Component component)
    {
        if (component is Transform) throw new InvalidOperationException("The Transform cannot be removed.");
        if (component.GameObject != this || component.IsDestroyed) return;
        if (Scene is { IsPlaying: true } scene) scene.QueueDestroy(component);
        else RemoveComponentImmediate(component);
    }

    /// <summary>Removes a component right away, without lifecycle delays. Prefer <see cref="RemoveComponent"/>.</summary>
    public void RemoveComponentImmediate(Component component)
    {
        if (component.IsDestroyed) return;
        Scene?.OnComponentRemoving(component);
        component.IsDestroyed = true;
        _components.Remove(component);
    }

    /// <summary>Moves a component up or down in the inspector order.</summary>
    public void MoveComponent(Component component, int newIndex)
    {
        int old = _components.IndexOf(component);
        if (old <= 0) return; // Transform stays first
        newIndex = Math.Clamp(newIndex, 1, _components.Count - 1);
        _components.RemoveAt(old);
        _components.Insert(newIndex, component);
    }

    /// <summary>Destroys the object and its children (at the end of the frame while playing).</summary>
    public void Destroy()
    {
        if (IsDestroyed) return;
        if (Scene is { } scene) scene.Destroy(this);
        else IsDestroyed = true;
    }

    public override string ToString() => Name;
}
