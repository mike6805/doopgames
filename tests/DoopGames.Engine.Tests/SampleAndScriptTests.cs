using DoopGames;
using DoopGames.Editor;
using DoopGames.Editor.Scripting;
using DoopGames.Runtime;
using DoopGames.Serialization;
using Microsoft.Xna.Framework;

namespace DoopGames.Tests;

[Collection("Engine")]
public class SampleAndScriptTests
{
    private static string SampleDir
    {
        get
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                var p = Path.Combine(d.FullName, "samples", "Platformer");
                if (Directory.Exists(p)) return p;
            }
            throw new DirectoryNotFoundException("samples/Platformer");
        }
    }

    [Fact]
    public void Script_errors_report_file_and_line()
    {
        var result = ScriptCompiler.Compile(new[] { ("Broken.cs", "public class Broken : Component\n{\n    public void Update() { int x = \"no\"; }\n}\n") });
        Assert.False(result.Success);
        var err = Assert.Single(result.Errors, e => !e.IsWarning);
        Assert.Equal("Broken.cs", err.File);
        Assert.Equal(3, err.Line);
    }

    [Fact]
    public void Script_template_compiles_into_a_usable_component()
    {
        var result = ScriptCompiler.Compile(new[] { ("Mover.cs", ScriptManager.ScriptTemplate("Mover")) }, "TemplateTest");
        Assert.True(result.Success, string.Join("\n", result.Errors));
        var asm = System.Reflection.Assembly.Load(result.Assembly!);
        ComponentTypes.Register(asm);
        try
        {
            var type = ComponentTypes.Resolve("Mover");
            Assert.NotNull(type);
            var members = SerializedMember.For(type!);
            Assert.Contains(members, m => m.Name == "Speed");
            Assert.StartsWith("Scripts/", ComponentTypes.MenuPath(type!));
        }
        finally { ComponentTypes.Unregister(asm); }
    }

    [Fact]
    public void Sample_project_compiles_loads_and_plays()
    {
        var project = DoopProject.Load(SampleDir);
        var result = ScriptCompiler.Compile(project.ScriptsDirectory, "SampleScriptsTest");
        Assert.True(result.Success, string.Join("\n", result.Errors));
        var asm = System.Reflection.Assembly.Load(result.Assembly!);
        ComponentTypes.Register(asm);
        try
        {
            var scene = SceneSerializer.Load(project.ToFull(project.StartScene));
            var missing = scene.AllObjects.SelectMany(o => o.GetComponents<MissingComponent>()).Select(m => m.TypeName).ToList();
            Assert.Empty(missing);

            var player = scene.Find("Player")!;
            var follow = scene.Find("Main Camera")!.GetComponent<Behaviours.CameraFollow>()!;
            Assert.Same(player, follow.Target); // reference by id survived

            int errorsBefore = Log.Entries.Count(e => e.Level == LogLevel.Error);
            scene.Play();
            for (int i = 0; i < 180; i++) scene.Update(1 / 60f);

            Assert.Equal(errorsBefore, Log.Entries.Count(e => e.Level == LogLevel.Error));
            // Player starts at y=200 and should come to rest on the western ground (top at y=300).
            Assert.InRange(player.Transform.Position.Y, 270, 282);
            Assert.True(player.GetComponent<Behaviours.PlatformerController>()!.IsGrounded);
            // The camera followed the player.
            Assert.True(Vector2.Distance(follow.Transform.Position, player.Transform.Position + follow.Offset) < 200);
            // The HUD text (a component reference) was found and filled in.
            var scoreText = scene.Find("Score Text")!.GetComponent<TextRenderer>()!;
            Assert.Equal("Coins: 0/6", scoreText.Text);
            // Touching a coin collects it and updates the HUD.
            var coin = scene.Find("Coin 1")!;
            player.Transform.Position = coin.Transform.Position;
            for (int i = 0; i < 5; i++) scene.Update(1 / 60f);
            Assert.True(coin.IsDestroyed);
            Assert.Equal("Coins: 1/6", scoreText.Text);
            scene.Stop();
        }
        finally { ComponentTypes.Unregister(asm); }
    }

    [Fact]
    public void Undo_stack_restores_in_order()
    {
        var undo = new UndoStack();
        undo.Push(new UndoStack.Entry("a", "state0", null));
        undo.Push(new UndoStack.Entry("b", "state1", null));
        var e = undo.Undo(new UndoStack.Entry("", "state2", null))!.Value;
        Assert.Equal("state1", e.SceneJson);
        Assert.Equal("b", undo.RedoLabel);
        var r = undo.Redo(new UndoStack.Entry("", "state1", null))!.Value;
        Assert.Equal("state2", r.SceneJson);
        undo.Push(new UndoStack.Entry("c", "x", null));
        Assert.False(undo.CanRedo);
    }

    [Fact]
    public void New_project_has_a_playable_starter_scene()
    {
        var dir = Path.Combine(Path.GetTempPath(), "doop-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = DoopProject.Create(dir, "Test Game");
            Assert.True(DoopProject.IsProjectDirectory(dir));
            var scene = SceneSerializer.Load(project.ToFull(project.StartScene));
            Assert.NotNull(Camera.FindMain(scene));
            Assert.NotNull(scene.FindWithTag("Player"));
            Assert.Equal("Test Game", DoopProject.Load(dir).Name);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
