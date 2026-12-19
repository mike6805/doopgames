using DoopGames.Assets;
using DoopGames.Behaviours;
using DoopGames.Editor.Scripting;
using DoopGames.Runtime;
using DoopGames.Serialization;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DoopGames.Editor;

public enum PlayState { Editing, Playing, Paused }
public enum TransformTool { Move, Rotate, Scale }
public enum TileTool { Paint, Erase, Rectangle, Pick }

/// <summary>The tile brush used to paint the selected Tilemap in the Scene view.</summary>
public sealed class TilePaintState
{
    /// <summary>While true, left clicks in the Scene view paint instead of selecting and moving.</summary>
    public bool Active;
    public TileTool Tool = TileTool.Paint;
    public int Tile;
}

/// <summary>Everything the editor panels share: the open project and scene, selection, undo and play mode.</summary>
public sealed class EditorContext : IDisposable
{
    private uint _editSessionItem;
    private string? _clipboard;

    public EditorContext(GraphicsDevice graphicsDevice, EditorSettings settings)
    {
        GraphicsDevice = graphicsDevice;
        Settings = settings;
    }

    public GraphicsDevice GraphicsDevice { get; }
    public EditorSettings Settings { get; }

    public DoopProject? Project { get; private set; }
    public AssetManager? Assets { get; private set; }
    public ScriptManager? Scripts { get; private set; }

    /// <summary>The scene being edited (what gets saved).</summary>
    public Scene? EditScene { get; private set; }
    /// <summary>Project-relative path of the scene file, or null if never saved.</summary>
    public string? ScenePath { get; private set; }
    public bool IsDirty { get; private set; }

    public GameRuntime? Runtime { get; private set; }
    public PlayState PlayState { get; private set; } = PlayState.Editing;
    public bool IsPlaying => PlayState != PlayState.Editing;

    /// <summary>The scene shown in the panels: the play copy while playing, otherwise the edit scene.</summary>
    public Scene? ActiveScene => IsPlaying ? Runtime?.Scene : EditScene;

    public GameObject? Selected { get; private set; }
    public TransformTool Tool { get; set; } = TransformTool.Move;
    public TilePaintState TilePaint { get; } = new();

    /// <summary>The tilemap being painted, or null when the Scene view should select and move objects.</summary>
    public Tilemap? PaintingTilemap =>
        TilePaint.Active && Selected is { IsDestroyed: false } go && go.GetComponent<Tilemap>() is { } map ? map : null;
    public UndoStack Undo { get; } = new();

    /// <summary>Set by panels to ask the app to focus a window next frame (e.g. "Game" on play).</summary>
    public string? FocusWindowRequest { get; set; }
    public event Action? ProjectOpened;
    public event Action? SceneOpened;

    // ---- project ----------------------------------------------------------------------

    public void OpenProject(string directory)
    {
        CloseProject();
        var project = DoopProject.Load(directory);
        Project = project;
        Assets = new AssetManager(GraphicsDevice, project.Directory);
        Scripts = new ScriptManager(project);
        Scripts.Reloading += OnScriptsReloading;
        Scripts.Reloaded += OnScriptsReloaded;
        Scripts.WriteIdeProject();
        Scripts.Recompile();

        Settings.AddRecent(project.Directory);
        if (File.Exists(project.ToFull(project.StartScene))) OpenScene(project.StartScene);
        else NewScene();
        Log.Info($"Opened project '{project.Name}' ({project.Directory})");
        ProjectOpened?.Invoke();
    }

    public void CreateProject(string directory, string name)
    {
        DoopProject.Create(directory, name);
        OpenProject(directory);
    }

    public void CloseProject()
    {
        if (IsPlaying) Stop();
        Scripts?.Dispose();
        Scripts = null;
        Assets?.Dispose();
        Assets = null;
        Project = null;
        EditScene = null;
        ScenePath = null;
        Selected = null;
        Undo.Clear();
    }

    // ---- scenes -----------------------------------------------------------------------

    public void NewScene()
    {
        if (IsPlaying) Stop();
        var scene = StarterScene.Create();
        scene.Name = "Untitled";
        SetEditScene(scene, null);
        IsDirty = true;
    }

