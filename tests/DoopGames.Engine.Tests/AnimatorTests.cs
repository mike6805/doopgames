using DoopGames;
using DoopGames.Behaviours;
using Microsoft.Xna.Framework;

namespace DoopGames.Tests;

[Collection("Engine")]
public class AnimatorTests
{
    private static AnimatorController HeroController()
    {
        var c = new AnimatorController
        {
            DefaultState = "Idle",
            Parameters =
            {
                new AnimatorParameter { Name = "Speed", Type = AnimatorParameterType.Float },
                new AnimatorParameter { Name = "Grounded", Type = AnimatorParameterType.Bool, Default = 1 },
                new AnimatorParameter { Name = "Attack", Type = AnimatorParameterType.Trigger },
            },
            States =
            {
                new AnimatorState { Name = "Idle", FirstFrame = 0, LastFrame = 1, FramesPerSecond = 2 },
                new AnimatorState { Name = "Run", FirstFrame = 2, LastFrame = 5, FramesPerSecond = 10 },
                new AnimatorState { Name = "Attack", FirstFrame = 6, LastFrame = 9, FramesPerSecond = 10, Loop = false },
                new AnimatorState { Name = "Fall", FirstFrame = 10, LastFrame = 10 },
            },
        };
        var idle = c.FindState("Idle")!;
        var run = c.FindState("Run")!;
        var attack = c.FindState("Attack")!;
        var fall = c.FindState("Fall")!;
        idle.Transitions.Add(new AnimatorTransition { To = "Run", Conditions = { new() { Parameter = "Speed", Mode = AnimatorConditionMode.Greater, Threshold = 10 } } });
        run.Transitions.Add(new AnimatorTransition { To = "Idle", Conditions = { new() { Parameter = "Speed", Mode = AnimatorConditionMode.Less, Threshold = 10 } } });
        idle.Transitions.Add(new AnimatorTransition { To = "Attack", Conditions = { new() { Parameter = "Attack", Mode = AnimatorConditionMode.If } } });
        attack.Transitions.Add(new AnimatorTransition { To = "Idle", HasExitTime = true });
        fall.Transitions.Add(new AnimatorTransition { To = "Idle", Conditions = { new() { Parameter = "Grounded", Mode = AnimatorConditionMode.If } } });
        c.AnyStateTransitions.Add(new AnimatorTransition { To = "Fall", Conditions = { new() { Parameter = "Grounded", Mode = AnimatorConditionMode.IfNot } } });
        return c;
    }

    private static (Scene scene, Animator anim, SpriteRenderer sprite) Setup()
    {
        var scene = new Scene();
        var go = scene.CreateGameObject("Hero");
        var anim = go.AddComponent<Animator>();
        anim.SetController(HeroController());
        scene.Play();
        return (scene, anim, go.GetComponent<SpriteRenderer>()!);
    }

    private static void Run(Scene scene, float seconds)
    {
        for (float t = 0; t < seconds - 0.0001f; t += 1 / 60f) scene.Update(1 / 60f);
    }

    [Fact]
    public void States_pick_frames_by_time()
    {
        var loop = new AnimatorState { FirstFrame = 4, LastFrame = 7, FramesPerSecond = 10 };
        Assert.Equal(4, loop.FrameAt(0));
        Assert.Equal(6, loop.FrameAt(0.25f));
        Assert.Equal(4, loop.FrameAt(0.4f)); // wrapped
        var once = new AnimatorState { FirstFrame = 4, LastFrame = 7, FramesPerSecond = 10, Loop = false };
        Assert.Equal(7, once.FrameAt(5f));
        var backwards = new AnimatorState { FirstFrame = 3, LastFrame = 0, FramesPerSecond = 10 };
        Assert.Equal(1, backwards.FrameAt(0.2f));
        Assert.Equal(0.4f, loop.Duration, 4);
    }

    [Fact]
    public void Conditions_move_between_states_and_frames_follow()
    {
        var (scene, anim, sprite) = Setup();
        Run(scene, 0.1f);
        Assert.Equal("Idle", anim.CurrentState);
        Assert.InRange(sprite.Frame, 0, 1);

        anim.SetFloat("Speed", 200);
        Run(scene, 0.05f);
        Assert.Equal("Run", anim.CurrentState);
        Assert.InRange(sprite.Frame, 2, 5);

        anim.SetFloat("Speed", 0);
        Run(scene, 0.05f);
        Assert.Equal("Idle", anim.CurrentState);
    }

