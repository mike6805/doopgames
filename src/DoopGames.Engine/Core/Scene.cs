using System.Reflection;
using DoopGames.Serialization;
using Microsoft.Xna.Framework;

namespace DoopGames;

/// <summary>Per-scene settings, saved with the scene.</summary>
public sealed class SceneSettings
{
    /// <summary>Gravity in pixels per second squared. +Y is down.</summary>
    public Vector2 Gravity { get; set; } = new(0, 980);
    /// <summary>How many pixels make one physics meter. 64 works well for most games.</summary>
    public float PixelsPerMeter { get; set; } = 64f;
    /// <summary>Colour behind everything when no camera sets one.</summary>
    public Color BackgroundColor { get; set; } = new(30, 30, 46);
}

/// <summary>What a running scene can ask of the program hosting it (the player or the editor's play mode).</summary>
public interface ISceneHost
{
    void LoadScene(string path);
    void Quit();
}

/// <summary>A level or screen: a collection of GameObjects plus the game loop that drives their components.</summary>
public sealed class Scene
{
    private readonly List<GameObject> _objects = new();
    private readonly List<GameObject> _roots = new();
    private readonly HashSet<GameObject> _destroyQueueSet = new();
    private readonly List<object> _destroyQueue = new();
    private readonly List<Component> _scratch = new();
    private double _fixedAccumulator; // double: frame times add up without drifting

    public Scene(string name = "Untitled") => Name = name;

    public string Name { get; set; }
    public SceneSettings Settings { get; set; } = new();

    /// <summary>All objects, in hierarchy order is not guaranteed; use <see cref="RootObjects"/> to walk the tree.</summary>
    public IReadOnlyList<GameObject> AllObjects => _objects;
    public IReadOnlyList<GameObject> RootObjects => _roots;

    public bool IsPlaying { get; private set; }
    public PhysicsWorld? Physics { get; private set; }
    public Assets.AssetManager? Assets { get; set; }
    public ISceneHost? Host { get; set; }

    /// <summary>True in the editor when not playing. Lets components skip work that only matters in game.</summary>
    public bool IsEditMode => !IsPlaying;

    // ---- building the scene -----------------------------------------------------------

    public GameObject CreateGameObject(string name = "GameObject", GameObject? parent = null)
    {
        var go = new GameObject(name);
        Add(go, parent);
        return go;
    }

    /// <summary>Adds a GameObject (and all of its children) to this scene.</summary>
    public void Add(GameObject go, GameObject? parent = null)
    {
        if (go.Scene == this) return;
        if (go.Scene != null) throw new InvalidOperationException($"{go.Name} already belongs to another scene.");
        AddRecursive(go);
        if (parent != null) go.Transform.SetParent(parent.Transform, keepWorldPosition: false);
        else if (go.Transform.Parent == null && !_roots.Contains(go)) _roots.Add(go);

        if (IsPlaying)
            foreach (var o in Flatten(go))
                foreach (var c in o.Components.ToArray()) RefreshEnabledState(c);
    }

    private void AddRecursive(GameObject go)
    {
        go.Scene = this;
        _objects.Add(go);
        foreach (var child in go.Children) AddRecursive(child);
    }

    public GameObject? Find(string name) => _objects.FirstOrDefault(o => o.Name == name && !o.IsDestroyed);
    public GameObject? FindById(Guid id) => _objects.FirstOrDefault(o => o.Id == id);
    public GameObject? FindWithTag(string tag) => _objects.FirstOrDefault(o => o.Tag == tag && !o.IsDestroyed);
    public IEnumerable<GameObject> FindAllWithTag(string tag) => _objects.Where(o => o.Tag == tag && !o.IsDestroyed);

    public T? FindObjectOfType<T>() where T : class
    {
        foreach (var go in _objects)
        {
            if (!go.ActiveInHierarchy) continue;
            var c = go.GetComponent<T>();
            if (c != null) return c;
        }
        return null;
    }

    public IEnumerable<T> FindObjectsOfType<T>() where T : class
    {
        foreach (var go in _objects.ToArray())
            foreach (var c in go.GetComponents<T>())
                yield return c;
    }