    public void OpenScene(string relativePath)
    {
        if (Project == null) return;
        if (IsPlaying) Stop();
        try
        {
            var scene = SceneSerializer.Load(Project.ToFull(relativePath));
            SetEditScene(scene, relativePath);
            Log.Info($"Opened scene {relativePath}");
        }
        catch (Exception ex) { Log.Exception(ex, $"Opening {relativePath}"); }
    }

    public bool SaveScene()
    {
        if (EditScene == null || Project == null) return false;
        if (IsPlaying) { Log.Warn("Stop playing before saving - changes made during play are temporary."); return false; }
        if (ScenePath == null) return false; // caller shows "Save As"
        SaveSceneAs(ScenePath);
        return true;
    }

    public void SaveSceneAs(string relativePath)
    {
        if (EditScene == null || Project == null) return;
        if (!relativePath.EndsWith(".scene", StringComparison.OrdinalIgnoreCase)) relativePath += ".scene";
        EditScene.Name = Path.GetFileNameWithoutExtension(relativePath);
        SceneSerializer.Save(EditScene, Project.ToFull(relativePath));
        ScenePath = relativePath;
        IsDirty = false;
        Log.Info($"Saved {relativePath}");
    }

    private void SetEditScene(Scene scene, string? path)
    {
        scene.Assets = Assets;
        EditScene = scene;
        ScenePath = path;
        Selected = null;
        IsDirty = false;
        Undo.Clear();
        SceneOpened?.Invoke();
    }

    // ---- selection --------------------------------------------------------------------

    public void Select(GameObject? go)
    {
        var next = go is { IsDestroyed: false } ? go : null;
        if (next?.Id != Selected?.Id) TilePaint.Active = false;
        Selected = next;
    }

    // ---- undo -------------------------------------------------------------------------

    private UndoStack.Entry Capture(string label) =>
        new(label, SceneSerializer.Serialize(EditScene!), Selected?.Id);

    /// <summary>Call right before changing the edit scene. Ignored while playing (play changes are temporary anyway).</summary>
    public void RecordUndo(string label)
    {
        if (EditScene == null || IsPlaying) return;
        Undo.Push(Capture(label));
        IsDirty = true;
    }

    /// <summary>
    /// Like <see cref="RecordUndo"/>, but for ImGui widgets that change continuously while dragged:
    /// only the first change of each drag is recorded.
    /// </summary>
    public void RecordUndoForWidget(string label)
    {
        uint id = ImGui.GetItemID();
        bool active = ImGui.IsItemActive();
        if (active && id == _editSessionItem && id != 0) { IsDirty |= !IsPlaying; return; }
        RecordUndo(label);
        _editSessionItem = active ? id : 0;
    }

    /// <summary>Called by the app at the end of each frame.</summary>
    public void EndFrame()
    {
        if (!ImGui.IsAnyItemActive()) _editSessionItem = 0;
    }

    public void PerformUndo()
    {
        if (EditScene == null || IsPlaying) return;
        var e = Undo.Undo(Capture(""));
        if (e is { } entry) Restore(entry);
    }

    public void PerformRedo()
    {
        if (EditScene == null || IsPlaying) return;
        var e = Undo.Redo(Capture(""));
        if (e is { } entry) Restore(entry);
    }

    private void Restore(UndoStack.Entry entry)
    {
        var scene = SceneSerializer.Deserialize(entry.SceneJson);
        scene.Assets = Assets;
        EditScene = scene;
        Selected = entry.Selected is { } id ? scene.FindById(id) : null;
        IsDirty = true;
    }

    // ---- eject to script --------------------------------------------------------------