    [Fact]
    public void Triggers_are_used_up_and_exit_time_waits_for_the_end()
    {
        var (scene, anim, sprite) = Setup();
        var changes = new List<string>();
        anim.StateChanged += (from, to) => changes.Add($"{from}->{to}");
        anim.SetTrigger("Attack");
        Run(scene, 1 / 60f);
        Assert.Equal("Attack", anim.CurrentState);
        Assert.False(anim.GetBool("Attack"));     // consumed
        Run(scene, 0.2f);
        Assert.Equal("Attack", anim.CurrentState); // 4 frames at 10 fps = 0.4 s
        Assert.InRange(sprite.Frame, 7, 9);
        Run(scene, 0.3f);
        Assert.Equal("Idle", anim.CurrentState);
        Assert.Equal(new[] { "Idle->Attack", "Attack->Idle" }, changes);
    }

    [Fact]
    public void Any_state_transitions_fire_from_anywhere_but_not_into_themselves()
    {
        var (scene, anim, _) = Setup();
        anim.SetFloat("Speed", 100);
        Run(scene, 0.05f);
        int changes = 0;
        anim.StateChanged += (_, _) => changes++;
        anim.SetBool("Grounded", false);
        Run(scene, 0.5f);
        Assert.Equal("Fall", anim.CurrentState);
        Assert.Equal(1, changes); // stayed in Fall rather than restarting every frame
        anim.SetBool("Grounded", true);
        anim.SetFloat("Speed", 0);
        Run(scene, 0.05f);
        Assert.Equal("Idle", anim.CurrentState);
    }

    [Fact]
    public void Controllers_save_load_and_rename_cleanly()
    {
        var c = HeroController();
        var copy = AnimatorController.FromJson(c.ToJson());
        Assert.Equal(4, copy.States.Count);
        Assert.Equal(AnimatorConditionMode.Greater, copy.FindState("Idle")!.Transitions[0].Conditions[0].Mode);
        Assert.Contains("\"greater\"", c.ToJson(), StringComparison.OrdinalIgnoreCase);

        copy.RenameState(copy.FindState("Idle")!, "Stand");
        Assert.Equal("Stand", copy.DefaultState);
        Assert.Equal("Stand", copy.FindState("Run")!.Transitions[0].To);
        copy.RenameParameter(copy.FindParameter("Speed")!, "Velocity");
        Assert.Equal("Velocity", copy.FindState("Stand")!.Transitions[0].Conditions[0].Parameter);
        copy.RemoveState(copy.FindState("Fall")!);
        Assert.Empty(copy.AnyStateTransitions);
        Assert.Equal("Run 2", copy.UniqueStateName("Run"));
    }

    [Fact]
    public void Platformer_controller_feeds_the_animator()
    {
        var scene = new Scene();
        var floor = scene.CreateGameObject("Floor");
        floor.Transform.Position = new Vector2(0, 200);
        floor.AddComponent<BoxCollider2D>().Size = new Vector2(2000, 20);

        var hero = scene.CreateGameObject("Hero");
        hero.Transform.Position = new Vector2(0, -100);
        hero.AddComponent<BoxCollider2D>().Size = new Vector2(30, 40);
        hero.AddComponent<PlatformerController>();
        var anim = hero.AddComponent<Animator>();
        anim.SetController(HeroController());

        scene.Play();
        Run(scene, 0.15f);
        Assert.Equal("Fall", anim.CurrentState);   // in the air: Grounded is false
        Run(scene, 2f);
        Assert.True(anim.GetBool("Grounded"));
        Assert.Equal("Idle", anim.CurrentState);
        scene.Stop();
    }

    // ---- animation events -------------------------------------------------------------

    private static (Scene scene, Animator anim, EventRecorder rec) EventSetup(AnimatorState state)
    {
        var scene = new Scene();
        var go = scene.CreateGameObject("Hero");
        var anim = go.AddComponent<Animator>();
        var rec = go.AddComponent<EventRecorder>();
        anim.SetController(new AnimatorController { States = { state } });
        scene.Play();
        return (scene, anim, rec);
    }

