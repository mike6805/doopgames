# doopGames

A 2D WYSIWYG game engine for C#, built on existing, proven libraries:

| Job | Library |
|---|---|
| Rendering, input, audio, windows | [MonoGame](https://monogame.net) 3.8 (DesktopGL) |
| Physics and collision | [Aether.Physics2D](https://github.com/nkast/Aether.Physics2D) (a C# port of Box2D) |
| Text | [FontStashSharp](https://github.com/FontStashSharp/FontStashSharp), with DejaVu Sans built in |
| Editor GUI | [Dear ImGui](https://github.com/ocornut/imgui) via [ImGui.NET](https://github.com/ImGuiNET/ImGui.NET) |
| Script hot-reload | [Roslyn](https://github.com/dotnet/roslyn) |

doopGames adds the part those libraries leave to you: a **GameObject + Component** model, scenes and prefabs saved as JSON, and a visual editor around them.

## Quick start

### Use it

Download the zip for your system from the repository's **Releases** page, unzip it, and double-click:

| System | Open |
|---|---|
| Windows | `doopGames.exe` |
| macOS | `doopGames.app` (the first time, right-click it and choose **Open**: it isn't signed by an Apple developer account yet) |
| Linux | `doopGames` |

Nothing else needs installing: .NET is included. The welcome screen lets you create a project, open one, or open the **Platformer** sample. Games you build from it are self-contained too.

### Make the downloads

```bash
./build/publish.sh win-x64
```

Use `osx-arm64` (Apple silicon), `osx-x64` (Intel Macs) or `linux-x64` for the other systems. The result is a ready-to-run folder and a zip in `dist/`. Any system can build for any other with the .NET 10 SDK. Mac apps should be built on a Mac, so they get signed and open on Apple silicon.

The **Release** workflow in `.github/workflows` does this for all four. Run it from the Actions tab, or push a tag such as `v0.2.0` to publish a GitHub release with the zips.

### Work on the engine

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet run --project src/DoopGames.Editor
```

To open the sample directly:

```bash
dotnet run --project src/DoopGames.Editor -- samples/Platformer
```

Run the tests:

```bash
dotnet test
```

## The editor

```
┌ File  Edit  GameObject  Scripts  Window  Help        [Play] [Pause] [Step] ┐
├────────────┬───────────────────────────────────────────┬───────────────────┤
│ Hierarchy  │  Scene | Game                             │ Inspector         │
│            │                                           │                   │
│ objects in │  edit the level visually / play it        │ components of the │
│ the scene, │                                           │ selected object   │
│ drag to    ├───────────────────────────────────────────┤ + Add Component   │
│ parent     │  Assets | Console                         │                   │
└────────────┴───────────────────────────────────────────┴───────────────────┘
```

- **Scene view**: right- or middle-drag to pan, use the wheel to zoom, click to select, and drag to move. Use the move/rotate/scale handles (`W` / `E` / `R`). Press `F` to frame the selection. Turn on **Snap** for grid snapping, or hold Ctrl to toggle it while dragging.
- **Game view**: shows the game through the main camera. Press **Play**, then click the Game view to give the game keyboard input. **Stop** restores the scene to its state before Play.
- **Rewind timeline**: while playing, the last 10 seconds are recorded. Drag the timeline next to Play/Pause/Step to go back in time; this pauses the game. Positions, physics, animations, scores and private script variables all rewind, and destroyed objects come back. Inspect or change anything in the Inspector, then press **Resume** or **Step** to carry on from that moment. Mark a field `[DontRewind]` to keep its value through rewinds.
- **Inspector**: edits every public field and property of every component, including object references (pick one, or drag it in from the Hierarchy) and asset paths (pick one, or drag it in from Assets).
- **Tile painting**: select an object with a Tilemap, pick a tile in the Inspector's palette, and paint in the Scene view. The tools are Brush, Eraser, Rectangle and Picker. Hold Shift to erase, press `B` to start painting and `Esc` to stop. Each stroke is one undo step.
- **Animator panel**: edit an animation state machine as a graph. States are runs of sprite-sheet frames, and arrows are transitions with conditions such as `Speed > 30`. Right-click to add states and transitions. The panel follows the selected object. **Animation events** run something on a chosen frame. Click a frame in the state's frame strip, then pick a method from the object's scripts, or a built-in: `PlaySound` (pick a sound file) or `Destroy`. During Play, the current state is highlighted and you can change parameters live to test transitions. Changes save straight away, and `Ctrl+Z` undoes them while the panel has focus.
- **Assets**: drop PNG/WAV/OGG/TTF files onto the window to import them. Drag an image into the Scene view to make a sprite, and drag a prefab in to place a copy.
- **Undo/redo** (`Ctrl+Z` / `Ctrl+Y`), **duplicate** (`Ctrl+D`), **copy/paste**, and **save** (`Ctrl+S`). Use `Ctrl+P` to play or stop.
- Window layout is saved and can be rearranged by docking panels; use **Window > Reset Layout** to restore the default.

## Three ways to make a game

### 1. No code

Use **GameObject** to create a *Player (platformer)*, *Physics Box*, *Wall / Platform*, *Trigger Zone*, and so on. Then add ready-made components:

| Component | What it does |
|---|---|
| Sprite Renderer, Shape Renderer, Sprite Animator | Draw images, a single looping sprite-sheet animation, or solid shapes |
| Animator | Plays an animation state machine (`.animator` file): idle, run, jump, and so on, switched by parameters. The Platformer and Top-Down controllers fill in `Speed`, `Grounded`, `VelocityY`, `Jump`, `MoveX` and `MoveY` for you |
| Text Renderer | Text in any .ttf/.otf font, with alignment and a drop shadow. Make it a child of the Camera for a HUD. Write `Press [Jump] to start` and `[Jump]` shows the right button: a keycap, or the Xbox, PlayStation or Nintendo button, switching as soon as the player picks up a controller |
| Tilemap, Tilemap Collider 2D | Levels painted from a tileset. The collider makes the tiles solid, merging them into few shapes |
| Camera, Camera Follow | What the player sees, and keeping it on the player |
| Rigidbody 2D, Box/Circle/Polygon Collider 2D | Physics: gravity, collisions, triggers |
| Platformer Controller, Top-Down Controller | Movement with keyboard or gamepad |
| Ping-Pong Mover, Rotator, Destroy After | Moving platforms, spinners, timed cleanup |
| Scene Loader, Audio Source | Level switching and sound effects (.wav or .ogg) |
| Music Player | Background music, streamed from disk so long tracks are fine. Loops without a gap and crossfades when the next scene has a different track |

### 2. Scripting

**Eject to Script** is the bridge from no code to code. Right-click a built-in behaviour in the Inspector, such as Platformer Controller or Camera Follow, and choose **Eject to Script...**. Its source is copied into your `Scripts` folder as your own component (for example `MyPlatformerController`), and it replaces the built-in on that object with every setting kept. From then on it's yours to change.

**Scripts > New Script** creates a component from a template. When you save the file, the editor recompiles it in the background (usually in under 50 ms after the first build). Compile errors appear in the Console with file and line. Scripts need no `using` lines.

```csharp
public class Coin : Component
{
    public int Value = 1;                 // shows up in the Inspector, saved with the scene

    public override void OnTriggerEnter(Collider2D other)
    {
        if (other.GameObject.Tag != "Player") return;
        Scene.FindObjectOfType<GameManager>()?.AddScore(Value);
        GameObject.Destroy();
    }
}
```

- **Lifecycle**: `Awake`, `OnEnable`, `Start`, `FixedUpdate`, `Update`, `LateUpdate`, `OnDisable`, `OnDestroy`
- **Physics**: `OnCollisionEnter/Exit(Collision)`, `OnTriggerEnter/Exit(Collider2D)`, `Physics.Raycast(...)`
- **Input**: `Input.IsDown(Keys.Space)`, `Input.GetAxis("Horizontal")`, `Input.GetButtonDown("Jump")`, `Input.MouseWorldPosition`.
  - Built-in actions: Jump, Fire, Submit (Enter / pad A), Cancel (Esc / pad B) and Pause.
  - Add your own with `Input.DefineAction("Punch").Add(Keys.J).Add(Buttons.X)`.
  - `Input.ActiveDevice` is Keyboard or Gamepad, whichever the player touched last, and `Input.PadStyle` is Xbox, PlayStation or Nintendo.
- **Music**: `Music.Play("Assets/Music/boss.ogg", fadeSeconds: 2)` crossfades to a track; `Music.Stop(1)`, `Music.Pause()`, `Music.Volume`, `Music.Muted`, `Music.Position`.
- **Animation**: `animator.SetFloat("Speed", v)`, `SetBool`, `SetTrigger("Attack")`, `Play("Hurt")`, `CurrentState`, `StateChanged += (from, to) => ...`. An animation event named `DealDamage` with argument `10` calls `void DealDamage(int amount)` on any of the object's scripts. `animator.EventFired += e => ...` sees every event.
- **Tiles and text**: `tilemap.SetTile(x, y, tile)`, `tilemap.WorldToCell(pos)`, `scoreText.Text = $"Coins: {score}"`
- **Objects**: `GetComponent<T>()`, `AddComponent<T>()`, `Instantiate(prefabOrObject)`, `Scene.Find("Name")`, `Scene.LoadScene(path)`
- **Inspector attributes**: `[Range]`, `[Tooltip]`, `[Header]`, `[HideInInspector]`, `[DontSerialize]`, `[AssetPath]`, `[RequireComponent]`, `[AddComponentMenu]`, `[ExecuteInEditMode]`

If you delete or break a script, objects keep its saved values. Fix the script and they come back.

**Drawing in code.** Subclass `CanvasRenderer` and draw with a vector canvas: no image files needed. It suits procedural art, effects, UI and debug drawing.

```csharp
public class Sun : CanvasRenderer
{
    public float Radius = 40;
    public override void DrawShapes(Canvas c)
    {
        c.Blend = CanvasBlend.Additive;
        c.Glow(0, 0, Radius * 2.5f, new Color(255, 180, 60, 140));
        c.Blend = CanvasBlend.Normal;
        c.FillCircle(0, 0, Radius, Color.Gold);
        c.Text("Hot!", 0, Radius + 8, 20, Color.White, CanvasAlign.Center);
    }
}
```

- **Fills:** rectangles, rounded rectangles, circles, ellipses, pies, convex shapes with a colour per corner, and any polygon, concave too.
- **Paths:** `CanvasPath` builds outlines from lines, quadratic and cubic curves, and arcs.
- **Lines:** thick lines and polylines with mitred corners, tapered strokes, and outlines of every shape.
- **Light and colour:** gradients, soft glows, rings and halos.
- **Transforms:** `Save`/`Restore`, `Translate`, `Rotate`, `Scale` and `Skew`.
- **Clipping:** clip to any convex shape, even rotated.
- **Blending:** normal, additive and multiply, plus `Alpha` and `Tint`.
- **Text and textures:** text, and textures drawn onto any four corners.

Drawing happens in the object's own coordinates, sorts by layer with sprites, shows live in the Scene view, and is selected by clicking what it drew. The **Antialiasing** project setting (on by default) smooths the edges. The Platformer sample's goal glow is a short example.

### 3. Expert

- A `<Project>.Scripts.csproj` is generated in each project so VS Code, Rider and Visual Studio give full IntelliSense.
- `scene.CaptureSnapshot()` / `scene.RestoreSnapshot(s)` save and restore the complete state of a running scene, the same machinery as the rewind timeline. Use it for checkpoints, replays or undo in your own game.
- `Rigidbody2D.Body` and `Scene.Physics.World` expose the raw Aether bodies and world for joints, controllers, and anything else Box2D can do.
- Subclass `Renderer` to draw anything with `SpriteBatch`. Override `OnDrawGizmos` for editor visualisation.
- **Code-first**: reference `DoopGames.Engine` from any MonoGame project and skip the editor entirely:

  ```csharp
  class MyGame : DoopGame
  {
      public MyGame() : base(".") { }
      protected override Scene CreateInitialScene()
      {
          var scene = new Scene();
          scene.CreateGameObject("Camera").AddComponent<Camera>();
          var box = scene.CreateGameObject("Box");
          box.AddComponent<ShapeRenderer>();
          box.AddComponent<Rigidbody2D>();
          box.AddComponent<BoxCollider2D>();
          return scene;
      }
  }
  ```

- Scenes (`.scene`) and prefabs (`.prefab`) are readable JSON, so you can diff, merge, or generate them.

## Shipping a game

Use **File > Build Game** (`Ctrl+B`) and choose **Build** or **Build and Run**. The editor makes a folder (by default `Builds/<Game Name>` inside the project) that holds:

- the player, with the executable named after your game
- your project's scenes and assets in `game/`
- your scripts, freshly compiled, in `game/Library/`

Zip the folder and share it. It runs without the editor or the .NET SDK. Players need the .NET 10 runtime installed.

### Xbox: PC and console

The Build window has two more targets:

- **Xbox PC / Microsoft Store**, for the Xbox app and PC Game Pass. It makes a self-contained Windows build laid out for the Microsoft GDK, with `MicrosoftGame.config`, all the logo sizes made from one image, and scripts that package it as `.msixvc` and install it for testing. It works from any OS; the final packaging step runs on Windows with the GDK.
- **Xbox console** (Series X|S, Xbox One). The same layout around a console build of the player, which only approved Xbox console developers can make, plus dev kit and packaging scripts.

See [docs/publishing/xbox.md](docs/publishing/xbox.md) for the full steps and what still needs testing on Windows.

### Other systems

A build for **This computer** targets the system the editor runs on. To build for other systems, or to bundle the .NET runtime, publish the player yourself and copy a build's `game` folder next to it:

```bash
dotnet publish src/DoopGames.Player -c Release -r win-x64 --self-contained -o build/MyGame
```

Use `linux-x64`, `osx-arm64`, and so on for other systems. The player reads the window size, start scene and pixel-art setting from `project.doop`.

### Fixed timestep

Turn on **Fixed timestep** in Project Settings (it's on for new projects) to run all game logic, `Update` included, in exact steps: 60 a second by default.

- **Same result at any frame rate:** the game behaves identically at 30, 60 or 144 fps, which fighting games, precise platformers and replays need.
- **Smooth drawing:** drawing blends between the last two steps, so motion stays smooth on 120/144 Hz screens.
- **Frame timing:** a frame that took about one step runs exactly one, so 60 Hz screens never stutter.
- **Input:** each button press is seen by exactly one step, never missed or doubled.
- **Slow motion:** `Time.TimeScale` slows the steps down.
- **Teleporting:** call `Transform.SkipBlending()` after a teleport so the object doesn't visibly slide to its new place.

### Fullscreen and screen sizes

- **Fullscreen** is borderless, at the display's own resolution. It never switches the monitor's mode, so it suits handhelds (Steam Deck, ROG Ally) and high-resolution laptops.
- **Switching:** players can switch with **F11** or **Alt+Enter**, and their choice is remembered for next time. Turn **Start fullscreen** on in Project Settings to begin in fullscreen.
- **Keep shape** (on by default) keeps your game's width:height on every screen, with black bars where it doesn't fill, exactly as the editor's Game view shows it. Turn it off to let wider screens show more of the world.
- **Mouse pointer:** hidden in fullscreen. Turn **Hide mouse** off for mouse-driven games.
- **Scripts:** `Screen.IsFullscreen`, `Screen.ToggleFullscreen()`, `Screen.Size` and `Screen.GameArea`, for your own settings menus.
- **Command line:** `DoopPlayer --fullscreen` or `--windowed` overrides the setting for one run.

## Repository layout

```
src/DoopGames.Engine/     the runtime: GameObject, Component, Scene, physics, rendering, input, serialization
src/DoopGames.Editor/     the editor (MonoGame + ImGui), script compiler, panels
src/DoopGames.Player/     the standalone game player
tests/                    engine, serialization, physics, script-compiler and sample tests
samples/Platformer/       a small game using a tilemap, an animated hero, text, physics, built-in behaviours and four scripts
```

### Engine concepts

- **GameObject**: has a name, tag, active flag, a `Transform`, and a list of components.
- **Component**: base class for behaviour. The scene calls its lifecycle methods. Exceptions are caught and logged, so one bad script can't crash the editor.
- **Transform**: position, rotation (degrees) and scale, plus the parent/child hierarchy. +Y is down, as on screen.
- **Scene**: owns the objects and runs the loop: Start, then fixed steps (FixedUpdate + physics), then Update, then LateUpdate, then end-of-frame destroys.
- **Units**: everything is in pixels. Physics converts to meters internally (`PixelsPerMeter`, default 64).

## Project status

Version 0.1. Multiplayer is being designed: see [docs/design/netcode.md](docs/design/netcode.md). Other natural next steps:

- Blending between animation states
- Prefab instances that stay linked to their source
- Auto-tiling rules (pick grass or edge tiles from their neighbours)
- Builds for other systems from the editor
- Screen-space UI (buttons, panels) that keeps its size at any camera zoom
