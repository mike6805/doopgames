using System.Text.Json;
using System.Text.Json.Serialization;

namespace DoopGames.Runtime;

/// <summary>
/// A game project: a folder containing <c>project.doop</c>, plus Assets/, Scenes/ and Scripts/ folders.
/// </summary>
public sealed class DoopProject
{
    public const string FileName = "project.doop";
    public const string ScriptsAssemblyName = "DoopScripts";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() } };

    public string Name { get; set; } = "My Game";
    /// <summary>The scene the game opens with, relative to the project folder.</summary>
    public string StartScene { get; set; } = "Scenes/Main.scene";
    public int WindowWidth { get; set; } = 1280;
    public int WindowHeight { get; set; } = 720;
    public bool Fullscreen { get; set; }
    public bool AllowResize { get; set; } = true;
    public bool VSync { get; set; } = true;
    /// <summary>
    /// Keep the shape of WindowWidth x WindowHeight on any screen, with black bars where it doesn't fill
    /// (what the editor's Game view shows). Off: wider or taller screens show more of the world.
    /// </summary>
    public bool KeepAspectRatio { get; set; } = true;
    /// <summary>Smooth the edges of shapes and rotated sprites (4x multisampling). Turn off for strictly crisp pixel art.</summary>
    public bool Antialiasing { get; set; } = true;
    /// <summary>
    /// Run all game logic in fixed steps (see <see cref="Scene.FixedTimestep"/>): the same result at any frame rate,
    /// with smooth drawing in between. On for new projects.
    /// </summary>
    public bool FixedTimestep { get; set; }
    /// <summary>Steps per second with a fixed timestep (60 is usual; fighting games often use exactly 60).</summary>
    public int StepsPerSecond { get; set; } = 60;
    /// <summary>Let players switch fullscreen on and off with F11 or Alt+Enter.</summary>
    public bool AllowFullscreenToggle { get; set; } = true;
    /// <summary>Hide the mouse pointer in fullscreen (turn off for games played with the mouse).</summary>
    public bool HideMouseInFullscreen { get; set; } = true;
    /// <summary>Use crisp nearest-neighbour sampling for pixel art.</summary>
    public bool PixelArt { get; set; }
    /// <summary>Show collider outlines and other gizmos in the running game (for debugging).</summary>
    public bool ShowGizmosInGame { get; set; }
    /// <summary>Store identity and artwork for Xbox (PC and console) builds.</summary>
    public XboxSettings Xbox { get; set; } = new();

    [JsonIgnore] public string Directory { get; private set; } = "";
    [JsonIgnore] public string FilePath => Path.Combine(Directory, FileName);
    [JsonIgnore] public string AssetsDirectory => Path.Combine(Directory, "Assets");
    [JsonIgnore] public string ScenesDirectory => Path.Combine(Directory, "Scenes");
    [JsonIgnore] public string ScriptsDirectory => Path.Combine(Directory, "Scripts");
    /// <summary>Generated files (compiled scripts). Safe to delete.</summary>
    [JsonIgnore] public string LibraryDirectory => Path.Combine(Directory, "Library");
    [JsonIgnore] public string ScriptsAssemblyPath => Path.Combine(LibraryDirectory, ScriptsAssemblyName + ".dll");

    /// <summary>
    /// True for paths (relative to the project) inside generated folders: Library, Builds, bin and obj.
    /// These hold copies and build output, so the editor doesn't list their scenes or assets.
    /// </summary>
    public static bool IsGeneratedPath(string relativePath)
    {
        var top = relativePath.Replace('\\', '/').Split('/')[0];
        return top is "Library" or "Builds" or "bin" or "obj";
    }

    public static bool IsProjectDirectory(string dir) => File.Exists(Path.Combine(dir, FileName));

    public static DoopProject Load(string directoryOrFile)
    {
        var dir = File.Exists(directoryOrFile) ? Path.GetDirectoryName(Path.GetFullPath(directoryOrFile))! : Path.GetFullPath(directoryOrFile);
        var file = Path.Combine(dir, FileName);
        if (!File.Exists(file)) throw new FileNotFoundException($"No {FileName} in {dir}", file);
        var project = JsonSerializer.Deserialize<DoopProject>(File.ReadAllText(file), Json) ?? new DoopProject();
        project.Directory = dir;
        return project;
    }

    public void Save()
    {
        System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }

    /// <summary>Creates a new project folder with a starter scene (camera + ground + player).</summary>
    public static DoopProject Create(string directory, string name)
    {
        directory = Path.GetFullPath(directory);
        if (IsProjectDirectory(directory)) throw new InvalidOperationException("There is already a project in that folder.");
        var project = new DoopProject { Name = name, Directory = directory, FixedTimestep = true };
        System.IO.Directory.CreateDirectory(project.AssetsDirectory);
        System.IO.Directory.CreateDirectory(project.ScenesDirectory);
        System.IO.Directory.CreateDirectory(project.ScriptsDirectory);
        project.Save();

        File.WriteAllText(Path.Combine(directory, ".gitignore"), "Library/\nBuilds/\nbin/\nobj/\n*.Scripts.csproj\n");
        Serialization.SceneSerializer.Save(StarterScene.Create(), Path.Combine(directory, project.StartScene));
        return project;
    }

    public string ToRelative(string fullPath) => Path.GetRelativePath(Directory, fullPath).Replace('\\', '/');
    public string ToFull(string relativePath) => Path.GetFullPath(Path.Combine(Directory, relativePath));
}

/// <summary>The scene a new project starts with.</summary>
public static class StarterScene
{
    public static Scene Create()
    {
        var scene = new Scene("Main");
        var cam = scene.CreateGameObject("Main Camera");
        cam.AddComponent<Camera>();

        var ground = scene.CreateGameObject("Ground");
        ground.Transform.Position = new Microsoft.Xna.Framework.Vector2(0, 250);
        var gr = ground.AddComponent<ShapeRenderer>();
        gr.Size = new Microsoft.Xna.Framework.Vector2(1000, 40);
        gr.Color = new Microsoft.Xna.Framework.Color(90, 200, 120);
        ground.AddComponent<BoxCollider2D>().Size = gr.Size;

        var player = scene.CreateGameObject("Player");
        player.Tag = "Player";
        var pr = player.AddComponent<ShapeRenderer>();
        pr.Color = new Microsoft.Xna.Framework.Color(255, 180, 60);
        pr.Size = new Microsoft.Xna.Framework.Vector2(48, 48);
        player.AddComponent<BoxCollider2D>().Size = pr.Size;
        player.AddComponent<Behaviours.PlatformerController>();
        return scene;
    }
}
