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
            using var assets = new DoopGames.Assets.AssetManager(null, project.Directory); // files only, no graphics
            scene.Assets = assets;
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
            // The Music Player started the theme.
            Assert.Equal("Assets/Music/theme.ogg", DoopGames.Audio.Music.Current);
            // The hero's Animator loaded its controller and settled into Idle once landed.
            var heroAnim = player.GetComponent<Animator>()!;
            Assert.Equal("Idle", heroAnim.CurrentState);
            // Standing still, it stays in Idle rather than flickering between states.
            var changes = new List<string>();
            heroAnim.StateChanged += (from, to) => changes.Add($"{from}->{to}");
            for (int i = 0; i < 60; i++) scene.Update(1 / 60f);
            Assert.Empty(changes);
            Assert.True(heroAnim.NormalizedTime > 0.9f, $"Idle should keep playing, time was {heroAnim.NormalizedTime}");
            // Run's footstep events play sounds; with or without an audio device, nothing errors.
            var fired = new List<string>();
            heroAnim.EventFired += e => fired.Add($"{e.Function}:{e.Argument}");
            player.GetComponent<Behaviours.PlatformerController>()!.Enabled = false; // it would set Speed back to 0
            heroAnim.SetFloat("Speed", 300);
            for (int i = 0; i < 20; i++) scene.Update(1 / 60f);
            Assert.Equal("Run", heroAnim.CurrentState);
            Assert.Contains("PlaySound:Assets/Sounds/step.wav", fired);
            Assert.True(errorsBefore == Log.Entries.Count(e => e.Level == LogLevel.Error),
                string.Join("\n", Log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message)));
            // The camera followed the player.
            Assert.True(Vector2.Distance(follow.Transform.Position, player.Transform.Position + follow.Offset) < 200);
            // The HUD text (a component reference) was found and filled in.
            var scoreText = scene.Find("Score Text")!.GetComponent<TextRenderer>()!;
            Assert.Equal("Coins: 0/6", scoreText.Text);
            // Touching a coin collects it and updates the HUD.
            var coin = scene.Find("Coin 1")!;
            var beforeCoin = scene.CaptureSnapshot();
            player.Transform.Position = coin.Transform.Position;
            for (int i = 0; i < 5; i++) scene.Update(1 / 60f);
            Assert.True(coin.IsDestroyed);
            Assert.Equal("Coins: 1/6", scoreText.Text);

            // Rewinding puts the coin, the score and the HUD back.
            scene.RestoreSnapshot(beforeCoin);
            Assert.False(coin.IsDestroyed);
            Assert.Equal("Coins: 0/6", scoreText.Text);
            var gm = scene.AllObjects.SelectMany(o => o.Components).First(c => c.GetType().Name == "GameManager");
            Assert.Equal(0, (int)gm.GetType().GetProperty("Score")!.GetValue(gm)!);

            // Recording every frame is cheap enough for the editor.
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 100; i++) scene.CaptureSnapshot();
            var perFrame = sw.Elapsed.TotalMilliseconds / 100;
            Console.WriteLine($"Snapshot of the sample: {perFrame:0.###} ms, {beforeCoin.ValueCount} values");
            Assert.True(perFrame < 4, $"snapshot took {perFrame} ms");
            scene.Stop();
        }
        finally
        {
            ComponentTypes.Unregister(asm);
            DoopGames.Audio.Music.StopAll();
            DoopGames.Audio.Music.Assets = null;
        }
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