    /// <summary>Walks the hierarchy depth-first, parents before children, in the order shown in the editor.</summary>
    public IEnumerable<GameObject> HierarchyOrder()
    {
        foreach (var root in _roots.ToArray())
            foreach (var o in Flatten(root))
                yield return o;
    }

    /// <summary>An object followed by all of its descendants, depth-first.</summary>
    public static IEnumerable<GameObject> HierarchyOrderOf(GameObject root) => Flatten(root);

    internal static IEnumerable<GameObject> Flatten(GameObject go)
    {
        yield return go;
        foreach (var child in go.Transform.Children.ToArray())
            foreach (var o in Flatten(child.GameObject))
                yield return o;
    }

    public int RootIndexOf(GameObject go) => _roots.IndexOf(go);

    /// <summary>Moves a root object to a new position in the hierarchy list.</summary>
    public void SetRootIndex(GameObject go, int index)
    {
        if (go.Parent != null) return;
        int cur = _roots.IndexOf(go);
        if (cur < 0) return;
        _roots.RemoveAt(cur);
        if (cur < index) index--;
        _roots.Insert(Math.Clamp(index, 0, _roots.Count), go);
    }

    /// <summary>Copies a GameObject and its children. Inside the copy, references between copied objects point at the copies.</summary>
    public GameObject Instantiate(GameObject original, Vector2? position = null, GameObject? parent = null)
    {
        var json = SceneSerializer.SerializeObjects(new[] { original });
        var copy = SceneSerializer.DeserializeObjects(json, this, newIds: true, parent ?? original.Parent).First();
        if (position.HasValue) copy.Transform.Position = position.Value;
        return copy;
    }

    /// <summary>Spawns a prefab file into the scene.</summary>
    public GameObject InstantiatePrefab(string prefabPath, Vector2? position = null, GameObject? parent = null)
    {
        var text = (Assets ?? throw new InvalidOperationException("The scene has no asset manager."))
            .ReadText(prefabPath) ?? throw new FileNotFoundException("Prefab not found", prefabPath);
        var copy = SceneSerializer.DeserializeObjects(text, this, newIds: true, parent).First();
        if (position.HasValue) copy.Transform.Position = position.Value;
        return copy;
    }

    /// <summary>Asks the host to switch to another scene at the end of the frame.</summary>
    public void LoadScene(string path)
    {
        if (Host == null) Log.Warn($"LoadScene(\"{path}\") ignored: no host.");
        else Host.LoadScene(path);
    }

    // ---- destroying -------------------------------------------------------------------

    public void Destroy(GameObject go)
    {
        if (go.Scene != this || go.IsDestroyed) return;
        if (IsPlaying)
        {
            if (_destroyQueueSet.Add(go)) _destroyQueue.Add(go);
        }
        else DestroyImmediate(go);
    }

    internal void QueueDestroy(Component c)
    {
        if (!_destroyQueue.Contains(c)) _destroyQueue.Add(c);
    }

    /// <summary>Removes an object right away, without waiting for the end of the frame.</summary>
    public void DestroyImmediate(GameObject go)
    {
        if (go.IsDestroyed) return;
        foreach (var child in go.Children.ToArray()) DestroyImmediate(child);

        foreach (var c in go.Components.Reverse().ToArray())
        {
            if (IsPlaying)
            {
                if (c.EnabledCalled) { c.EnabledCalled = false; SafeCall(c, static x => x.OnDisable(), "OnDisable"); }
                if (c.Awoken) SafeCall(c, static x => x.OnDestroy(), "OnDestroy");
            }
            c.IsDestroyed = true;
        }
        go.IsDestroyed = true;
        var parent = go.Parent;
        go.Transform.DetachForDestroy();
        _roots.Remove(go);
        _objects.Remove(go);
        _destroyQueueSet.Remove(go);
        go.Scene = null;
    }

    /// <summary>Removes every object.</summary>
    public void Clear()
    {
        foreach (var root in _roots.ToArray()) DestroyImmediate(root);
    }

