using System.Text.Json;
using System.Text.Json.Serialization;

namespace DoopGames;

public enum AnimatorParameterType { Bool, Float, Int, Trigger }

/// <summary>How a transition condition compares a parameter with its threshold.</summary>
public enum AnimatorConditionMode { If, IfNot, Greater, Less, Equals, NotEqual }

/// <summary>A value that scripts and behaviours set and transitions test, e.g. "Speed" or "Grounded".</summary>
public sealed class AnimatorParameter
{
    public string Name { get; set; } = "Parameter";
    public AnimatorParameterType Type { get; set; } = AnimatorParameterType.Float;
    /// <summary>Starting value (0/1 for bools).</summary>
    public float Default { get; set; }
}

/// <summary>One test a transition needs to pass, e.g. "Speed Greater 10" or "Grounded If".</summary>
public sealed class AnimatorCondition
{
    public string Parameter { get; set; } = "";
    public AnimatorConditionMode Mode { get; set; } = AnimatorConditionMode.If;
    public float Threshold { get; set; }

    public bool Test(float value) => Mode switch
    {
        AnimatorConditionMode.If => value != 0,
        AnimatorConditionMode.IfNot => value == 0,
        AnimatorConditionMode.Greater => value > Threshold,
        AnimatorConditionMode.Less => value < Threshold,
        AnimatorConditionMode.Equals => MathF.Abs(value - Threshold) < 0.0001f,
        AnimatorConditionMode.NotEqual => MathF.Abs(value - Threshold) >= 0.0001f,
        _ => false,
    };

    public override string ToString() => Mode switch
    {
        AnimatorConditionMode.If => Parameter,
        AnimatorConditionMode.IfNot => "not " + Parameter,
        AnimatorConditionMode.Greater => $"{Parameter} > {Threshold:0.##}",
        AnimatorConditionMode.Less => $"{Parameter} < {Threshold:0.##}",
        AnimatorConditionMode.Equals => $"{Parameter} = {Threshold:0.##}",
        _ => $"{Parameter} != {Threshold:0.##}",
    };
}

/// <summary>An arrow from one state to another, taken when all its conditions pass.</summary>
public sealed class AnimatorTransition
{
    /// <summary>The state to go to.</summary>
    public string To { get; set; } = "";
    /// <summary>Wait until the current state's animation has played through once before leaving.</summary>
    public bool HasExitTime { get; set; }
    /// <summary>For "Any State" transitions: allow restarting the state you're already in.</summary>
    public bool CanTransitionToSelf { get; set; }
    public List<AnimatorCondition> Conditions { get; set; } = new();
}

/// <summary>
/// "On frame N, call Function(Argument)". The Animator calls a method with that name on the object's components
/// (with no parameters, or one string, int, float, bool or <see cref="AnimationEvent"/> parameter).
/// Built in, for no-code use: <c>PlaySound</c> (argument: a sound file) and <c>Destroy</c>.
/// </summary>
public sealed class AnimationEvent
{
    /// <summary>The sprite-sheet frame the event fires on (the same numbering as First/Last frame).</summary>
    public int Frame { get; set; }
    public string Function { get; set; } = "";
    /// <summary>Optional text passed to the method; converted to a number or bool if the method wants one.</summary>
    public string Argument { get; set; } = "";

    /// <summary>The state that fired the event (set while it's being delivered).</summary>
    [JsonIgnore] public string State { get; internal set; } = "";
}

/// <summary>One animation: a run of frames from a sprite sheet.</summary>
public sealed class AnimatorState
{
    public string Name { get; set; } = "State";
    /// <summary>Sprite sheet for this state. Empty = keep the Sprite Renderer's own texture and grid.</summary>
    public string Texture { get; set; } = "";
    public int Columns { get; set; } = 1;
    public int Rows { get; set; } = 1;
    public int FirstFrame { get; set; }
    public int LastFrame { get; set; }
    public float FramesPerSecond { get; set; } = 8f;
    public bool Loop { get; set; } = true;
    public List<AnimatorTransition> Transitions { get; set; } = new();
    /// <summary>Things to do on particular frames, e.g. play a footstep sound.</summary>
    public List<AnimationEvent> Events { get; set; } = new();

    /// <summary>Where the node sits in the Animator panel.</summary>
    public float GraphX { get; set; }
    public float GraphY { get; set; }

    [JsonIgnore] public int FrameCount => Math.Abs(LastFrame - FirstFrame) + 1;
    /// <summary>Seconds for one play-through.</summary>
    [JsonIgnore] public float Duration => FrameCount / MathF.Max(0.01f, FramesPerSecond);

