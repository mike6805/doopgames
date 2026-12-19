using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace DoopGames;

/// <summary>
/// Plays an <see cref="AnimatorController"/> (.animator file) on the Sprite Renderer: shows the current state's
/// frames and moves between states when transition conditions pass. Set parameters from scripts with
/// <see cref="SetFloat"/>, <see cref="SetBool"/>, <see cref="SetInt"/> and <see cref="SetTrigger"/>.
/// The Platformer and Top-Down controllers fill in "Speed", "Grounded", "VelocityY", "Jump", "MoveX" and "MoveY"
/// automatically when the controller has parameters with those names.
/// </summary>
[AddComponentMenu("Rendering/Animator")]
[RequireComponent(typeof(SpriteRenderer))]
[ExecuteInEditMode]
public sealed class Animator : Component
{
    private readonly Dictionary<string, float> _values = new();
    private readonly HashSet<string> _warned = new();
    private AnimatorController? _controller;
    private AnimatorState? _state;
    private int _lastStep = -1;

    [AssetPath(AssetKind.Animator), Tooltip("The .animator file to play. Double-click it in Assets to edit it.")]
    public string Controller { get; set; } = "";

    [Range(0, 4), Tooltip("Playback speed. 1 = normal, 0 = frozen.")]
    public float Speed { get; set; } = 1f;

    [Tooltip("Play the starting state in the Scene view while editing.")]
    public bool PreviewInEditor { get; set; } = true;

    /// <summary>The name of the state playing now.</summary>
    public string CurrentState => _state?.Name ?? "";

    /// <summary>Seconds since the current state started.</summary>
    public float StateTime { get; private set; }

    /// <summary>How far through the current state's animation we are: 0 at the start, 1 after one play-through.</summary>
    public float NormalizedTime => _state == null ? 0 : StateTime / MathF.Max(0.0001f, _state.Duration);

    /// <summary>True once the current state has played through at least once.</summary>
    public bool IsStateFinished => _state != null && StateTime >= _state.Duration;

    /// <summary>Raised with (from, to) whenever the state changes.</summary>
    public event Action<string, string>? StateChanged;

    /// <summary>Raised for every animation event, before it's delivered to the object's components.</summary>
    public event Action<AnimationEvent>? EventFired;

    /// <summary>The loaded controller (or null if none is set or it can't be read).</summary>
    public AnimatorController? GetController()
    {
        var c = Scene?.Assets?.GetAnimatorController(Controller);
        if (c != _controller) Rebind(c);
        return _controller;
    }

    /// <summary>Uses a controller built in code instead of a file.</summary>
    public void SetController(AnimatorController controller)
    {
        Controller = "";
        Rebind(controller);
        _manual = true;
    }

    private bool _manual;

    private void Rebind(AnimatorController? c)
    {
        _controller = c;
        if (c == null) { _state = null; return; }
        foreach (var p in c.Parameters)
            if (!_values.ContainsKey(p.Name)) _values[p.Name] = p.Type == AnimatorParameterType.Trigger ? 0 : p.Default;
        // Keep playing the same state after the file is edited, if it still exists.
        _state = c.FindState(_state?.Name) ?? c.GetDefaultState();
    }

    // ---- parameters -------------------------------------------------------------------

    public bool HasParameter(string name) => (_manual ? _controller : GetController())?.FindParameter(name) != null;

    public void SetFloat(string name, float value) => Set(name, value);
    public void SetInt(string name, int value) => Set(name, value);
    public void SetBool(string name, bool value) => Set(name, value ? 1 : 0);
    /// <summary>Sets a trigger: it stays on until a transition uses it.</summary>
    public void SetTrigger(string name) => Set(name, 1);
    public void ResetTrigger(string name) => Set(name, 0);

    /// <summary>Sets a parameter only if the controller has it (no warning otherwise). Handy for reusable scripts.</summary>
    public void TrySetFloat(string name, float value) { if (HasParameter(name)) SetFloat(name, value); }
    public void TrySetInt(string name, int value) { if (HasParameter(name)) SetInt(name, value); }
    public void TrySetBool(string name, bool value) { if (HasParameter(name)) SetBool(name, value); }
    public void TrySetTrigger(string name) { if (HasParameter(name)) SetTrigger(name); }