    private void ProcessDestroyQueue()
    {
        // Destroying can queue more destroys (OnDestroy may destroy others), so loop until empty.
        int guard = 0;
        while (_destroyQueue.Count > 0 && guard++ < 16)
        {
            var items = _destroyQueue.ToArray();
            _destroyQueue.Clear();
            _destroyQueueSet.Clear();
            foreach (var item in items)
            {
                switch (item)
                {
                    case GameObject go: DestroyImmediate(go); break;
                    case Component c when !c.IsDestroyed && c.GameObject.Scene == this:
                        if (c.EnabledCalled) { c.EnabledCalled = false; SafeCall(c, static x => x.OnDisable(), "OnDisable"); }
                        if (c.Awoken) SafeCall(c, static x => x.OnDestroy(), "OnDestroy");
                        c.GameObject.RemoveComponentImmediate(c);
                        break;
                }
            }
        }
    }

    // ---- notifications from GameObject / Transform -------------------------------------

    internal void OnHierarchyChanged(GameObject go, GameObject? oldParent)
    {
        if (go.Parent == null) { if (!_roots.Contains(go)) _roots.Add(go); }
        else _roots.Remove(go);
        if (IsPlaying)
            foreach (var o in Flatten(go))
                foreach (var c in o.Components.ToArray()) RefreshEnabledState(c);
    }

    internal void OnActiveChanged(GameObject go)
    {
        if (!IsPlaying) return;
        foreach (var o in Flatten(go))
            foreach (var c in o.Components.ToArray()) RefreshEnabledState(c);
    }

    internal void OnComponentAdded(Component c)
    {
        if (IsPlaying) RefreshEnabledState(c);
    }

    internal void OnComponentRemoving(Component c)
    {
        if (!IsPlaying) return;
        if (c.EnabledCalled) { c.EnabledCalled = false; SafeCall(c, static x => x.OnDisable(), "OnDisable"); }
        if (c.Awoken && !c.IsDestroyed) SafeCall(c, static x => x.OnDestroy(), "OnDestroy");
    }

    /// <summary>Calls Awake / OnEnable / OnDisable so a component's state matches its Enabled and Active flags.</summary>
    internal void RefreshEnabledState(Component c)
    {
        if (!IsPlaying || c.IsDestroyed) return;
        if (!c.Awoken && c.GameObject.ActiveInHierarchy)
        {
            c.Awoken = true;
            SafeCall(c, static x => x.Awake(), "Awake");
        }
        bool shouldBeEnabled = c.IsActiveAndEnabled;
        if (shouldBeEnabled && !c.EnabledCalled)
        {
            c.EnabledCalled = true;
            SafeCall(c, static x => x.OnEnable(), "OnEnable");
        }
        else if (!shouldBeEnabled && c.EnabledCalled)
        {
            c.EnabledCalled = false;
            SafeCall(c, static x => x.OnDisable(), "OnDisable");
        }
    }

    private void UpdateFixed(float realSeconds)
    {
        Time.UnscaledDeltaTime = realSeconds;
        float step = Time.FixedDeltaTime;
        int steps;
        // A frame that took about one step runs exactly one step. Timer noise on a 60 Hz display then never causes a
        // skipped or doubled step (the stutter a plain accumulator shows).
        if (Time.TimeScale == 1f && MathF.Abs(realSeconds - step) < step * 0.1f && _fixedAccumulator < step * 0.5f)
        {
            steps = 1;
            _fixedAccumulator = 0;
        }
        else
        {
            _fixedAccumulator += realSeconds * (double)Math.Max(0, Time.TimeScale);
            // A hair of tolerance: 144 frames of 1/144 s add up to a whisker under one second in floating point,
            // and should still be 60 steps.
            steps = (int)((_fixedAccumulator + step * 1e-4) / step);
            if (steps > MaxStepsPerFrame)
            {
                steps = MaxStepsPerFrame;
                _fixedAccumulator = step * MaxStepsPerFrame; // drop the backlog instead of running ever further behind
            }
            _fixedAccumulator = Math.Max(0, _fixedAccumulator - steps * (double)step);
        }
        for (int i = 0; i < steps; i++) Step(step);
        Time.InterpolationAlpha = (float)Math.Clamp(_fixedAccumulator / step, 0, 1);
    }