[Collection("Engine")]
public class BuildTests
{
    private static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DoopGames.sln"))) dir = dir.Parent;
            return dir!.FullName;
        }
    }

    [Fact]
    public void Build_game_makes_a_standalone_folder()
    {
        var config = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}") ? "Release" : "Debug";
        var player = Path.Combine(RepoRoot, "src", "DoopGames.Editor", "bin", config, "net10.0", "Player");
        Assert.True(File.Exists(Path.Combine(player, "DoopPlayer.dll")), "The editor build should bundle the player in " + player);

        // Build a copy of the sample so nothing is written into the repository.
        var temp = Path.Combine(Path.GetTempPath(), "doop-build-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var projectDir = Path.Combine(temp, "Platformer");
            foreach (var f in Directory.EnumerateFiles(Path.Combine(RepoRoot, "samples", "Platformer"), "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(Path.Combine(RepoRoot, "samples", "Platformer"), f);
                if (DoopProject.IsGeneratedPath(rel)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(projectDir, rel))!);
                File.Copy(f, Path.Combine(projectDir, rel));
            }
            File.WriteAllText(Path.Combine(projectDir, "Platformer.Scripts.csproj"), "<Project />"); // IDE file: not shipped
            var project = DoopProject.Load(projectDir);
            var output = DoopGames.Editor.Building.GameBuilder.DefaultOutputDirectory(project);

            var result = DoopGames.Editor.Building.GameBuilder.Build(project, output, player);
            Assert.True(result.Success, result.Message);
            Assert.True(File.Exists(result.Executable), result.Executable);
            Assert.StartsWith("Platformer Sample", Path.GetFileName(result.Executable));
            Assert.True(File.Exists(Path.Combine(output, "DoopPlayer.dll")));
            Assert.True(File.Exists(Path.Combine(output, "game", "project.doop")));
            Assert.True(File.Exists(Path.Combine(output, "game", "Scenes", "Main.scene")));
            Assert.True(File.Exists(Path.Combine(output, "game", "Library", "DoopScripts.dll")));
            Assert.False(Directory.Exists(Path.Combine(output, "game", "Builds")));
            Assert.Empty(Directory.GetFiles(Path.Combine(output, "game"), "*.csproj"));

            // Building again replaces the earlier build.
            Assert.True(DoopGames.Editor.Building.GameBuilder.Build(project, output, player).Success);

            // A non-empty folder that isn't a build is never overwritten.
            var other = Path.Combine(temp, "Precious");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "notes.txt"), "keep me");
            Assert.False(DoopGames.Editor.Building.GameBuilder.Build(project, other, player).Success);
            Assert.True(File.Exists(Path.Combine(other, "notes.txt")));

            // Broken scripts stop the build.
            File.WriteAllText(Path.Combine(projectDir, "Scripts", "Broken.cs"), "public class Broken : Component { void X() { nope(); } }");
            var broken = DoopGames.Editor.Building.GameBuilder.Build(project, output, player);
            Assert.False(broken.Success);
            Assert.Contains("Broken.cs", broken.Message);
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { }
        }
    }

    [Theory]
    [InlineData("My Game", "My Game")]
    [InlineData("Level: 2?", "Level 2")]
    [InlineData("...", "Game")]
    public void Build_names_are_safe_file_names(string name, string expected) =>
        Assert.Equal(expected, DoopGames.Editor.Building.GameBuilder.SafeFileName(name));
}

[Collection("Engine")]
public class EjectTests
{
    public static IEnumerable<object[]> EjectableTypes() =>
        ComponentTypes.All.Where(DoopGames.Editor.Scripting.ComponentEjector.CanEject).Select(t => new object[] { t.FullName! });

    [Fact]
    public void The_built_in_behaviours_can_be_ejected()
    {
        var names = ComponentTypes.All.Where(DoopGames.Editor.Scripting.ComponentEjector.CanEject).Select(t => t.Name).ToList();
        Assert.Contains("PlatformerController", names);
        Assert.Contains("CameraFollow", names);
        Assert.Contains("SpriteAnimator", names);
        Assert.DoesNotContain("Rigidbody2D", names);
    }

    [Theory]
    [MemberData(nameof(EjectableTypes))]
    public void Ejected_scripts_compile_and_keep_every_setting(string typeName)
    {
        var type = ComponentTypes.All.First(t => t.FullName == typeName);
        var newName = "My" + type.Name;
        var source = DoopGames.Editor.Scripting.ComponentEjector.MakeScript(type, newName);
        Assert.Contains($"class {newName}", source);
        Assert.DoesNotContain("AddComponentMenu", source);
        Assert.DoesNotContain("namespace", source);

        var result = ScriptCompiler.Compile(new[] { ($"{newName}.cs", source) }, "EjectTest" + type.Name);
        Assert.True(result.Success, string.Join("\n", result.Errors) + "\n\n" + source);
        Assert.Empty(result.Errors); // not even warnings
        var ejected = System.Reflection.Assembly.Load(result.Assembly!).GetType(newName)!;
        Assert.True(typeof(Component).IsAssignableFrom(ejected));
        // Same saved fields, so swapping the component keeps the object's settings.
        Assert.Equal(SerializedMember.For(type).Select(m => m.Name + ":" + m.Type), SerializedMember.For(ejected).Select(m => m.Name + ":" + m.Type));
    }
}

[Collection("Engine")]
public class ScriptReferenceTests
{
    [Fact]
    public void Scripts_can_use_the_font_library_but_not_the_editors_libraries()
    {
        var fonts = ScriptCompiler.Compile(new[] { ("Fonts.cs", """
            using FontStashSharp;
            public class BigText : Component
            {
                public float Size = 48;
                public float Width(string text) =>
                    Scene.Assets.GetFont("").GetFont(Size).MeasureString(text).X;
            }
            """) }, "FontScriptTest");
        Assert.True(fonts.Success, string.Join("\n", fonts.Errors));

        var editorOnly = ScriptCompiler.Compile(new[] { ("Gui.cs", """
            public class UsesImGui : Component
            {
                public override void Update() => ImGuiNET.ImGui.Text("hi");
            }
            """) }, "ImGuiScriptTest");
        Assert.False(editorOnly.Success); // the built game wouldn't have ImGui
    }
}
