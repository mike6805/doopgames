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