    /// <summary>One fixed step of all game logic.</summary>
    private void Step(float step)
    {
        foreach (var go in _objects) go.Transform.SavePreviousPose();
        Time.DeltaTime = step;
        Time.TotalTime += step;
        Time.FrameCount++;
        CallStart();
        ForEachActive(static c => c.FixedUpdate(), "FixedUpdate");
        Physics!.Step(step);
        ForEachActive(static c => c.Update(), "Update");
        ForEachActive(static c => c.LateUpdate(), "LateUpdate");
        ProcessDestroyQueue();
        Input.EndStep();
    }

    /// <summary>
    /// With a fixed timestep: shows the scene between its last two steps for drawing. Call <see cref="EndBlendedDraw"/>
    /// right after drawing to put the exact state back (the runtime does both).
    /// </summary>
    public void BeginBlendedDraw()
    {
        if (!FixedTimestep || !IsPlaying) return;
        float alpha = Time.InterpolationAlpha;
        if (alpha >= 1f) return;
        // Parents first, so children blend on top of their parent's blended pose.
        foreach (var go in HierarchyOrder()) go.Transform.BeginBlend(alpha);
    }

    public void EndBlendedDraw()
    {
        if (!FixedTimestep || !IsPlaying) return;
        foreach (var go in _objects) go.Transform.EndBlend();
    }

    // ---- snapshots ----------------------------------------------------------------------

    /// <summary>Saves the complete state of the playing scene. See <see cref="SceneSnapshot"/>.</summary>
    public SceneSnapshot CaptureSnapshot()
    {
        var s = new SceneSnapshot
        {
            Frame = DoopGames.Time.FrameCount,
            Time = DoopGames.Time.TotalTime,
            TimeScale = DoopGames.Time.TimeScale,
            FixedAccumulator = _fixedAccumulator,
        };
        s.Objects.AddRange(_objects);
        s.Roots.AddRange(_roots);
        foreach (var go in _objects)
        {
            s.States.Add(StateCopier.Capture(go));
            s.States.Add(StateCopier.Capture(go.Transform));
            foreach (var c in go.Components)
                if (c is not Transform) s.States.Add(StateCopier.Capture(c));
        }
        Physics?.CaptureBodies(s.Bodies);
        return s;
    }

    /// <summary>
    /// Puts the scene back exactly as it was when <paramref name="snapshot"/> was taken. No lifecycle methods run:
    /// objects simply are as they were.
    /// </summary>
    public void RestoreSnapshot(SceneSnapshot snapshot)
    {
        _objects.Clear();
        _objects.AddRange(snapshot.Objects);
        _roots.Clear();
        _roots.AddRange(snapshot.Roots);
        _destroyQueue.Clear();
        _destroyQueueSet.Clear();
        foreach (var state in snapshot.States) StateCopier.Restore(state);
        _fixedAccumulator = snapshot.FixedAccumulator;
        DoopGames.Time.FrameCount = snapshot.Frame;
        DoopGames.Time.TotalTime = snapshot.Time;
        DoopGames.Time.TimeScale = snapshot.TimeScale;
        Physics?.RestoreBodies(snapshot.Bodies);
    }

    // ---- game loop --------------------------------------------------------------------

    /// <summary>Starts the game: creates the physics world and calls Awake/OnEnable on everything.</summary>
    public void Play()
    {
        if (IsPlaying) return;
        IsPlaying = true;
        _fixedAccumulator = 0;
        Time.Reset();
        Physics = new PhysicsWorld(this);
        foreach (var go in HierarchyOrder().ToArray())
            foreach (var c in go.Components.ToArray())
                if (!c.Awoken && go.ActiveInHierarchy) { c.Awoken = true; SafeCall(c, static x => x.Awake(), "Awake"); }
        foreach (var go in HierarchyOrder().ToArray())
            foreach (var c in go.Components.ToArray())
                RefreshEnabledState(c);
    }