    [Fact]
    public void Events_call_methods_with_converted_arguments()
    {
        var run = new AnimatorState
        {
            Name = "Run", FirstFrame = 2, LastFrame = 5, FramesPerSecond = 10,
            Events =
            {
                new AnimationEvent { Frame = 2, Function = "Step" },
                new AnimationEvent { Frame = 3, Function = "Hit", Argument = "7" },
                new AnimationEvent { Frame = 4, Function = "Say", Argument = "hello" },
                new AnimationEvent { Frame = 5, Function = "Info" },
            },
        };
        var (scene, _, rec) = EventSetup(run);
        Run(scene, 0.35f); // 4 frames at 10 fps; stop before it loops
        Assert.Equal(new[] { "Step", "Hit:7", "Say:hello", "Info:Run@5" }, rec.Calls);
    }

    [Fact]
    public void Events_fire_once_per_loop_and_are_not_skipped_when_frames_are()
    {
        var spin = new AnimatorState
        {
            Name = "Spin", FirstFrame = 0, LastFrame = 3, FramesPerSecond = 40,
            Events = { new AnimationEvent { Frame = 1, Function = "Step" } },
        };
        var (scene, _, rec) = EventSetup(spin);
        // Big steps: each update jumps several frames.
        for (int i = 0; i < 10; i++) scene.Update(0.1f); // 1 s at 40 fps = 40 frames = 10 loops
        Assert.Equal(10, rec.Calls.Count(c => c == "Step"));
    }

    [Fact]
    public void Non_looping_events_fire_once()
    {
        var attack = new AnimatorState
        {
            Name = "Attack", FirstFrame = 0, LastFrame = 2, FramesPerSecond = 10, Loop = false,
            Events = { new AnimationEvent { Frame = 2, Function = "Step" } },
        };
        var (scene, _, rec) = EventSetup(attack);
        Run(scene, 2f);
        Assert.Single(rec.Calls);
    }

    [Fact]
    public void Destroy_event_removes_the_object_and_the_csharp_event_sees_everything()
    {
        var boom = new AnimatorState
        {
            Name = "Boom", FirstFrame = 0, LastFrame = 3, FramesPerSecond = 10, Loop = false,
            Events = { new AnimationEvent { Frame = 3, Function = "Destroy" } },
        };
        var (scene, anim, _) = EventSetup(boom);
        var seen = new List<string>();
        anim.EventFired += e => seen.Add($"{e.Function}@{e.State}");
        Run(scene, 0.5f);
        Assert.Equal(new[] { "Destroy@Boom" }, seen);
        Assert.True(anim.GameObject.IsDestroyed);
    }

    [Fact]
    public void Events_do_not_fire_while_editing()
    {
        var scene = new Scene();
        var go = scene.CreateGameObject("Hero");
        var anim = go.AddComponent<Animator>();
        var rec = go.AddComponent<EventRecorder>();
        anim.SetController(new AnimatorController
        {
            States = { new AnimatorState { Name = "Idle", FirstFrame = 0, LastFrame = 1, Events = { new AnimationEvent { Frame = 0, Function = "Step" } } } },
        });
        for (int i = 0; i < 60; i++) scene.EditorUpdate(1 / 60f);
        Assert.Empty(rec.Calls);
    }

    [Fact]
    public void Editor_lists_methods_events_can_call()
    {
        var names = Animator.GetHandlers(typeof(EventRecorder)).Select(m => m.Name).ToList();
        Assert.Contains("Step", names);
        Assert.Contains("Hit", names);
        Assert.DoesNotContain("Update", names); // lifecycle methods aren't offered
        Assert.DoesNotContain("TooMany", names);
    }
}

public class EventRecorder : Component
{
    public readonly List<string> Calls = new();
    public void Step() => Calls.Add("Step");
    public void Hit(int damage) => Calls.Add($"Hit:{damage}");
    private void Say(string text) => Calls.Add($"Say:{text}");
    public void Info(AnimationEvent e) => Calls.Add($"Info:{e.State}@{e.Frame}");
    public void TooMany(int a, int b) { }
    public override void Update() { }
}