    /// <summary>
    /// Copies a built-in component's code into Scripts/ as <paramref name="className"/>, compiles it, and swaps it in
    /// for the built-in on <paramref name="target"/>, keeping its settings. Returns the new file's path, or null.
    /// </summary>
    public string? EjectComponent(Type type, string className, GameObject target)
    {
        if (Project == null || Scripts == null || EditScene == null) return null;
        if (IsPlaying) { Log.Warn("Stop playing before ejecting a component."); return null; }
        className = new string(className.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        if (className.Length == 0 || char.IsDigit(className[0])) { Log.Error("Pick a class name made of letters and digits, starting with a letter."); return null; }
        if (className == type.Name || ComponentTypes.Resolve(className) != null)
        {
            Log.Error($"There's already a component called {className}. Pick another name.");
            return null;
        }
        var path = Path.Combine(Project.ScriptsDirectory, className + ".cs");
        if (File.Exists(path)) { Log.Error($"{Project.ToRelative(path)} already exists. Pick another name."); return null; }

        Directory.CreateDirectory(Project.ScriptsDirectory);
        File.WriteAllText(path, Scripting.ComponentEjector.MakeScript(type, className));
        var targetId = target.Id;
        if (!Scripts.Recompile() || ComponentTypes.Resolve(className) is not { } newType)
        {
            Log.Error($"The ejected script didn't compile, so '{target.Name}' still uses the built-in {type.Name}. Fix or delete {Project.ToRelative(path)}.");
            return path;
        }

        // Recompiling reloaded the scene, so look the object up again.
        var go = EditScene.FindById(targetId);
        if (go == null) return path;
        RecordUndo($"Eject {SerializedMember.Nicify(type.Name)}");
        foreach (var old in go.Components.Where(c => c.GetType() == type).ToList())
        {
            int index = go.Components.ToList().IndexOf(old);
            var copy = go.AddComponent(newType);
            foreach (var m in SerializedMember.For(type))
            {
                var target2 = SerializedMember.For(newType).FirstOrDefault(n => n.Name == m.Name && n.Type == m.Type);
                if (target2 == null) continue;
                try { target2.SetValue(copy, m.GetValue(old)); }
                catch (Exception ex) { Log.Warn($"Couldn't copy {m.Name}: {ex.Message}"); }
            }
            copy.Enabled = old.Enabled;
            go.RemoveComponentImmediate(old);
            go.MoveComponent(copy, index);
        }
        Log.Info($"Ejected {SerializedMember.Nicify(type.Name)} to {Project.ToRelative(path)}. '{go.Name}' now uses {className}; " +
                 "other objects keep the built-in. Edit the file and save: it recompiles automatically.");
        return path;
    }

    // ---- scripts reload ---------------------------------------------------------------

    private string? _reloadSnapshot;

    private void OnScriptsReloading()
    {
        if (EditScene != null) _reloadSnapshot = SceneSerializer.Serialize(EditScene);
    }

    private void OnScriptsReloaded()
    {
        if (_reloadSnapshot == null || EditScene == null) return;
        var selected = Selected?.Id;
        var scene = SceneSerializer.Deserialize(_reloadSnapshot);
        scene.Assets = Assets;
        bool dirty = IsDirty;
        var path = ScenePath;
        EditScene = scene;
        ScenePath = path;
        IsDirty = dirty;
        Selected = selected is { } id ? scene.FindById(id) : null;
        _reloadSnapshot = null;
    }

    // ---- play mode --------------------------------------------------------------------

    public void Play()
    {
        if (EditScene == null || Assets == null || IsPlaying) return;
        if (Scripts is { PendingChanges: true }) Scripts.Recompile();
        if (Scripts is { HasErrors: true })
            Log.Warn("Playing with the last version of your scripts that compiled - fix the errors in the Console to use the new code.");

        var selected = Selected?.Id;
        var snapshot = SceneSerializer.Serialize(EditScene);
        var playScene = SceneSerializer.Deserialize(snapshot);
        Runtime = new GameRuntime(GraphicsDevice, Assets, Project);
        Runtime.SceneStarted += s => { if (Selected?.Scene != s) Selected = null; TimelineCursor = null; };
        if (Settings.RewindSeconds > 0) Runtime.Recorder = new SnapshotRecorder((int)(Settings.RewindSeconds * 60));
        TimelineCursor = null;
        Input.Reset();
        Runtime.Start(playScene, ScenePath);
        PlayState = PlayState.Playing;
        Selected = selected is { } id ? playScene.FindById(id) : null;
        FocusWindowRequest = "Game";
    }

    public void TogglePause()
    {
        if (Runtime == null) return;
        PlayState = PlayState == PlayState.Paused ? PlayState.Playing : PlayState.Paused;
        Runtime.Paused = PlayState == PlayState.Paused;
        if (PlayState == PlayState.Playing) BranchTimeline();
    }

    // ---- rewind timeline --------------------------------------------------------------

    /// <summary>The recorded frame being shown while rewound, or null when at the live end of the recording.</summary>
    public int? TimelineCursor { get; private set; }

    public SnapshotRecorder? Recorder => Runtime?.Recorder;

    /// <summary>Pauses and shows recorded frame <paramref name="index"/> (0 = oldest kept).</summary>
    public void ScrubTo(int index)
    {
        if (Runtime?.Scene is not { } scene || Recorder is not { Count: > 0 } rec) return;
        if (PlayState == PlayState.Playing) { PlayState = PlayState.Paused; Runtime.Paused = true; }
        index = Math.Clamp(index, 0, rec.Count - 1);
        if (index == TimelineCursor) return;
        scene.RestoreSnapshot(rec[index]);
        TimelineCursor = index == rec.Count - 1 ? null : index;
    }

    public void StepBack()
    {
        if (Recorder is not { Count: > 0 } rec) return;
        ScrubTo((TimelineCursor ?? rec.Count - 1) - 1);
    }

    /// <summary>Runs one frame from where the timeline is. If rewound, the recorded future is replaced.</summary>
    public void StepForward(Vector2 viewportSize)
    {
        if (Runtime == null) return;
        if (PlayState == PlayState.Playing) { PlayState = PlayState.Paused; Runtime.Paused = true; }
        BranchTimeline();
        Runtime.Step(viewportSize);
    }

    /// <summary>Continuing from a rewound frame starts a new future: forget the old one.</summary>
    private void BranchTimeline()
    {
        if (TimelineCursor is { } c) Recorder?.TruncateAfter(c);
        TimelineCursor = null;
    }

    public void Stop()
    {
        if (!IsPlaying) return;
        var selected = Selected?.Id;
        Runtime?.Dispose();
        Runtime = null;
        TimelineCursor = null;
        PlayState = PlayState.Editing;
        Input.Reset();
        Time.TimeScale = 1;
        Selected = selected is { } id ? EditScene?.FindById(id) : null;
        FocusWindowRequest = "Scene";
    }

    // ---- object operations ------------------------------------------------------------

    public enum NewObjectKind { Empty, Sprite, Text, Tilemap, Rectangle, Circle, Camera, PhysicsBox, PhysicsCircle, Player, StaticWall, Trigger }

    public GameObject? CreateObject(NewObjectKind kind, Vector2? position = null, GameObject? parent = null)
    {
        var scene = ActiveScene;
        if (scene == null) return null;
        RecordUndo($"Create {kind}");
        var name = kind switch
        {
            NewObjectKind.Empty => "GameObject",
            NewObjectKind.PhysicsBox => "Box",
            NewObjectKind.PhysicsCircle => "Ball",
            NewObjectKind.StaticWall => "Wall",
            _ => kind.ToString(),
        };
        var go = scene.CreateGameObject(UniqueName(scene, name), parent);
        if (position.HasValue) go.Transform.Position = position.Value;
        var palette = new[] { new Color(255, 180, 60), new Color(90, 170, 255), new Color(240, 90, 120), new Color(120, 220, 140), new Color(190, 140, 255) };
        var color = palette[scene.AllObjects.Count % palette.Length];

        switch (kind)
        {
            case NewObjectKind.Sprite:
                go.AddComponent<SpriteRenderer>();
                break;
            case NewObjectKind.Tilemap:
                go.AddComponent<Tilemap>();
                go.AddComponent<TilemapCollider2D>();
                break;
            case NewObjectKind.Text:
                go.AddComponent<TextRenderer>().SortingLayer = 20;
                break;
            case NewObjectKind.Rectangle:
                go.AddComponent<ShapeRenderer>().Color = color;
                break;
            case NewObjectKind.Circle:
                var c = go.AddComponent<ShapeRenderer>();
                c.Shape = ShapeType.Circle;
                c.Color = color;
                break;
            case NewObjectKind.Camera:
                go.AddComponent<Camera>();
                break;
            case NewObjectKind.PhysicsBox:
                go.AddComponent<ShapeRenderer>().Color = color;
                go.AddComponent<Rigidbody2D>();
                go.AddComponent<BoxCollider2D>();
                break;
            case NewObjectKind.PhysicsCircle:
                var ball = go.AddComponent<ShapeRenderer>();
                ball.Shape = ShapeType.Circle;
                ball.Color = color;
                go.AddComponent<Rigidbody2D>();
                var cc = go.AddComponent<CircleCollider2D>();
                cc.Bounciness = 0.5f;
                break;
            case NewObjectKind.StaticWall:
                var wall = go.AddComponent<ShapeRenderer>();
                wall.Size = new Vector2(320, 32);
                wall.Color = new Color(110, 110, 130);
                go.AddComponent<BoxCollider2D>().Size = wall.Size;
                break;
            case NewObjectKind.Trigger:
                go.AddComponent<BoxCollider2D>().IsTrigger = true;
                break;
            case NewObjectKind.Player:
                go.Tag = "Player";
                var body = go.AddComponent<ShapeRenderer>();
                body.Color = new Color(255, 180, 60);
                body.Size = new Vector2(48, 48);
                go.AddComponent<BoxCollider2D>().Size = body.Size;
                go.AddComponent<PlatformerController>();
                break;
        }
        Select(go);
        return go;
    }

    /// <summary>Creates a sprite object for a dropped image file.</summary>
    public GameObject? CreateSprite(string texturePath, Vector2 position)
    {
        var scene = ActiveScene;
        if (scene == null) return null;
        RecordUndo("Create Sprite");
        var go = scene.CreateGameObject(UniqueName(scene, Path.GetFileNameWithoutExtension(texturePath)));
        go.Transform.Position = position;
        go.AddComponent<SpriteRenderer>().Texture = texturePath;
        Select(go);
        return go;
    }

    public GameObject? InstantiatePrefab(string prefabPath, Vector2 position)
    {
        var scene = ActiveScene;
        if (scene == null) return null;
        RecordUndo("Instantiate Prefab");
        try
        {
            var go = scene.InstantiatePrefab(prefabPath, position);
            Select(go);
            return go;
        }
        catch (Exception ex) { Log.Exception(ex, $"Instantiating {prefabPath}"); return null; }
    }

    public void SavePrefab(GameObject go, string relativePath)
    {
        if (Project == null) return;
        if (!relativePath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) relativePath += ".prefab";
        var full = Project.ToFull(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, SceneSerializer.SerializeObjects(new[] { go }));
        Log.Info($"Saved prefab {relativePath}");
    }

    public void DeleteSelected()
    {
        if (Selected == null || ActiveScene == null) return;
        RecordUndo($"Delete {Selected.Name}");
        ActiveScene.DestroyImmediate(Selected);
        Selected = null;
    }

    public void DuplicateSelected()
    {
        if (Selected == null || ActiveScene == null) return;
        RecordUndo($"Duplicate {Selected.Name}");
        var copy = ActiveScene.Instantiate(Selected);
        copy.Name = UniqueName(ActiveScene, Selected.Name);
        copy.Transform.Position += new Vector2(16, 16);
        // Keep the copy right after the original in the hierarchy.
        if (copy.Parent == null) ActiveScene.SetRootIndex(copy, ActiveScene.RootIndexOf(Selected) + 1);
        else copy.Transform.SetParent(copy.Parent.Transform, true, Selected.Transform.GetSiblingIndex() + 1);
        Select(copy);
    }

    public void CopySelected()
    {
        if (Selected != null) _clipboard = SceneSerializer.SerializeObjects(new[] { Selected });
    }

    public void Paste()
    {
        if (_clipboard == null || ActiveScene == null) return;
        RecordUndo("Paste");
        try
        {
            var pasted = SceneSerializer.DeserializeObjects(_clipboard, ActiveScene, newIds: true);
            if (pasted.Count > 0) Select(pasted[0]);
        }
        catch (Exception ex) { Log.Exception(ex, "Paste"); }
    }

    public bool CanPaste => _clipboard != null;

    public static string UniqueName(Scene scene, string baseName)
    {
        if (scene.Find(baseName) == null) return baseName;
        var stem = System.Text.RegularExpressions.Regex.Replace(baseName, @" \(\d+\)$", "");
        for (int i = 1; ; i++)
        {
            var candidate = $"{stem} ({i})";
            if (scene.Find(candidate) == null) return candidate;
        }
    }

    public void Dispose() => CloseProject();
}
