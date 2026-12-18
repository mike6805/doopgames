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
}