    /// <summary>The sheet frame to show after <paramref name="time"/> seconds in this state.</summary>
    public int FrameAt(float time) => FrameForStep(StepAt(time));

    /// <summary>How many frame changes have happened after <paramref name="time"/> seconds (not wrapped by looping).</summary>
    public int StepAt(float time)
    {
        int step = (int)MathF.Floor(MathF.Max(0, time) * MathF.Max(0.01f, FramesPerSecond));
        return Loop ? step : Math.Min(step, FrameCount - 1);
    }

    /// <summary>The sheet frame shown at a step (see <see cref="StepAt"/>).</summary>
    public int FrameForStep(int step)
    {
        int index = Loop ? step % FrameCount : Math.Min(step, FrameCount - 1);
        return LastFrame >= FirstFrame ? FirstFrame + index : FirstFrame - index;
    }

    /// <summary>True if a sheet frame is part of this state's run.</summary>
    public bool ContainsFrame(int frame) => frame >= Math.Min(FirstFrame, LastFrame) && frame <= Math.Max(FirstFrame, LastFrame);
}

/// <summary>
/// A state machine for sprite animation, saved as a .animator file and played by an <see cref="Animator"/>.
/// Several objects can share one controller; each Animator keeps its own parameter values.
/// </summary>
public sealed class AnimatorController
{
    public const string Extension = ".animator";

    public int Version { get; set; } = 1;
    public string DefaultState { get; set; } = "";
    public List<AnimatorParameter> Parameters { get; set; } = new();
    public List<AnimatorState> States { get; set; } = new();
    /// <summary>Transitions that can fire from whichever state is playing.</summary>
    public List<AnimatorTransition> AnyStateTransitions { get; set; } = new();
    /// <summary>Where the "Any State" node sits in the Animator panel.</summary>
    public float AnyStateX { get; set; } = -220;
    public float AnyStateY { get; set; } = -120;

    public AnimatorState? FindState(string? name) =>
        name == null ? null : States.FirstOrDefault(s => s.Name == name);

    public AnimatorParameter? FindParameter(string? name) =>
        name == null ? null : Parameters.FirstOrDefault(p => p.Name == name);

    /// <summary>The state an Animator starts in: <see cref="DefaultState"/>, or the first state.</summary>
    public AnimatorState? GetDefaultState() => FindState(DefaultState) ?? States.FirstOrDefault();

    /// <summary>Renames a state and every transition that points at it.</summary>
    public void RenameState(AnimatorState state, string newName)
    {
        var old = state.Name;
        state.Name = newName;
        if (DefaultState == old) DefaultState = newName;
        foreach (var t in States.SelectMany(s => s.Transitions).Concat(AnyStateTransitions))
            if (t.To == old) t.To = newName;
    }

    /// <summary>Removes a state and every transition that points at it.</summary>
    public void RemoveState(AnimatorState state)
    {
        States.Remove(state);
        foreach (var s in States) s.Transitions.RemoveAll(t => t.To == state.Name);
        AnyStateTransitions.RemoveAll(t => t.To == state.Name);
        if (DefaultState == state.Name) DefaultState = States.FirstOrDefault()?.Name ?? "";
    }

    /// <summary>Renames a parameter and every condition that uses it.</summary>
    public void RenameParameter(AnimatorParameter parameter, string newName)
    {
        var old = parameter.Name;
        parameter.Name = newName;
        foreach (var c in AllConditions()) if (c.Parameter == old) c.Parameter = newName;
    }

    public IEnumerable<AnimatorCondition> AllConditions() =>
        States.SelectMany(s => s.Transitions).Concat(AnyStateTransitions).SelectMany(t => t.Conditions);

    /// <summary>A name not used by any state yet: "Run", "Run 2", ...</summary>
    public string UniqueStateName(string name)
    {
        if (FindState(name) == null) return name;
        for (int i = 2; ; i++) if (FindState($"{name} {i}") == null) return $"{name} {i}";
    }

    public string UniqueParameterName(string name)
    {
        if (FindParameter(name) == null) return name;
        for (int i = 2; ; i++) if (FindParameter($"{name}{i}") == null) return $"{name}{i}";
    }

    // ---- files ------------------------------------------------------------------------

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static AnimatorController FromJson(string json) =>
        JsonSerializer.Deserialize<AnimatorController>(json, Json) ?? new AnimatorController();

    public AnimatorController Clone() => FromJson(ToJson());

    /// <summary>A starter controller with one looping state.</summary>
    public static AnimatorController CreateDefault() => new()
    {
        DefaultState = "Idle",
        States = { new AnimatorState { Name = "Idle", FirstFrame = 0, LastFrame = 0, GraphX = 0, GraphY = 0 } },
    };
}
