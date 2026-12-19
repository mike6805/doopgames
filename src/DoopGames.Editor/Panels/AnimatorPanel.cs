using DoopGames.Editor.ImGuiSupport;
using ImGuiNET;
using Microsoft.Xna.Framework.Graphics;
using Num = System.Numerics;

namespace DoopGames.Editor.Panels;

/// <summary>
/// Edits an animator controller (.animator) as a graph: states are boxes, transitions are arrows.
/// Follows the selected object's Animator, and shows the live state while playing.
/// Every change is saved straight away; Ctrl+Z / Ctrl+Y undo and redo while this panel has focus.
/// </summary>
public sealed class AnimatorPanel : Panel
{
    private const float NodeW = 160, NodeH = 48;

    private readonly ImGuiRenderer _imgui;
    private readonly PropertyDrawer _drawer;

    private string? _path;
    private AnimatorController? _controller;
    private string _committed = "";
    private readonly Stack<string> _undo = new();
    private readonly Stack<string> _redo = new();
    private Guid? _lastSelectedId;

    // Selection: a state, the Any State node, or a transition (From == null means Any State).
    private AnimatorState? _selState;
    private bool _selAny;
    private AnimatorTransition? _selTransition;
    private AnimatorState? _selTransitionFrom;

    // Canvas.
    private Num.Vector2 _pan;
    private bool _fitPending;
    private Num.Vector2 _canvasMin, _canvasSize;
    private enum Drag { None, Node, AnyNode, Pan }
    private Drag _drag;
    private Num.Vector2 _rightClickStart;
    private bool _linking;
    private AnimatorState? _linkFrom;
    private bool _linkFromAny;
    private Num.Vector2 _contextWorld;
    private AnimatorState? _contextState;
    private bool _contextAny;

    public AnimatorPanel(EditorContext ctx, ImGuiRenderer imgui) : base(ctx, "Animator")
    {
        _imgui = imgui;
        _drawer = new PropertyDrawer(ctx);
        ctx.ProjectOpened += () => Close();
    }

    protected override uint DefaultDockId => 0x00000005; // a tab beside Scene and Game in the default layout
    protected override ImGuiWindowFlags WindowFlags => ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

    public string? OpenPath => _path;

    /// <summary>Opens a .animator file (relative to the project).</summary>
    public void OpenFile(string relativePath)
    {
        if (Ctx.Project == null) return;
        try
        {
            var text = File.ReadAllText(Ctx.Project.ToFull(relativePath));
            _controller = AnimatorController.FromJson(text);
            _path = relativePath;
            _committed = _controller.ToJson();
            _undo.Clear();
            _redo.Clear();
            ClearSelection();
            _fitPending = true;
        }
        catch (Exception ex) { Log.Exception(ex, $"Opening {relativePath}"); }
    }

    private void Close()
    {
        _path = null;
        _controller = null;
        _undo.Clear();
        _redo.Clear();
        ClearSelection();
    }

    private void ClearSelection()
    {
        _selState = null;
        _selAny = false;
        _selTransition = null;
        _selTransitionFrom = null;
        _linking = false;
    }

    /// <summary>The Animator on the selected object, if it plays the open controller.</summary>
    private Animator? LiveAnimator =>
        _path != null && Ctx.Selected is { IsDestroyed: false } go && go.GetComponent<Animator>() is { } a
        && string.Equals(a.Controller, _path, StringComparison.OrdinalIgnoreCase) ? a : null;

    // ---- undo / save ------------------------------------------------------------------

    public void Undo()
    {
        if (_controller == null || _undo.Count == 0) return;
        _redo.Push(_committed);
        Restore(_undo.Pop());
    }

    public void Redo()
    {
        if (_controller == null || _redo.Count == 0) return;
        _undo.Push(_committed);
        Restore(_redo.Pop());
    }

    private void Restore(string json)
    {
        _controller = AnimatorController.FromJson(json);
        _committed = json;
        ClearSelection();
        Save();
    }

    /// <summary>Saves once an edit is finished (nothing being dragged or typed), as one undo step.</summary>
    private void CommitIfChanged()
    {
        if (_controller == null || _drag != Drag.None || ImGui.IsAnyItemActive()) return;
        var json = _controller.ToJson();
        if (json == _committed) return;
        _undo.Push(_committed);
        _redo.Clear();
        _committed = json;
        Save();
    }

    private void Save()
    {
        if (_path == null || Ctx.Project == null) return;
        try
        {
            File.WriteAllText(Ctx.Project.ToFull(_path), _committed);
            // Running Animators pick up the new version on their next frame.
            Ctx.Assets?.Invalidate(_path);
            Ctx.Runtime?.Scene?.Assets?.Invalidate(_path);
        }
        catch (Exception ex) { Log.Exception(ex, $"Saving {_path}"); }
    }

    // ---- drawing ----------------------------------------------------------------------