    /// <summary>Stops the game and tears everything down (calls OnDisable/OnDestroy).</summary>
    public void Stop()
    {
        if (!IsPlaying) return;
        foreach (var go in HierarchyOrder().ToArray())
            foreach (var c in go.Components.ToArray())
            {
                if (c.EnabledCalled) { c.EnabledCalled = false; SafeCall(c, static x => x.OnDisable(), "OnDisable"); }
                if (c.Awoken) SafeCall(c, static x => x.OnDestroy(), "OnDestroy");
                c.Awoken = c.Started = false;
            }
        Physics?.Dispose();
        Physics = null;
        IsPlaying = false;
    }

    /// <summary>
    /// Run all game logic in fixed steps of <see cref="Time.FixedDeltaTime"/> (default 1/60 s): Update and LateUpdate
    /// too, not just FixedUpdate and physics. The game then behaves exactly the same at any frame rate (fighting games,
    /// platformers, replays), Time.DeltaTime is always the step, and drawing blends between the last two steps so motion
    /// stays smooth on 120/144 Hz screens. Time.TimeScale still gives slow motion. Off: one Update per frame with the
    /// frame's real time.
    /// </summary>
    public bool FixedTimestep { get; set; }

    /// <summary>The most steps one frame may run, so a long stall can't snowball.</summary>
    public const int MaxStepsPerFrame = 5;

    /// <summary>Advances the game by <paramref name="deltaSeconds"/> (unscaled, real time).</summary>
    public void Update(float deltaSeconds)
    {
        if (!IsPlaying) return;
        if (FixedTimestep)
        {
            UpdateFixed(deltaSeconds);
            return;
        }
        Time.UnscaledDeltaTime = deltaSeconds;
        Time.DeltaTime = deltaSeconds * Time.TimeScale;
        Time.TotalTime += Time.DeltaTime;
        Time.FrameCount++;

        CallStart();

        // Fixed steps: FixedUpdate then physics. Capped so a long frame can't spiral.
        _fixedAccumulator += Time.DeltaTime;
        int steps = 0;
        while (_fixedAccumulator >= Time.FixedDeltaTime && steps < 5)
        {
            ForEachActive(static c => c.FixedUpdate(), "FixedUpdate");
            Physics!.Step(Time.FixedDeltaTime);
            _fixedAccumulator -= Time.FixedDeltaTime;
            steps++;
        }
        if (steps == 5) _fixedAccumulator = 0;

        ForEachActive(static c => c.Update(), "Update");
        ForEachActive(static c => c.LateUpdate(), "LateUpdate");
        ProcessDestroyQueue();
    }

    /// <summary>Runs Update on [ExecuteInEditMode] components while editing.</summary>
    public void EditorUpdate(float deltaSeconds)
    {
        if (IsPlaying) return;
        Time.DeltaTime = Time.UnscaledDeltaTime = deltaSeconds;
        foreach (var go in HierarchyOrder().ToArray())
        {
            if (!go.ActiveInHierarchy) continue;
            foreach (var c in go.Components.ToArray())
                if (c.Enabled && c.GetType().IsDefined(typeof(ExecuteInEditModeAttribute), true))
                    SafeCall(c, static x => x.Update(), "Update");
        }
    }

    private void CallStart()
    {
        CollectActive();
        foreach (var c in _scratch)
        {
            if (c.Started || !c.IsActiveAndEnabled) continue;
            c.Started = true;
            SafeCall(c, static x => x.Start(), "Start");
        }
    }

    private void ForEachActive(Action<Component> action, string name)
    {
        CollectActive();
        foreach (var c in _scratch)
        {
            if (!c.IsActiveAndEnabled) continue;
            if (!c.Started) { c.Started = true; SafeCall(c, static x => x.Start(), "Start"); }
            SafeCall(c, action, name);
        }
    }

    private void CollectActive()
    {
        _scratch.Clear();
        foreach (var go in _objects)
        {
            if (!go.ActiveInHierarchy) continue;
            foreach (var c in go.Components)
                if (c.Enabled) _scratch.Add(c);
        }
    }

    internal static void SafeCall(Component c, Action<Component> action, string method)
    {
        try { action(c); }
        catch (Exception ex) { Log.Exception(ex, $"{c.GetType().Name}.{method} on '{c.GameObject?.Name}'"); }
    }

    public override string ToString() => $"Scene '{Name}' ({_objects.Count} objects)";
}
