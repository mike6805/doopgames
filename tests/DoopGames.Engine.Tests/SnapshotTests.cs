using DoopGames;
using DoopGames.Runtime;
using Microsoft.Xna.Framework;

namespace DoopGames.Tests;

public class Counter : Component
{
    private int _ticks;
    public readonly List<int> History = new();
    [DontRewind] public int NeverRewound;
    public int Ticks => _ticks;

    public override void FixedUpdate()
    {
        _ticks++;
        NeverRewound++;
        if (_ticks % 10 == 0) History.Add(_ticks);
    }
}

[Collection("Engine")]
public class SnapshotTests
{
    private static (Scene scene, GameObject ball) BouncingBall()
    {
        var scene = new Scene();
        var floor = scene.CreateGameObject("Floor");
        floor.Transform.Position = new Vector2(0, 300);
        floor.AddComponent<BoxCollider2D>().Size = new Vector2(2000, 20);
        var ball = scene.CreateGameObject("Ball");
        ball.AddComponent<Rigidbody2D>();
        ball.AddComponent<CircleCollider2D>().Bounciness = 0.7f;
        ball.AddComponent<Counter>();
        scene.Play();
        return (scene, ball);
    }

    private static void Run(Scene scene, int frames)
    {
        for (int i = 0; i < frames; i++) scene.Update(1 / 60f);
    }

    [Fact]
    public void Restoring_brings_back_positions_private_fields_and_lists()
    {
        var (scene, ball) = BouncingBall();
        Run(scene, 30);
        var counter = ball.GetComponent<Counter>()!;
        var snap = scene.CaptureSnapshot();
        var pos = ball.Transform.Position;
        int ticks = counter.Ticks;
        var history = counter.History.ToList();
        long frame = Time.FrameCount;

        Run(scene, 45);
        Assert.NotEqual(pos, ball.Transform.Position);
        int neverRewound = counter.NeverRewound;

        scene.RestoreSnapshot(snap);
        Assert.Equal(pos, ball.Transform.Position);
        Assert.Equal(ticks, counter.Ticks);
        Assert.Equal(history, counter.History);
        Assert.Equal(frame, Time.FrameCount);
        Assert.Equal(neverRewound, counter.NeverRewound); // [DontRewind]

        // Restoring twice gives the same result (the snapshot itself wasn't changed by the replay).
        Run(scene, 20);
        scene.RestoreSnapshot(snap);
        Assert.Equal(history, counter.History);
    }

    [Fact]
    public void Replaying_after_a_restore_follows_the_same_path()
    {
        var (scene, ball) = BouncingBall();
        Run(scene, 20);
        var snap = scene.CaptureSnapshot();
        var path = new List<Vector2>();
        for (int i = 0; i < 90; i++) { scene.Update(1 / 60f); path.Add(ball.Transform.Position); }

        scene.RestoreSnapshot(snap);
        for (int i = 0; i < 90; i++)
        {
            scene.Update(1 / 60f);
            Assert.True(Vector2.Distance(path[i], ball.Transform.Position) < 0.5f,
                $"frame {i}: {ball.Transform.Position} vs {path[i]}");
        }
    }

    [Fact]
    public void Destroyed_objects_come_back_and_new_ones_vanish()
    {
        var (scene, ball) = BouncingBall();
        Run(scene, 10);
        var snap = scene.CaptureSnapshot();

        ball.Destroy();
        var spawned = scene.CreateGameObject("Spawned");
        spawned.AddComponent<Rigidbody2D>();
        spawned.AddComponent<BoxCollider2D>();
        Run(scene, 5);
        Assert.True(ball.IsDestroyed);

        scene.RestoreSnapshot(snap);
        Assert.False(ball.IsDestroyed);
        Assert.Contains(ball, scene.AllObjects);
        Assert.DoesNotContain(spawned, scene.AllObjects);
        Assert.Same(ball, scene.Find("Ball"));

        // Its physics body is back too: it keeps falling.
        float y = ball.Transform.Position.Y;
        Run(scene, 10);
        Assert.True(ball.Transform.Position.Y > y + 1);
    }

    [Fact]
    public void Recorder_keeps_the_newest_frames_and_can_branch()
    {
        var (scene, _) = BouncingBall();
        var rec = new SnapshotRecorder(capacity: 5);
        for (int i = 0; i < 8; i++) { scene.Update(1 / 60f); rec.Record(scene); }
        Assert.Equal(5, rec.Count);
        Assert.Equal(4, rec[0].Frame);
        Assert.Equal(8, rec[4].Frame);
        rec.TruncateAfter(1);
        Assert.Equal(2, rec.Count);
        scene.Update(1 / 60f);
        rec.Record(scene);
        Assert.Equal(3, rec.Count);
    }
}
