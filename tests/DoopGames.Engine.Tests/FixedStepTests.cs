using DoopGames;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace DoopGames.Tests;

/// <summary>Counts steps and jump presses, the way gameplay code sees them.</summary>
public class StepCounter : Component
{
    public int Updates, Jumps;
    public float LastDelta;
    public override void Update()
    {
        Updates++;
        LastDelta = Time.DeltaTime;
        if (Input.GetButtonDown("Jump")) Jumps++;
    }
}

[Collection("Engine")]
public class FixedStepTests
{
    private static (Scene scene, GameObject ball, StepCounter counter) Game()
    {
        var scene = new Scene { FixedTimestep = true };
        var floor = scene.CreateGameObject("Floor");
        floor.Transform.Position = new Vector2(0, 300);
        floor.AddComponent<BoxCollider2D>().Size = new Vector2(2000, 20);
        var ball = scene.CreateGameObject("Ball");
        ball.AddComponent<Rigidbody2D>();
        ball.AddComponent<CircleCollider2D>().Bounciness = 0.6f;
        var counter = ball.AddComponent<StepCounter>();
        Time.FixedDeltaTime = 1 / 60f;
        scene.Play();
        return (scene, ball, counter);
    }

    private static void RunFrames(Scene scene, int fps, float seconds)
    {
        int frames = (int)Math.Round(seconds * fps);
        for (int i = 0; i < frames; i++) scene.Update(1f / fps);
    }

    [Fact]
    public void Same_result_at_any_frame_rate()
    {
        var results = new List<(Vector2 pos, int steps)>();
        foreach (int fps in new[] { 30, 60, 144, 240 })
        {
            var (scene, ball, counter) = Game();
            RunFrames(scene, fps, 2f);
            results.Add((ball.Transform.Position, counter.Updates));
            Assert.Equal(1 / 60f, counter.LastDelta); // Update always sees the step, never the frame time
        }
        // Every frame rate ran the same 120 steps and ended in exactly the same place (bit for bit).
        Assert.All(results, r => Assert.Equal(120, r.steps));
        Assert.All(results, r => Assert.Equal(results[0].pos, r.pos));
    }

    [Fact]
    public void Jittery_60Hz_frames_run_exactly_one_step_each()
    {
        var (scene, _, counter) = Game();
        var rng = new Random(1);
        for (int i = 0; i < 600; i++) scene.Update(1 / 60f + (float)(rng.NextDouble() - 0.5) * 0.0015f); // ±0.75 ms
        Assert.Equal(600, counter.Updates);
    }

    [Fact]
    public void Slow_motion_runs_fewer_steps_and_long_stalls_are_capped()
    {
        var (scene, _, counter) = Game();
        Time.TimeScale = 0.5f;
        try { RunFrames(scene, 60, 1f); }
        finally { Time.TimeScale = 1f; }
        Assert.InRange(counter.Updates, 29, 31);

        int before = counter.Updates;
        scene.Update(1f); // a one-second hitch
        Assert.Equal(before + Scene.MaxStepsPerFrame, counter.Updates);
    }

    [Fact]
    public void Drawing_blends_between_steps_and_puts_the_exact_state_back()
    {
        var (scene, ball, _) = Game();
        RunFrames(scene, 60, 0.5f);
        scene.Update(1 / 120f); // half a step: no new step, the screen is halfway to the next one
        Assert.InRange(Time.InterpolationAlpha, 0.45f, 0.55f);
        scene.Update(1 / 120f); // completes a step
        var exact = ball.Transform.Position;
        scene.Update(1 / 240f);
        float alpha = Time.InterpolationAlpha;
        Assert.InRange(alpha, 0.2f, 0.3f);

        // The ball is falling; the blended draw position is between the previous step and the current one.
        scene.Update(1 / 240f * 3); // finish the next step
        var current = ball.Transform.Position;
        scene.Update(1 / 120f); // halfway into the following one
        scene.BeginBlendedDraw();
        var drawn = ball.Transform.Position;
        scene.EndBlendedDraw();
        Assert.Equal(current, ball.Transform.Position); // restored exactly
        Assert.True(drawn.Y < current.Y && drawn.Y > exact.Y, $"drawn {drawn.Y} should be between {exact.Y} and {current.Y}");
    }

    [Fact]
    public void A_press_is_seen_by_exactly_one_step()
    {
        var (scene, _, counter) = Game();
        Input.StepMode = true;
        try
        {
            // 144 Hz: a held key spans several frames, some with no step at all.
            Input.SetState(new KeyboardState(Keys.Space), default, default);
            for (int i = 0; i < 20; i++) scene.Update(1 / 144f);
            Assert.Equal(1, counter.Jumps);

            // 20 Hz: one frame runs three steps; the press still counts once.
            Input.SetState(default, default, default);
            scene.Update(1 / 60f);
            Input.SetState(new KeyboardState(Keys.Space), default, default);
            scene.Update(1 / 20f);
            Assert.Equal(2, counter.Jumps);
        }
        finally
        {
            Input.StepMode = false;
            Input.Reset();
        }
    }
}