    protected override void Draw()
    {
        FollowSelection();
        if (_controller == null)
        {
            DrawEmpty();
            return;
        }

        ImGui.BeginChild("sidebar", new Num.Vector2(300, 0), ImGuiChildFlags.ResizeX | ImGuiChildFlags.Borders);
        DrawSidebar();
        ImGui.EndChild();
        ImGui.SameLine();
        ImGui.BeginChild("canvas", Num.Vector2.Zero, ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        DrawCanvas();
        ImGui.EndChild();

        if (HasFocus && !ImGui.GetIO().WantTextInput && ImGui.IsKeyPressed(ImGuiKey.Delete)) DeleteSelection();
        if (ImGui.IsKeyPressed(ImGuiKey.Escape)) _linking = false;
        CommitIfChanged();
    }

    private void FollowSelection()
    {
        var sel = Ctx.Selected;
        if (sel?.Id == _lastSelectedId) return;
        _lastSelectedId = sel?.Id;
        if (sel?.GetComponent<Animator>() is { Controller.Length: > 0 } a && a.Controller != _path && Ctx.Project != null
            && File.Exists(Ctx.Project.ToFull(a.Controller)))
            OpenFile(a.Controller);
    }

    private void DrawEmpty()
    {
        ImGui.Spacing();
        ImGui.Indent(12);
        ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(Gui.Accent, "Animator");
        ImGui.TextWrapped("An animator controller is a set of animations (states) and the rules for switching between them " +
                          "(transitions), like Idle -> Run when Speed > 10. Select an object with an Animator to edit its " +
                          "controller here, or double-click a .animator file in Assets.");
        ImGui.Spacing();
        if (Ctx.Project != null && Ctx.Selected is { IsDestroyed: false } go && !Ctx.IsPlaying)
        {
            if (go.GetComponent<Animator>() is { } existing)
            {
                if (ImGui.Button($"Create a controller for '{go.Name}'")) CreateFor(go, existing);
            }
            else if (go.GetComponent<SpriteRenderer>() != null)
            {
                if (ImGui.Button($"Add an Animator to '{go.Name}'")) CreateFor(go, null);
                Gui.Tooltip("Adds an Animator component and a new controller with an Idle state that plays the whole sprite sheet.");
            }
            else ImGui.TextDisabled("The selected object has no Sprite Renderer to animate.");
        }
        ImGui.PopTextWrapPos();
        ImGui.Unindent(12);
    }

    /// <summary>Makes a new controller under Assets/Animations for an object and hooks it up.</summary>
    private void CreateFor(GameObject go, Animator? animator)
    {
        if (Ctx.Project == null) return;
        var sprite = go.GetComponent<SpriteRenderer>();
        var controller = AnimatorController.CreateDefault();
        if (sprite != null) controller.States[0].LastFrame = Math.Max(0, sprite.Columns * sprite.Rows - 1);
        var rel = UniquePath($"Assets/Animations/{GameBuilderSafeName(go.Name)}{AnimatorController.Extension}");
        var full = Ctx.Project.ToFull(rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, controller.ToJson());
        Ctx.RecordUndo("Add Animator");
        animator ??= go.AddComponent<Animator>();
        animator.Controller = rel;
        Log.Info($"Created {rel}.");
        OpenFile(rel);
    }

    private static string GameBuilderSafeName(string name) => Building.GameBuilder.SafeFileName(name);

    private string UniquePath(string rel)
    {
        if (Ctx.Project == null || !File.Exists(Ctx.Project.ToFull(rel))) return rel;
        var dir = Path.GetDirectoryName(rel)!.Replace('\\', '/');
        var name = Path.GetFileNameWithoutExtension(rel);
        for (int i = 2; ; i++)
        {
            var candidate = $"{dir}/{name} {i}{Path.GetExtension(rel)}";
            if (!File.Exists(Ctx.Project.ToFull(candidate))) return candidate;
        }
    }

    // ---- sidebar ----------------------------------------------------------------------

    private void DrawSidebar()
    {
        var c = _controller!;
        var live = LiveAnimator;
        ImGui.TextColored(Gui.Accent, Path.GetFileName(_path));
        Gui.Tooltip(_path ?? "");
        ImGui.SameLine();
        ImGui.TextDisabled(Ctx.IsPlaying && live != null ? "(live)" : "");
        if (_undo.Count > 0) { ImGui.SameLine(ImGui.GetContentRegionAvail().X - 30); if (ImGui.SmallButton("Undo")) Undo(); }

        ImGui.Spacing();
        if (ImGui.CollapsingHeader("Parameters", ImGuiTreeNodeFlags.DefaultOpen)) DrawParameters(c, live);
        ImGui.Spacing();
        if (_selState != null && c.States.Contains(_selState))
        {
            if (ImGui.CollapsingHeader("State", ImGuiTreeNodeFlags.DefaultOpen)) DrawState(c, _selState, live);
        }
        else if (_selTransition != null)
        {
            if (ImGui.CollapsingHeader("Transition", ImGuiTreeNodeFlags.DefaultOpen)) DrawTransition(c, _selTransition);
        }
        else if (_selAny)
        {
            ImGui.TextWrapped("Any State: transitions from here can fire whatever state is playing - handy for 'fall' or 'hurt'. " +
                              "Right-click it > Make Transition.");
        }
        else
        {
            ImGui.PushTextWrapPos();
            ImGui.TextDisabled("Click a state or an arrow to edit it.");
            ImGui.TextDisabled("Right-click empty space to add a state; right-click a state to make a transition.");
            ImGui.TextDisabled("Right-drag pans. Delete removes the selection.");
            ImGui.PopTextWrapPos();
        }
    }

    private void DrawParameters(AnimatorController c, Animator? live)
    {
        AnimatorParameter? remove = null;
        for (int i = 0; i < c.Parameters.Count; i++)
        {
            var p = c.Parameters[i];
            ImGui.PushID(i);
            var name = p.Name;
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.42f);
            if (Gui.InputString("##name", ref name, 64)) c.RenameParameter(p, name);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.45f);
            if (live != null && Ctx.IsPlaying) DrawLiveValue(p, live);
            else DrawDefaultValue(p);
            ImGui.SameLine();
            ImGui.TextDisabled(p.Type.ToString()[..1]);
            Gui.Tooltip(p.Type.ToString());
            ImGui.SameLine();
            if (ImGui.SmallButton("x")) remove = p;
            ImGui.PopID();
        }
        if (remove != null) c.Parameters.Remove(remove);

