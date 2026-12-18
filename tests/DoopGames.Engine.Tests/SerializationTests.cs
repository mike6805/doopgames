using DoopGames;
using DoopGames.Serialization;
using Microsoft.Xna.Framework;

namespace DoopGames.Tests;

[Collection("Engine")]
public class SerializationTests
{
    [Fact]
    public void Scene_round_trips_values_hierarchy_and_references()
    {
        var scene = new Scene("Level 1");
        scene.Settings.Gravity = new Vector2(0, 500);
        var target = scene.CreateGameObject("Target");
        var rb = target.AddComponent<Rigidbody2D>();
        rb.GravityScale = 0.25f;
        var holder = scene.CreateGameObject("Holder", target);
        holder.Tag = "Enemy";
        holder.Active = false;
        holder.Transform.LocalPosition = new Vector2(3, 4);
        holder.Transform.LocalRotation = 45;
        var e = holder.AddComponent<Everything>();
        e.Number = 42; e.Speed = 9.5f; e.Text = "hello \"world\""; e.Flag = true;
        e.Point = new Vector2(-1, 0.5f); e.Tint = new Color(1, 2, 3, 4); e.Kind = RigidbodyType.Static;
        e.Target = target; e.Body = rb; e.Numbers = new() { 9 }; e.NotSaved = 5;
        e.Enabled = false;

        var json = SceneSerializer.Serialize(scene);
        var loaded = SceneSerializer.Deserialize(json);

        Assert.Equal("Level 1", loaded.Name);
        Assert.Equal(new Vector2(0, 500), loaded.Settings.Gravity);
        var t2 = loaded.Find("Target")!;
        var h2 = loaded.Find("Holder")!;
        Assert.Equal(t2, h2.Parent);
        Assert.Equal(target.Id, t2.Id);
        Assert.Equal("Enemy", h2.Tag);
        Assert.False(h2.Active);
        Assert.Equal(new Vector2(3, 4), h2.Transform.LocalPosition);
        Assert.Equal(45, h2.Transform.LocalRotation, 3);
        Assert.Equal(0.25f, t2.GetComponent<Rigidbody2D>()!.GravityScale);

        var e2 = h2.GetComponent<Everything>()!;
        Assert.False(e2.Enabled);
        Assert.Equal(42, e2.Number);
        Assert.Equal(9.5f, e2.Speed);
        Assert.Equal("hello \"world\"", e2.Text);
        Assert.True(e2.Flag);
        Assert.Equal(new Vector2(-1, 0.5f), e2.Point);
        Assert.Equal(new Color(1, 2, 3, 4), e2.Tint);
        Assert.Equal(RigidbodyType.Static, e2.Kind);
        Assert.Same(t2, e2.Target);
        Assert.Same(t2.GetComponent<Rigidbody2D>(), e2.Body);
        Assert.Equal(new[] { 9 }, e2.Numbers);
        Assert.Equal(new[] { new Vector2(0, 0), new Vector2(5, 5) }, e2.Path);
        Assert.Equal(99, e2.NotSaved);

        // Saving again gives identical output.
        Assert.Equal(json, SceneSerializer.Serialize(loaded));
    }

    [Fact]
    public void Unknown_component_types_are_preserved()
    {
        var json = """
        { "name": "S", "objects": [ { "id": "6f1f7f0e-3d0b-4e8e-9d55-3f7a3f0b0c01", "name": "X",
          "components": [ { "type": "DoopGames.Transform", "data": { "LocalPosition": [5, 6] } },
                          { "type": "Game.DeletedScript", "data": { "Health": 3 } } ] } ] }
        """;
        var scene = SceneSerializer.Deserialize(json);
        var x = scene.Find("X")!;
        Assert.Equal(new Vector2(5, 6), x.Transform.LocalPosition);
        var missing = x.GetComponent<MissingComponent>()!;
        Assert.Equal("Game.DeletedScript", missing.TypeName);
        var again = SceneSerializer.Serialize(scene);
        Assert.Contains("Game.DeletedScript", again);
        Assert.Contains("\"Health\": 3", again);
    }

    [Fact]
    public void Instantiate_copies_with_new_ids_and_remaps_internal_references()
    {
        var scene = new Scene();
        var outside = scene.CreateGameObject("Outside");
        var root = scene.CreateGameObject("Root");
        var child = scene.CreateGameObject("Child", root);
        var e = root.AddComponent<Everything>();
        e.Target = child;          // inside the copied tree → should point at the copy
        var e2 = child.AddComponent<Everything>();
        e2.Target = outside;       // outside the tree → should keep pointing at the original

        var copy = scene.Instantiate(root, new Vector2(50, 60));
        Assert.NotEqual(root.Id, copy.Id);
        var copyChild = copy.Transform.Children.Single().GameObject;
        Assert.NotSame(child, copyChild);
        Assert.Same(copyChild, copy.GetComponent<Everything>()!.Target);
        Assert.Same(outside, copyChild.GetComponent<Everything>()!.Target);
        Assert.Equal(new Vector2(50, 60), copy.Transform.Position);
    }

    [Fact]
    public void Instantiate_during_play_starts_the_copy()
    {
        LifecycleRecorder.Calls.Clear();
        var scene = new Scene();
        var template = scene.CreateGameObject("Template");
        template.Active = false;
        template.AddComponent<LifecycleRecorder>().Label = "t";
        var spawner = scene.CreateGameObject("Spawner").AddComponent<SpawnOnStart>();
        spawner.Template = template;

        scene.Play();
        scene.Update(0.016f);
        Assert.NotNull(spawner.Spawned);
        Assert.Empty(LifecycleRecorder.Calls); // copy is inactive like the template
        spawner.Spawned!.Active = true;
        scene.Update(0.016f);
        Assert.Equal(new[] { "t:Awake", "t:OnEnable", "t:Start", "t:Update" }, LifecycleRecorder.Calls);
    }

    [Theory]
    [InlineData("jumpSpeed", "Jump Speed")]
    [InlineData("_maxHP", "Max HP")]
    [InlineData("HTTPServer", "HTTP Server")]
    [InlineData("Level2Boss", "Level 2 Boss")]
    [InlineData("Rigidbody2D", "Rigidbody 2D")]
    public void Member_names_are_made_readable(string raw, string expected) =>
        Assert.Equal(expected, SerializedMember.Nicify(raw));
}
