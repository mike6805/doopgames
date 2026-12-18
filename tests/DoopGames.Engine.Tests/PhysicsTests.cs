using DoopGames;
using Microsoft.Xna.Framework;

namespace DoopGames.Tests;

[Collection("Engine")]
public class PhysicsTests
{
    private static (Scene scene, GameObject ball, GameObject floor) FallingBall(bool floorIsTrigger = false)
    {
        var scene = new Scene();
        var floor = scene.CreateGameObject("Floor");
        floor.Transform.Position = new Vector2(0, 200);
        var box = floor.AddComponent<BoxCollider2D>();
        box.Size = new Vector2(1000, 20);
        box.IsTrigger = floorIsTrigger;

        var ball = scene.CreateGameObject("Ball");
        ball.AddComponent<Rigidbody2D>();
        ball.AddComponent<CircleCollider2D>().Radius = 16;
        ball.AddComponent<CollisionRecorder>();
        return (scene, ball, floor);
    }

    private static void Run(Scene scene, float seconds)
    {
        for (float t = 0; t < seconds; t += 1 / 60f) scene.Update(1 / 60f);
    }

    [Fact]
    public void Dynamic_body_falls_and_lands_on_static_collider()
    {
        var (scene, ball, floor) = FallingBall();
        scene.Play();
        Run(scene, 0.25f);
        Assert.True(ball.Transform.Position.Y > 10, "ball should fall under gravity");
        Run(scene, 3f);
        // Floor top is at 190, ball radius 16 → resting centre ≈ 174.
        Assert.InRange(ball.Transform.Position.Y, 170, 178);
        var rec = ball.GetComponent<CollisionRecorder>()!;
        Assert.Contains("enter:Floor", rec.Events);
        Assert.True(rec.LastNormal.Y > 0.9f, $"normal should point down towards the floor, was {rec.LastNormal}");
    }

    [Fact]
    public void Triggers_report_overlap_but_do_not_block()
    {
        var (scene, ball, _) = FallingBall(floorIsTrigger: true);
        scene.Play();
        Run(scene, 3f);
        Assert.True(ball.Transform.Position.Y > 300, "ball should fall through a trigger");
        var rec = ball.GetComponent<CollisionRecorder>()!;
        Assert.Contains("trigger:Floor", rec.Events);
        Assert.Contains("untrigger:Floor", rec.Events);
        Assert.DoesNotContain(rec.Events, e => e.StartsWith("enter"));
    }

    [Fact]
    public void Gravity_scale_zero_floats_and_velocity_is_in_pixels()
    {
        var (scene, ball, _) = FallingBall();
        var rb = ball.GetComponent<Rigidbody2D>()!;
        rb.GravityScale = 0;
        scene.Play();
        rb.Velocity = new Vector2(120, 0);
        Run(scene, 1f);
        Assert.InRange(ball.Transform.Position.X, 110, 130);
        Assert.InRange(ball.Transform.Position.Y, -1, 1);
    }

    [Fact]
    public void Moving_a_transform_teleports_its_body()
    {
        var (scene, ball, _) = FallingBall();
        scene.Play();
        Run(scene, 0.1f);
        ball.Transform.Position = new Vector2(-300, -300);
        scene.Update(1 / 60f);
        Assert.InRange(ball.Transform.Position.X, -301, -299);
        Assert.InRange(ball.Transform.Position.Y, -301, -290);
    }

    [Fact]
    public void Raycast_finds_the_closest_collider()
    {
        var (scene, _, floor) = FallingBall();
        scene.Play();
        Assert.True(scene.Physics!.Raycast(new Vector2(300, 0), new Vector2(300, 500), out var hit));
        Assert.Same(floor, hit.GameObject);
        Assert.InRange(hit.Point.Y, 189, 191);
        Assert.False(scene.Physics.Raycast(new Vector2(300, 0), new Vector2(300, 100), out _));
    }

    [Fact]
    public void Destroying_during_play_removes_the_body()
    {
        var (scene, ball, floor) = FallingBall();
        scene.Play();
        Run(scene, 0.1f);
        floor.Destroy();
        Run(scene, 3f);
        Assert.True(ball.Transform.Position.Y > 300, "with the floor gone the ball keeps falling");
    }

    [Fact]
    public void Stop_resets_the_scene_to_edit_mode()
    {
        var (scene, _, _) = FallingBall();
        scene.Play();
        Run(scene, 0.1f);
        scene.Stop();
        Assert.False(scene.IsPlaying);
        Assert.Null(scene.Physics);
    }
}