    public float GetFloat(string name) => _values.TryGetValue(name, out var v) ? v : 0;
    public int GetInt(string name) => (int)MathF.Round(GetFloat(name));
    public bool GetBool(string name) => GetFloat(name) != 0;

    private void Set(string name, float value)
    {
        var c = _manual ? _controller : GetController();
        if (c != null && c.FindParameter(name) == null && _warned.Add(name))
            Log.Warn($"Animator on '{GameObject?.Name}': the controller has no parameter called '{name}'.");
        _values[name] = value;
    }

    // ---- playback ---------------------------------------------------------------------

    /// <summary>Jumps straight to a state (restarting it if it's already playing).</summary>
    public void Play(string state)
    {
        var c = _manual ? _controller : GetController();
        var s = c?.FindState(state);
        if (s == null) { Log.Warn($"Animator on '{GameObject?.Name}': no state called '{state}'."); return; }
        Enter(s);
    }

    public override void Start()
    {
        StateTime = 0;
        Apply();
    }

    public override void Update()
    {
        var c = _manual ? _controller : GetController();
        if (c == null || _state == null) return;

        if (Scene is { IsEditMode: true })
        {
            if (!PreviewInEditor) return;
            // Editing: just loop the starting state so you can see it.
            var start = c.GetDefaultState();
            if (start != _state) { _state = start; StateTime = 0; }
            StateTime += Time.DeltaTime * Speed;
            Apply();
            return;
        }

        StateTime += Time.DeltaTime * Speed;
        if (!TryTransition(c, c.AnyStateTransitions, fromAnyState: true))
            TryTransition(c, _state.Transitions, fromAnyState: false);
        Apply();
        FireEvents();
    }

    // ---- animation events -------------------------------------------------------------

    /// <summary>Fires the events of every frame shown since the last update, so none are skipped at low frame rates.</summary>
    private void FireEvents()
    {
        var state = _state;
        if (state == null) return;
        int step = state.StepAt(StateTime);
        if (step <= _lastStep) return;
        int from = Math.Max(_lastStep + 1, step - 256); // don't replay hundreds of loops after a long pause
        _lastStep = step;
        if (state.Events.Count == 0) return;
        for (int s = from; s <= step; s++)
        {
            int frame = state.FrameForStep(s);
            foreach (var ev in state.Events.ToArray())
            {
                if (ev.Frame != frame) continue;
                Fire(ev, state);
                if (_state != state || IsDestroyed) return; // the event changed state or destroyed the object
            }
        }
    }

    private void Fire(AnimationEvent ev, AnimatorState state)
    {
        ev.State = state.Name;
        try { EventFired?.Invoke(ev); }
        catch (Exception ex) { Log.Exception(ex, $"Animation event '{ev.Function}' handler"); }
        if (string.IsNullOrWhiteSpace(ev.Function)) return;

        bool handled = false;
        foreach (var c in GameObject.Components.ToArray())
        {
            if (c == this || !c.Enabled || c.IsDestroyed) continue;
            var method = FindHandler(c.GetType(), ev.Function);
            if (method == null) continue;
            handled = true;
            try
            {
                var p = method.GetParameters();
                method.Invoke(c, p.Length == 0 ? null : new[] { ConvertArgument(ev, p[0].ParameterType) });
            }
            catch (TargetInvocationException ex) { Log.Exception(ex.InnerException ?? ex, $"{c.GetType().Name}.{ev.Function} (animation event)"); }
        }
        if (!handled) handled = RunBuiltIn(ev);
        if (!handled && EventFired == null && _warned.Add("event:" + ev.Function))
            Log.Warn($"Animation event on '{GameObject.Name}' ({state.Name}, frame {ev.Frame}): no component has a method called {ev.Function}.");
    }

    /// <summary>Events that work without any script.</summary>
    public static readonly string[] BuiltInEvents = { "PlaySound", "Destroy" };