        if (ImGui.SmallButton("+ Add Parameter")) ImGui.OpenPopup("addParam");
        if (ImGui.BeginPopup("addParam"))
        {
            foreach (var type in Enum.GetValues<AnimatorParameterType>())
                if (ImGui.MenuItem(type.ToString()))
                    c.Parameters.Add(new AnimatorParameter { Name = c.UniqueParameterName(type == AnimatorParameterType.Trigger ? "Trigger" : "Param"), Type = type });
            ImGui.Separator();
            ImGui.TextDisabled("Names the built-in controllers fill in:");
            foreach (var (n, t) in new[] { ("Speed", AnimatorParameterType.Float), ("Grounded", AnimatorParameterType.Bool),
                                           ("VelocityY", AnimatorParameterType.Float), ("Jump", AnimatorParameterType.Trigger),
                                           ("MoveX", AnimatorParameterType.Float), ("MoveY", AnimatorParameterType.Float) })
                if (c.FindParameter(n) == null && ImGui.MenuItem($"{n} ({t})"))
                    c.Parameters.Add(new AnimatorParameter { Name = n, Type = t });
            ImGui.EndPopup();
        }
        if (live != null && Ctx.IsPlaying) ImGui.TextDisabled("Showing live values. Changing them tests transitions.");
    }

    private static void DrawDefaultValue(AnimatorParameter p)
    {
        switch (p.Type)
        {
            case AnimatorParameterType.Bool:
                bool b = p.Default != 0;
                if (ImGui.Checkbox("##v", ref b)) p.Default = b ? 1 : 0;
                Gui.Tooltip("Starting value");
                break;
            case AnimatorParameterType.Float:
                float f = p.Default;
                if (ImGui.DragFloat("##v", ref f, 0.1f, 0, 0, "%.5g")) p.Default = f;
                Gui.Tooltip("Starting value");
                break;
            case AnimatorParameterType.Int:
                int n = (int)p.Default;
                if (ImGui.DragInt("##v", ref n, 0.2f)) p.Default = n;
                Gui.Tooltip("Starting value");
                break;
            default:
                ImGui.TextDisabled("(trigger)");
                break;
        }
    }

    private static void DrawLiveValue(AnimatorParameter p, Animator live)
    {
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Num.Vector4(0.15f, 0.35f, 0.2f, 1));
        switch (p.Type)
        {
            case AnimatorParameterType.Bool:
                bool b = live.GetBool(p.Name);
                if (ImGui.Checkbox("##live", ref b)) live.SetBool(p.Name, b);
                break;
            case AnimatorParameterType.Float:
                float f = live.GetFloat(p.Name);
                if (ImGui.DragFloat("##live", ref f, 0.1f, 0, 0, "%.4g")) live.SetFloat(p.Name, f);
                break;
            case AnimatorParameterType.Int:
                int n = live.GetInt(p.Name);
                if (ImGui.DragInt("##live", ref n)) live.SetInt(p.Name, n);
                break;
            default:
                if (ImGui.Button(live.GetBool(p.Name) ? "set" : "fire")) live.SetTrigger(p.Name);
                break;
        }
        ImGui.PopStyleColor();
    }

    private void DrawState(AnimatorController c, AnimatorState s, Animator? live)
    {
        var name = s.Name;
        Gui.Label("Name");
        if (Gui.InputString("##sname", ref name, 64) && name.Length > 0 && (c.FindState(name) == null || name == s.Name)) c.RenameState(s, name);

        var tex = s.Texture;
        Gui.Label("Sprite sheet", "Leave empty to use the object's own Sprite Renderer texture and grid.");
        if (_drawer.AssetField("##tex", AssetKind.Texture, tex, out var newTex)) s.Texture = newTex;
        if (!string.IsNullOrEmpty(s.Texture))
        {
            int cols = s.Columns, rows = s.Rows;
            Gui.Label("Columns"); if (ImGui.DragInt("##cols", ref cols, 0.1f, 1, 256)) s.Columns = Math.Max(1, cols);
            Gui.Label("Rows"); if (ImGui.DragInt("##rows", ref rows, 0.1f, 1, 256)) s.Rows = Math.Max(1, rows);
        }
        int first = s.FirstFrame, last = s.LastFrame;
        Gui.Label("First frame", "Frames count left-to-right, top-to-bottom from 0.");
        if (ImGui.DragInt("##first", ref first, 0.1f, 0, 9999)) s.FirstFrame = Math.Max(0, first);
        Gui.Label("Last frame", "Can be lower than First frame to play backwards.");
        if (ImGui.DragInt("##last", ref last, 0.1f, 0, 9999)) s.LastFrame = Math.Max(0, last);
        float fps = s.FramesPerSecond;
        Gui.Label("Speed (FPS)", "Frames per second.");
        if (ImGui.SliderFloat("##fps", ref fps, 1, 60, "%.4g")) s.FramesPerSecond = Math.Max(0.1f, fps);
        bool loop = s.Loop;
        Gui.Label("Loop", "Off: stops on the last frame (use 'Has exit time' to move on afterwards).");
        if (ImGui.Checkbox("##loop", ref loop)) s.Loop = loop;

        bool isDefault = c.GetDefaultState() == s;
        ImGui.BeginDisabled(isDefault);
        if (ImGui.Button(isDefault ? "This is the starting state" : "Make starting state")) c.DefaultState = s.Name;
        ImGui.EndDisabled();

        DrawPreview(s, live);
        DrawEvents(s, live);

        if (s.Transitions.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextDisabled("Transitions (checked top to bottom):");
            for (int i = 0; i < s.Transitions.Count; i++)
            {
                var t = s.Transitions[i];
                if (ImGui.Selectable($"-> {t.To}  {Describe(t)}##t{i}")) SelectTransition(s, t);
            }
        }
    }

    /// <summary>The sheet a state shows: its own, or the selected object's Sprite Renderer texture and grid.</summary>
    private (Texture2D tex, int cols, int rows)? ResolveSheet(AnimatorState s, Animator? live)
    {
        string texPath = s.Texture;
        int cols = s.Columns, rows = s.Rows;
        if (string.IsNullOrEmpty(texPath) && (live?.GameObject ?? Ctx.Selected)?.GetComponent<SpriteRenderer>() is { } sr)
        {
            texPath = sr.Texture;
            cols = sr.Columns;
            rows = sr.Rows;
        }
        if (string.IsNullOrEmpty(texPath) || Ctx.Assets?.GetTexture(texPath) is not { } tex) return null;
        return (tex, Math.Max(1, cols), Math.Max(1, rows));
    }

    /// <summary>An animated preview of a state's frames.</summary>
    private void DrawPreview(AnimatorState s, Animator? live)
    {
        if (ResolveSheet(s, live) is not var (tex, cols, rows)) return;
        int frame = s.FrameAt((float)(ImGui.GetTime() % 1000));
        if (frame >= cols * rows) { ImGui.TextColored(Gui.Warning, $"Frame {frame} is past the end of the sheet ({cols * rows} frames)."); return; }
        float fw = tex.Width / (float)cols, fh = tex.Height / (float)rows;
        float scale = Math.Min(96 / fw, 96 / fh);
        var uv0 = new Num.Vector2(frame % cols * fw / tex.Width, frame / cols * fh / tex.Height);
        var uv1 = uv0 + new Num.Vector2(fw / tex.Width, fh / tex.Height);
        ImGui.Spacing();
        var p = ImGui.GetCursorScreenPos();
        var size = new Num.Vector2(fw * scale, fh * scale);
        ImGui.GetWindowDrawList().AddRectFilled(p, p + size, ImGui.GetColorU32(new Num.Vector4(0, 0, 0, 0.25f)));
        ImGui.Image(_imgui.BindTexture(tex), size, uv0, uv1);
        ImGui.SameLine();
        ImGui.TextDisabled($"frame {frame}\n{s.FrameCount} frames\n{s.Duration:0.##} s");
    }

    // ---- animation events -------------------------------------------------------------

    private void DrawEvents(AnimatorState s, Animator? live)
    {
        ImGui.Spacing();
        ImGui.TextColored(Gui.Accent, "Events");
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        Gui.Tooltip("Run something on a particular frame: call a method on one of the object's scripts, or use a built-in:\n" +
                    "PlaySound (argument: a sound file) or Destroy. Click a frame below to add one.");

        // A strip of the state's frames in play order; frames with events get a marker. Click one to add an event.
        var sheet = ResolveSheet(s, live);
        var dl = ImGui.GetWindowDrawList();
        float cell = 34, avail = ImGui.GetContentRegionAvail().X;
        int perRow = Math.Max(1, (int)(avail / (cell + 2)));
        int count = Math.Min(s.FrameCount, 64);
        int playing = s.FrameAt((float)(ImGui.GetTime() % 1000));
        for (int k = 0; k < count; k++)
        {
            int frame = s.FrameForStep(k);
            if (k % perRow != 0) ImGui.SameLine(0, 2);
            var p = ImGui.GetCursorScreenPos();
            ImGui.PushID(1000 + k);
            if (ImGui.InvisibleButton("##frame", new Num.Vector2(cell)))
                s.Events.Add(new AnimationEvent { Frame = frame, Function = SuggestFunctions(live).FirstOrDefault() ?? "PlaySound" });
            bool hover = ImGui.IsItemHovered();
            ImGui.PopID();
            dl.AddRectFilled(p, p + new Num.Vector2(cell), ImGui.GetColorU32(new Num.Vector4(0, 0, 0, hover ? 0.45f : 0.25f)), 3);
            if (sheet is var (tex, cols, rows) && frame < cols * rows)
            {
                float fw = tex.Width / (float)cols, fh = tex.Height / (float)rows;
                float k2 = Math.Min((cell - 4) / fw, (cell - 4) / fh);
                var size = new Num.Vector2(fw * k2, fh * k2);
                var min = p + (new Num.Vector2(cell) - size) / 2;
                var uv0 = new Num.Vector2(frame % cols * fw / tex.Width, frame / cols * fh / tex.Height);
                dl.AddImage(_imgui.BindTexture(tex), min, min + size, uv0, uv0 + new Num.Vector2(fw / tex.Width, fh / tex.Height));
            }
            else dl.AddText(p + new Num.Vector2(4, 8), ImGui.GetColorU32(ImGuiCol.TextDisabled), frame.ToString());
            if (frame == playing) dl.AddRect(p, p + new Num.Vector2(cell), ImGui.GetColorU32(new Num.Vector4(1, 1, 1, 0.5f)), 3);
            int events = s.Events.Count(e => e.Frame == frame);
            if (events > 0)
            {
                var c = p + new Num.Vector2(cell - 7, 7);
                dl.AddCircleFilled(c, 5, ImGui.GetColorU32(new Num.Vector4(1f, 0.6f, 0.2f, 1)));
                if (events > 1) dl.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 0.7f, c - new Num.Vector2(3, 5), 0xFF000000, events.ToString());
            }
            if (hover)
                ImGui.SetTooltip($"Frame {frame}" + string.Concat(s.Events.Where(e => e.Frame == frame).Select(e => $"\n- {e.Function}({e.Argument})")) +
                                 "\nClick to add an event here.");
        }

        // The list.
        AnimationEvent? remove = null;
        var suggestions = SuggestFunctions(live).ToList();
        foreach (var (ev, i) in s.Events.OrderBy(e => s.FrameCount == 0 ? 0 : StepOf(s, e.Frame)).Select((e, i) => (e, i)).ToList())
        {
            ImGui.PushID(2000 + i);
            ImGui.Separator();
            int frame = ev.Frame;
            ImGui.SetNextItemWidth(70);
            if (ImGui.DragInt("##f", ref frame, 0.1f, Math.Min(s.FirstFrame, s.LastFrame), Math.Max(s.FirstFrame, s.LastFrame), "frame %d")) ev.Frame = frame;
            if (!s.ContainsFrame(ev.Frame)) { ImGui.SameLine(); ImGui.TextColored(Gui.Warning, "!"); Gui.Tooltip("This frame isn't part of the state any more, so the event won't fire."); }
            ImGui.SameLine();
            var fn = ev.Function;
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 50);
            if (Gui.InputString("##fn", ref fn, 64)) ev.Function = fn.Trim();
            ImGui.SameLine(0, 2);
            if (ImGui.ArrowButton("##pick", ImGuiDir.Down)) ImGui.OpenPopup("functions");
            Gui.Tooltip("Pick a method from the object's scripts, or a built-in.");
            if (ImGui.BeginPopup("functions"))
            {
                foreach (var name in suggestions)
                    if (ImGui.Selectable(name, name == ev.Function)) ev.Function = name;
                if (suggestions.Count == 0) ImGui.TextDisabled("No scripts with suitable methods on this object.");
                ImGui.EndPopup();
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("x")) remove = ev;

            if (ev.Function == "PlaySound")
            {
                Gui.Label("Sound");
                if (_drawer.AssetField("##arg", AssetKind.Sound, ev.Argument, out var snd)) ev.Argument = snd;
            }
            else if (ev.Function != "Destroy")
            {
                var arg = ev.Argument;
                Gui.Label("Argument", "Passed to the method if it takes a string, int, float or bool.");
                if (Gui.InputString("##arg", ref arg, 256)) ev.Argument = arg;
                var target = (live?.GameObject ?? Ctx.Selected)?.Components
                    .FirstOrDefault(c => c is not Animator && Animator.FindHandler(c.GetType(), ev.Function) != null);
                if (ev.Function.Length > 0 && Ctx.Selected != null && target == null)
                    ImGui.TextColored(Gui.Warning, $"No component on '{(live?.GameObject ?? Ctx.Selected)!.Name}' has {ev.Function}().");
            }
            ImGui.PopID();
        }
        if (remove != null) s.Events.Remove(remove);
    }

    private static int StepOf(AnimatorState s, int frame) =>
        Enumerable.Range(0, s.FrameCount).FirstOrDefault(k => s.FrameForStep(k) == frame, int.MaxValue);

    /// <summary>Method names events could call on the selected object, then the built-ins.</summary>
    private IEnumerable<string> SuggestFunctions(Animator? live)
    {
        var go = live?.GameObject ?? Ctx.Selected;
        var names = new List<string>();
        if (go != null)
            foreach (var c in go.Components)
                if (c is not Animator and not Serialization.MissingComponent)
                    foreach (var m in Animator.GetHandlers(c.GetType()))
                        if (!names.Contains(m.Name)) names.Add(m.Name);
        foreach (var b in Animator.BuiltInEvents)
            if (!names.Contains(b)) names.Add(b);
        return names;
    }

    private void DrawTransition(AnimatorController c, AnimatorTransition t)
    {
        ImGui.Text($"{(_selTransitionFrom?.Name ?? "Any State")}  ->  {t.To}");
        bool exit = t.HasExitTime;
        Gui.Label("Has exit time", "Wait for the current animation to play through once before leaving.");
        if (ImGui.Checkbox("##exit", ref exit)) t.HasExitTime = exit;
        if (_selTransitionFrom == null)
        {
            bool self = t.CanTransitionToSelf;
            Gui.Label("Can restart itself", "Let this fire even when the target state is already playing (restarting it).");
            if (ImGui.Checkbox("##self", ref self)) t.CanTransitionToSelf = self;
        }

        ImGui.Spacing();
        ImGui.TextDisabled(t.Conditions.Count == 0
            ? (t.HasExitTime ? "No conditions: leaves when the animation ends." : "No conditions: leaves straight away.")
            : "Conditions (all must pass):");
        AnimatorCondition? remove = null;
        for (int i = 0; i < t.Conditions.Count; i++)
        {
            var cond = t.Conditions[i];
            ImGui.PushID(i);
            var param = c.FindParameter(cond.Parameter);
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.38f);
            if (ImGui.BeginCombo("##p", cond.Parameter.Length > 0 ? cond.Parameter : "(pick)"))
            {
                foreach (var p in c.Parameters)
                    if (ImGui.Selectable(p.Name, p.Name == cond.Parameter))
                    {
                        cond.Parameter = p.Name;
                        if (!ModesFor(p.Type).Contains(cond.Mode)) cond.Mode = ModesFor(p.Type)[0];
                    }
                ImGui.EndCombo();
            }
            ImGui.SameLine();
            var modes = ModesFor(param?.Type ?? AnimatorParameterType.Float);
            bool numeric = param is { Type: AnimatorParameterType.Float or AnimatorParameterType.Int };
            ImGui.SetNextItemWidth(numeric ? ImGui.GetContentRegionAvail().X * 0.4f : ImGui.GetContentRegionAvail().X - 26);
            if (ImGui.BeginCombo("##m", ModeLabel(cond.Mode)))
            {
                foreach (var m in modes)
                    if (ImGui.Selectable(ModeLabel(m), m == cond.Mode)) cond.Mode = m;
                ImGui.EndCombo();
            }
            if (numeric)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 26);
                float th = cond.Threshold;
                if (ImGui.DragFloat("##th", ref th, 0.1f, 0, 0, "%.4g")) cond.Threshold = param!.Type == AnimatorParameterType.Int ? MathF.Round(th) : th;
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("x")) remove = cond;
            ImGui.PopID();
        }
        if (remove != null) t.Conditions.Remove(remove);
        ImGui.BeginDisabled(c.Parameters.Count == 0);
        if (ImGui.SmallButton("+ Add Condition"))
        {
            var p = c.Parameters[0];
            t.Conditions.Add(new AnimatorCondition { Parameter = p.Name, Mode = ModesFor(p.Type)[0] });
        }
        ImGui.EndDisabled();
        if (c.Parameters.Count == 0) ImGui.TextDisabled("Add a parameter first.");

        ImGui.Spacing();
        var list = _selTransitionFrom?.Transitions ?? c.AnyStateTransitions;
        int index = list.IndexOf(t);
        if (index > 0 && ImGui.SmallButton("Check earlier")) { list.RemoveAt(index); list.Insert(index - 1, t); }
        Gui.Tooltip("Transitions are checked in order; the first one that passes wins.");
        if (index > 0) ImGui.SameLine();
        if (ImGui.SmallButton("Delete Transition")) DeleteSelection();
    }

    private static AnimatorConditionMode[] ModesFor(AnimatorParameterType type) => type switch
    {
        AnimatorParameterType.Bool => new[] { AnimatorConditionMode.If, AnimatorConditionMode.IfNot },
        AnimatorParameterType.Trigger => new[] { AnimatorConditionMode.If },
        AnimatorParameterType.Int => new[] { AnimatorConditionMode.Greater, AnimatorConditionMode.Less, AnimatorConditionMode.Equals, AnimatorConditionMode.NotEqual },
        _ => new[] { AnimatorConditionMode.Greater, AnimatorConditionMode.Less },
    };

    private static string ModeLabel(AnimatorConditionMode m) => m switch
    {
        AnimatorConditionMode.If => "is true / set",
        AnimatorConditionMode.IfNot => "is false",
        AnimatorConditionMode.Greater => "greater than",
        AnimatorConditionMode.Less => "less than",
        AnimatorConditionMode.Equals => "equals",
        _ => "not equal to",
    };

    private static string Describe(AnimatorTransition t)
    {
        var parts = t.Conditions.Select(c => c.ToString()).ToList();
        if (t.HasExitTime) parts.Insert(0, "at end");
        return parts.Count == 0 ? "(always)" : "(" + string.Join(", ", parts) + ")";
    }

    // ---- canvas -----------------------------------------------------------------------

    private Num.Vector2 Origin => _canvasMin + _canvasSize / 2 + _pan;
    private Num.Vector2 NodeMin(AnimatorState s) => Origin + new Num.Vector2(s.GraphX, s.GraphY) - new Num.Vector2(NodeW, NodeH) / 2;
    private Num.Vector2 AnyMin => Origin + new Num.Vector2(_controller!.AnyStateX, _controller.AnyStateY) - new Num.Vector2(NodeW, NodeH) / 2;
    private static Num.Vector2 Center(Num.Vector2 min) => min + new Num.Vector2(NodeW, NodeH) / 2;

    private void DrawCanvas()
    {
        var c = _controller!;
        var io = ImGui.GetIO();
        _canvasMin = ImGui.GetCursorScreenPos();
        _canvasSize = Num.Vector2.Max(ImGui.GetContentRegionAvail(), new Num.Vector2(50));
        if (_fitPending) { FitView(); _fitPending = false; }
        ImGui.InvisibleButton("##canvas", _canvasSize, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle);
        bool hovered = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        dl.PushClipRect(_canvasMin, _canvasMin + _canvasSize, true);
        dl.AddRectFilled(_canvasMin, _canvasMin + _canvasSize, ImGui.GetColorU32(new Num.Vector4(0.11f, 0.11f, 0.13f, 1)));
        DrawCanvasGrid(dl);

        var mouse = ImGui.GetMousePos();
        var live = Ctx.IsPlaying ? LiveAnimator : null;

        // What's under the mouse.
        AnimatorState? hoverState = null;
        bool hoverAny = false;
        if (hovered)
        {
            for (int i = c.States.Count - 1; i >= 0 && hoverState == null; i--)
                if (Inside(mouse, NodeMin(c.States[i]))) hoverState = c.States[i];
            hoverAny = hoverState == null && Inside(mouse, AnyMin);
        }
        (AnimatorState? from, AnimatorTransition? t) hoverTransition = default;
        if (hovered && hoverState == null && !hoverAny) hoverTransition = HitTransition(mouse);

        // ---- input ----
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (_linking)
            {
                if (hoverState != null) FinishLink(hoverState);
                _linking = false;
            }
            else if (hoverState != null) { Select(hoverState); _drag = Drag.Node; }
            else if (hoverAny) { ClearSelection(); _selAny = true; _drag = Drag.AnyNode; }
            else if (hoverTransition.t != null) SelectTransition(hoverTransition.from, hoverTransition.t);
            else ClearSelection();
        }
        if (_drag is Drag.Node or Drag.AnyNode && ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            var d = io.MouseDelta;
            if (_drag == Drag.Node && _selState != null) { _selState.GraphX += d.X; _selState.GraphY += d.Y; }
            if (_drag == Drag.AnyNode) { c.AnyStateX += d.X; c.AnyStateY += d.Y; }
        }
        if (_drag is Drag.Node or Drag.AnyNode && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            // Tidy positions to a 10 px grid on release.
            if (_selState != null) { _selState.GraphX = MathF.Round(_selState.GraphX / 10) * 10; _selState.GraphY = MathF.Round(_selState.GraphY / 10) * 10; }
            c.AnyStateX = MathF.Round(c.AnyStateX / 10) * 10;
            c.AnyStateY = MathF.Round(c.AnyStateY / 10) * 10;
            _drag = Drag.None;
        }

        if (hovered && (ImGui.IsMouseClicked(ImGuiMouseButton.Right) || ImGui.IsMouseClicked(ImGuiMouseButton.Middle)))
        {
            _rightClickStart = mouse;
            _drag = Drag.Pan;
        }
        if (_drag == Drag.Pan)
        {
            _pan += io.MouseDelta;
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Right) && !ImGui.IsMouseDown(ImGuiMouseButton.Middle))
            {
                _drag = Drag.None;
                // A right click that didn't move opens the context menu.
                if (ImGui.IsMouseReleased(ImGuiMouseButton.Right) && Num.Vector2.Distance(mouse, _rightClickStart) < 4)
                {
                    if (_linking) _linking = false;
                    else
                    {
                        _contextState = hoverState;
                        _contextAny = hoverAny;
                        _contextWorld = mouse - Origin;
                        if (hoverState != null) Select(hoverState);
                        ImGui.OpenPopup("canvasMenu");
                    }
                }
            }
        }

        // ---- drawing ----
        DrawTransitions(dl, c, hoverTransition.t);
        DrawNode(dl, AnyMin, "Any State", null, new Num.Vector4(0.16f, 0.42f, 0.45f, 1), _selAny, false, null, 0);
        foreach (var s in c.States)
        {
            bool isLive = live != null && live.CurrentState == s.Name;
            var fill = isLive ? new Num.Vector4(0.2f, 0.5f, 0.28f, 1) : new Num.Vector4(0.26f, 0.27f, 0.32f, 1);
            DrawNode(dl, NodeMin(s), s.Name, $"frames {s.FirstFrame}-{s.LastFrame}  {s.FramesPerSecond:0.#} fps{(s.Loop ? "" : "  once")}",
                fill, _selState == s, c.GetDefaultState() == s, isLive ? live : null, isLive ? live!.NormalizedTime : 0);
        }
        if (_linking)
        {
            var start = _linkFromAny ? Center(AnyMin) : _linkFrom != null ? Center(NodeMin(_linkFrom)) : mouse;
            DrawArrow(dl, start, hoverState != null ? Center(NodeMin(hoverState)) : mouse, ImGui.GetColorU32(Gui.Accent), 2.5f);
            dl.AddText(_canvasMin + new Num.Vector2(10, 8), ImGui.GetColorU32(Gui.Accent), "Click the state to go to (Esc or right-click cancels)");
        }
        if (c.States.Count == 0)
            dl.AddText(Origin - new Num.Vector2(120, -60), ImGui.GetColorU32(ImGuiCol.TextDisabled), "Right-click to add your first state");
        dl.PopClipRect();

        if (hoverTransition.t != null && !_linking)
            ImGui.SetTooltip($"{hoverTransition.from?.Name ?? "Any State"} -> {hoverTransition.t.To}\n{Describe(hoverTransition.t)}");

        DrawContextMenu(c);
    }

    /// <summary>Pans so every node (Any State included) is centred in the canvas.</summary>
    private void FitView()
    {
        var c = _controller!;
        var xs = c.States.Select(s => s.GraphX).Append(c.AnyStateX).ToList();
        var ys = c.States.Select(s => s.GraphY).Append(c.AnyStateY).ToList();
        _pan = -new Num.Vector2((xs.Min() + xs.Max()) / 2, (ys.Min() + ys.Max()) / 2);
    }

    private void DrawCanvasGrid(ImDrawListPtr dl)
    {
        const float step = 40;
        uint col = ImGui.GetColorU32(new Num.Vector4(1, 1, 1, 0.04f));
        var o = Origin;
        for (float x = (o.X - _canvasMin.X) % step; x < _canvasSize.X; x += step)
            dl.AddLine(new Num.Vector2(_canvasMin.X + x, _canvasMin.Y), new Num.Vector2(_canvasMin.X + x, _canvasMin.Y + _canvasSize.Y), col);
        for (float y = (o.Y - _canvasMin.Y) % step; y < _canvasSize.Y; y += step)
            dl.AddLine(new Num.Vector2(_canvasMin.X, _canvasMin.Y + y), new Num.Vector2(_canvasMin.X + _canvasSize.X, _canvasMin.Y + y), col);
    }

    private static bool Inside(Num.Vector2 p, Num.Vector2 min) =>
        p.X >= min.X && p.Y >= min.Y && p.X <= min.X + NodeW && p.Y <= min.Y + NodeH;

    private void DrawNode(ImDrawListPtr dl, Num.Vector2 min, string title, string? subtitle, Num.Vector4 fill, bool selected,
                          bool isStart, Animator? live, float progress)
    {
        var max = min + new Num.Vector2(NodeW, NodeH);
        dl.AddRectFilled(min + new Num.Vector2(2, 3), max + new Num.Vector2(2, 3), ImGui.GetColorU32(new Num.Vector4(0, 0, 0, 0.35f)), 6);
        dl.AddRectFilled(min, max, ImGui.GetColorU32(fill), 6);
        if (isStart) dl.AddRect(min, max, ImGui.GetColorU32(new Num.Vector4(1f, 0.6f, 0.2f, 1)), 6, ImDrawFlags.None, 2f);
        if (selected) dl.AddRect(min - new Num.Vector2(2), max + new Num.Vector2(2), ImGui.GetColorU32(new Num.Vector4(1, 1, 1, 0.9f)), 7, ImDrawFlags.None, 2f);
        var ts = ImGui.CalcTextSize(title);
        float ty = subtitle == null ? (NodeH - ts.Y) / 2 : 7;
        dl.AddText(min + new Num.Vector2((NodeW - ts.X) / 2, ty), ImGui.GetColorU32(ImGuiCol.Text), title);
        if (subtitle != null)
        {
            var ss = ImGui.CalcTextSize(subtitle);
            float scale = Math.Min(1, (NodeW - 10) / Math.Max(1, ss.X));
            dl.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 0.8f * scale, min + new Num.Vector2((NodeW - ss.X * 0.8f * scale) / 2, 27),
                ImGui.GetColorU32(ImGuiCol.TextDisabled), subtitle);
        }
        if (isStart) dl.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 0.75f, min + new Num.Vector2(6, -14), ImGui.GetColorU32(new Num.Vector4(1f, 0.6f, 0.2f, 1)), "start");
        if (live != null)
        {
            float p = progress % 1f;
            dl.AddRectFilled(new Num.Vector2(min.X + 6, max.Y - 6), new Num.Vector2(min.X + 6 + (NodeW - 12) * p, max.Y - 3),
                ImGui.GetColorU32(new Num.Vector4(0.6f, 1f, 0.6f, 0.9f)), 2);
        }
    }

    /// <summary>Every transition as (from state or null for Any, transition, start, end) in screen space.</summary>
    private IEnumerable<(AnimatorState? from, AnimatorTransition t, Num.Vector2 a, Num.Vector2 b)> TransitionLines()
    {
        var c = _controller!;
        foreach (var t in c.AnyStateTransitions)
            if (c.FindState(t.To) is { } to) yield return (null, t, Center(AnyMin), Center(NodeMin(to)));
        foreach (var s in c.States)
            foreach (var t in s.Transitions)
                if (c.FindState(t.To) is { } to && to != s)
                {
                    var a = Center(NodeMin(s));
                    var b = Center(NodeMin(to));
                    // Shift sideways so A->B and B->A don't overlap.
                    var dir = b - a;
                    if (dir.LengthSquared() > 1)
                    {
                        var n = Num.Vector2.Normalize(new Num.Vector2(-dir.Y, dir.X)) * 7;
                        a += n;
                        b += n;
                    }
                    yield return (s, t, a, b);
                }
    }

    private (AnimatorState?, AnimatorTransition?) HitTransition(Num.Vector2 mouse)
    {
        foreach (var (from, t, a, b) in TransitionLines())
            if (DistanceToSegment(mouse, a, b) < 6) return (from, t);
        return (null, null);
    }

    private void DrawTransitions(ImDrawListPtr dl, AnimatorController c, AnimatorTransition? hover)
    {
        foreach (var (from, t, a, b) in TransitionLines())
        {
            bool sel = t == _selTransition;
            var color = sel ? new Num.Vector4(1, 1, 1, 1) : t == hover ? new Num.Vector4(0.85f, 0.9f, 1, 1)
                : from == null ? new Num.Vector4(0.4f, 0.8f, 0.85f, 0.85f) : new Num.Vector4(0.7f, 0.72f, 0.8f, 0.8f);
            DrawArrow(dl, a, b, ImGui.GetColorU32(color), sel ? 3f : 2f);
        }
        // Self transitions (from a state to itself) are listed in the sidebar only; mark them with a small loop.
        foreach (var s in c.States)
            if (s.Transitions.Any(t => t.To == s.Name))
                dl.AddCircle(NodeMin(s) + new Num.Vector2(NodeW - 8, 8), 5, ImGui.GetColorU32(new Num.Vector4(0.7f, 0.72f, 0.8f, 0.9f)), 12, 1.5f);
    }

    private static void DrawArrow(ImDrawListPtr dl, Num.Vector2 a, Num.Vector2 b, uint color, float thickness)
    {
        dl.AddLine(a, b, color, thickness);
        var dir = b - a;
        if (dir.LengthSquared() < 1) return;
        dir = Num.Vector2.Normalize(dir);
        var n = new Num.Vector2(-dir.Y, dir.X);
        var mid = (a + b) / 2 + dir * 6;
        dl.AddTriangleFilled(mid, mid - dir * 12 + n * 6, mid - dir * 12 - n * 6, color);
    }

    private static float DistanceToSegment(Num.Vector2 p, Num.Vector2 a, Num.Vector2 b)
    {
        var ab = b - a;
        float t = ab.LengthSquared() < 0.001f ? 0 : Math.Clamp(Num.Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
        return Num.Vector2.Distance(p, a + ab * t);
    }

    private void DrawContextMenu(AnimatorController c)
    {
        if (!ImGui.BeginPopup("canvasMenu")) return;
        if (_contextState != null)
        {
            var s = _contextState;
            ImGui.TextDisabled(s.Name);
            if (ImGui.MenuItem("Make Transition")) StartLink(s, false);
            if (ImGui.MenuItem("Make Starting State", null, false, c.GetDefaultState() != s)) c.DefaultState = s.Name;
            if (ImGui.MenuItem("Duplicate"))
            {
                var copy = c.Clone().FindState(s.Name)!; // a deep copy, transitions included
                copy.Name = c.UniqueStateName(s.Name);
                copy.GraphX += 30;
                copy.GraphY += 60;
                c.States.Add(copy);
                Select(copy);
            }
            ImGui.Separator();
            if (ImGui.MenuItem("Delete", "Del")) { Select(s); DeleteSelection(); }
        }
        else if (_contextAny)
        {
            if (ImGui.MenuItem("Make Transition")) StartLink(null, true);
        }
        else
        {
            if (ImGui.MenuItem("New State"))
            {
                var s = new AnimatorState
                {
                    Name = c.UniqueStateName(c.States.Count == 0 ? "Idle" : "State"),
                    GraphX = MathF.Round(_contextWorld.X / 10) * 10,
                    GraphY = MathF.Round(_contextWorld.Y / 10) * 10,
                };
                c.States.Add(s);
                if (c.States.Count == 1) c.DefaultState = s.Name;
                Select(s);
            }
            if (ImGui.MenuItem("Fit View")) FitView();
        }
        ImGui.EndPopup();
    }

    private void StartLink(AnimatorState? from, bool fromAny)
    {
        _linking = true;
        _linkFrom = from;
        _linkFromAny = fromAny;
    }

    private void FinishLink(AnimatorState to)
    {
        var c = _controller!;
        var t = new AnimatorTransition { To = to.Name };
        if (_linkFromAny) c.AnyStateTransitions.Add(t);
        else if (_linkFrom != null)
        {
            // A non-looping state usually moves on when it ends.
            t.HasExitTime = !_linkFrom.Loop;
            _linkFrom.Transitions.Add(t);
        }
        else return;
        SelectTransition(_linkFromAny ? null : _linkFrom, t);
    }

    private void Select(AnimatorState s)
    {
        ClearSelection();
        _selState = s;
    }

    private void SelectTransition(AnimatorState? from, AnimatorTransition t)
    {
        ClearSelection();
        _selTransition = t;
        _selTransitionFrom = from;
    }

    private void DeleteSelection()
    {
        var c = _controller;
        if (c == null) return;
        if (_selState != null) c.RemoveState(_selState);
        else if (_selTransition != null)
        {
            if (_selTransitionFrom != null) _selTransitionFrom.Transitions.Remove(_selTransition);
            else c.AnyStateTransitions.Remove(_selTransition);
        }
        ClearSelection();
    }
}