    private bool RunBuiltIn(AnimationEvent ev)
    {
        switch (ev.Function)
        {
            case "PlaySound":
                if (GetComponent<AudioSource>() is { } source) source.PlayOneShot(ev.Argument);
                else
                {
                    try { Scene?.Assets?.GetSound(ev.Argument)?.Play(); }
                    catch (Exception ex) when (ex is Microsoft.Xna.Framework.Audio.NoAudioHardwareException
                                                   or Microsoft.Xna.Framework.Audio.InstancePlayLimitException) { }
                }
                return true;
            case "Destroy":
                GameObject.Destroy();
                return true;
            default:
                return false;
        }
    }

    private static readonly ConditionalWeakTable<Type, Dictionary<string, MethodInfo?>> Handlers = new();
    private static readonly Type[] ArgumentTypes = { typeof(string), typeof(int), typeof(float), typeof(bool), typeof(AnimationEvent) };

    /// <summary>A method that can receive an event: no parameters, or one string/int/float/bool/AnimationEvent.</summary>
    public static MethodInfo? FindHandler(Type type, string name)
    {
        var table = Handlers.GetOrCreateValue(type);
        lock (table)
        {
            if (table.TryGetValue(name, out var cached)) return cached;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var found = type.GetMethods(flags).FirstOrDefault(m => m.Name == name && !m.IsGenericMethod && IsHandlerSignature(m));
            table[name] = found;
            return found;
        }
    }

    /// <summary>
    /// The methods of a component type that animation events can call (for the editor's suggestions).
    /// Built-in components offer their public methods; your scripts offer private ones too.
    /// </summary>
    public static IEnumerable<MethodInfo> GetHandlers(Type type)
    {
        for (var t = type; t != null && t != typeof(Component) && t != typeof(object); t = t.BaseType)
            foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly
                                            | (t.Assembly == typeof(Component).Assembly ? 0 : BindingFlags.NonPublic)))
                if (!m.IsSpecialName && !m.IsGenericMethod && IsHandlerSignature(m) && m.ReturnType == typeof(void)
                    && m.GetBaseDefinition().DeclaringType != typeof(Component))
                    yield return m;
    }

    private static bool IsHandlerSignature(MethodInfo m)
    {
        var p = m.GetParameters();
        return p.Length == 0 || (p.Length == 1 && ArgumentTypes.Contains(p[0].ParameterType));
    }

    private static object? ConvertArgument(AnimationEvent ev, Type type)
    {
        var a = ev.Argument?.Trim() ?? "";
        if (type == typeof(AnimationEvent)) return ev;
        if (type == typeof(int)) return int.TryParse(a, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;
        if (type == typeof(float)) return float.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0f;
        if (type == typeof(bool)) return a == "1" || a.Equals("true", StringComparison.OrdinalIgnoreCase) || a.Equals("yes", StringComparison.OrdinalIgnoreCase);
        return ev.Argument ?? "";
    }

    private bool TryTransition(AnimatorController c, List<AnimatorTransition> transitions, bool fromAnyState)
    {
        foreach (var t in transitions)
        {
            var target = c.FindState(t.To);
            if (target == null) continue;
            if (fromAnyState && target == _state && !t.CanTransitionToSelf) continue;
            if (fromAnyState && t.Conditions.Count == 0) continue; // would fire every frame
            if (t.HasExitTime && !IsStateFinished) continue;
            if (!t.Conditions.All(cond => cond.Test(GetFloat(cond.Parameter)))) continue;

            // Triggers are used up by the transition that tested them.
            foreach (var cond in t.Conditions)
                if (c.FindParameter(cond.Parameter)?.Type == AnimatorParameterType.Trigger) _values[cond.Parameter] = 0;
            Enter(target);
            return true;
        }
        return false;
    }

    private void Enter(AnimatorState state)
    {
        var from = _state?.Name ?? "";
        _state = state;
        StateTime = 0;
        _lastStep = -1;
        Apply();
        StateChanged?.Invoke(from, state.Name);
    }

    /// <summary>Shows the current frame on the Sprite Renderer.</summary>
    private void Apply()
    {
        if (_state == null || GetComponent<SpriteRenderer>() is not { } sr) return;
        if (!string.IsNullOrEmpty(_state.Texture))
        {
            sr.Texture = _state.Texture;
            sr.Columns = Math.Max(1, _state.Columns);
            sr.Rows = Math.Max(1, _state.Rows);
        }
        sr.Frame = _state.FrameAt(StateTime);
    }
}
