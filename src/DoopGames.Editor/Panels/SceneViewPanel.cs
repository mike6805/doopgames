using DoopGames.Assets;
using DoopGames.Editor.ImGuiSupport;
using DoopGames.Rendering;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Num = System.Numerics;

namespace DoopGames.Editor.Panels;

/// <summary>The WYSIWYG editing view: pan (right/middle drag), zoom (wheel), click to select, drag to move.</summary>
public sealed class SceneViewPanel : Panel, IDisposable
{
    private readonly ViewportTarget _target;
    private readonly ImGuiRenderer _imgui;

    // Tile painting.
    private bool _tileStroke;
    private bool _tileStrokeRecorded;
    private Point _tileRectStart;
    private Point? _tileLastCell;
    private Point? _tileHoverCell;
    private readonly SpriteBatch _batch;

    private Vector2 _camPos;
    private float _zoom = 0.75f;
    private Num.Vector2 _imageMin;
    private Vector2 _size = new(1, 1);
    private bool _hovered;

    private enum Drag { None, Pan, PendingSelect, MoveFree, MoveX, MoveY, Rotate, ScaleX, ScaleY, ScaleUniform }
    private Drag _drag;
    private bool _dragRecorded;
    private Vector2 _dragStartMouse;
    private Vector2 _dragStartPos;
    private float _dragStartRot;
    private float _dragStartAngle;
    private Vector2 _dragStartScale;

    private const float HandleLength = 70f;
    private int _frameCountdown = 5;

    public SceneViewPanel(EditorContext ctx, ImGuiRenderer imgui) : base(ctx, "Scene")
    {
        _target = new ViewportTarget(ctx.GraphicsDevice, imgui);
        _imgui = imgui;
        _batch = new SpriteBatch(ctx.GraphicsDevice);
    }

    private Matrix View => Camera.CreateView(_camPos, 0, _zoom, _size);
    private Vector2 WorldToScreen(Vector2 w) => Vector2.Transform(w, View);
    private Vector2 ScreenToWorld(Vector2 s) => Vector2.Transform(s, Matrix.Invert(View));
    private Vector2 MouseLocal => (ImGui.GetMousePos() - _imageMin).ToXna();

    protected override void PushStyle() => ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Num.Vector2.Zero);
    protected override void PopStyle() => ImGui.PopStyleVar();
    protected override ImGuiWindowFlags WindowFlags => ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

    protected override void Draw()
    {
        DrawToolbar();

        var avail = ImGui.GetContentRegionAvail();
        _size = new Vector2(Math.Max(1, (int)avail.X), Math.Max(1, (int)avail.Y));
        _target.Ensure((int)_size.X, (int)_size.Y, Ctx.Project?.Antialiasing ?? true);
        // Wait a few frames so the docking layout has settled before framing.
        if (_frameCountdown > 0 && _size.X > 32 && _size.Y > 32 && Ctx.ActiveScene != null && --_frameCountdown == 0)
            FrameSelected();

        _imageMin = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##viewport", _size.ToNum(),
            ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle);
        _hovered = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        dl.AddImage(_target.TextureId, _imageMin, _imageMin + _size.ToNum());

        if (Gui.AcceptAsset() is { } asset) OnAssetDropped(asset);

        if (Ctx.ActiveScene == null)
        {
            ImGui.SetCursorScreenPos(_imageMin);
            Gui.CenteredText("No scene open.", Gui.Muted);
            return;
        }

        HandleShortcuts();
        HandleMouse();
        if (Ctx.PaintingTilemap is { } paintMap) DrawTileCursor(dl, paintMap);
        else DrawHandles(dl);
        DrawOverlay(dl);
    }

    private void DrawToolbar()
    {
        ImGui.SetCursorPos(ImGui.GetCursorPos() + new Num.Vector2(6, 4));
        ToolButton("Move (W)", TransformTool.Move);
        ImGui.SameLine();
        ToolButton("Rotate (E)", TransformTool.Rotate);
        ImGui.SameLine();
        ToolButton("Scale (R)", TransformTool.Scale);
        ImGui.SameLine(0, 20);

        bool snap = Ctx.Settings.SnapToGrid;
        if (ImGui.Checkbox("Snap", ref snap)) Ctx.Settings.SnapToGrid = snap;
        Gui.Tooltip("Snap moves to the grid and rotation to 15° steps. Hold Ctrl while dragging to toggle.");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(60);
        float grid = Ctx.Settings.GridSize;
        if (ImGui.DragFloat("##grid", ref grid, 1f, 1f, 1024f, "%.0f px")) Ctx.Settings.GridSize = Math.Max(1, grid);
        Gui.Tooltip("Grid size in pixels");
        ImGui.SameLine();
        bool showGrid = Ctx.Settings.ShowGrid;
        if (ImGui.Checkbox("Grid", ref showGrid)) Ctx.Settings.ShowGrid = showGrid;
        ImGui.SameLine();
        bool gizmos = Ctx.Settings.ShowColliders;
        if (ImGui.Checkbox("Gizmos", ref gizmos)) Ctx.Settings.ShowColliders = gizmos;
        Gui.Tooltip("Show collider outlines, camera frames and other helpers.");
        ImGui.SameLine(0, 20);
        if (ImGui.SmallButton($"{_zoom * 100:0}%")) { _zoom = 1; }
        Gui.Tooltip("Zoom (mouse wheel). Click to reset to 100%.");
        ImGui.SameLine();
        if (ImGui.SmallButton("Frame")) FrameSelected();
        Gui.Tooltip("Centre the view on the selection (F), or on the main camera.");
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 2);
    }

    private void ToolButton(string label, TransformTool tool)
    {
        bool active = Ctx.Tool == tool;
        if (active) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.ButtonActive));
        if (ImGui.SmallButton(label)) Ctx.Tool = tool;
        if (active) ImGui.PopStyleColor();
    }

    /// <summary>Frames the selection (or the main camera) as soon as the view has been laid out.</summary>
    public void FrameWhenReady() => _frameCountdown = 5;

    public void FrameSelected()
    {
        var go = Ctx.Selected;
        if (go == null)
        {
            var cam = Ctx.ActiveScene is { } s ? Camera.FindMain(s) : null;
            _camPos = cam?.Transform.Position ?? Vector2.Zero;
            float aspect = Ctx.Project is { } p ? p.WindowWidth / (float)Math.Max(1, p.WindowHeight) : 16f / 9f;
            float viewH = cam != null ? cam.ViewHeight / Math.Max(0.001f, cam.Zoom) : 720f;
            _zoom = Math.Clamp(Math.Min(_size.Y / viewH, _size.X / (viewH * aspect)) * 0.9f, 0.05f, 20f);
            return;
        }
        _camPos = go.Transform.Position;
        var b = GetBounds(go);
        if (b is { } bounds && bounds.Size.X > 0 && bounds.Size.Y > 0)
        {
            _camPos = bounds.Center;
            _zoom = Math.Clamp(Math.Min(_size.X / bounds.Size.X, _size.Y / bounds.Size.Y) * 0.5f, 0.05f, 20f);
        }
    }

    private void HandleShortcuts()
    {
        if (!ImGui.IsWindowFocused() || ImGui.GetIO().WantTextInput || ImGui.GetIO().KeyCtrl) return;
        if (ImGui.IsKeyPressed(ImGuiKey.W)) { Ctx.Tool = TransformTool.Move; Ctx.TilePaint.Active = false; }
        if (ImGui.IsKeyPressed(ImGuiKey.E)) { Ctx.Tool = TransformTool.Rotate; Ctx.TilePaint.Active = false; }
        if (ImGui.IsKeyPressed(ImGuiKey.R)) { Ctx.Tool = TransformTool.Scale; Ctx.TilePaint.Active = false; }
        if (ImGui.IsKeyPressed(ImGuiKey.Escape)) Ctx.TilePaint.Active = false;
        if (ImGui.IsKeyPressed(ImGuiKey.B) && Ctx.Selected?.GetComponent<Tilemap>() != null)
        {
            Ctx.TilePaint.Active = true;
            if (Ctx.TilePaint.Tool is TileTool.Erase or TileTool.Pick) Ctx.TilePaint.Tool = TileTool.Paint;
        }
        if (ImGui.IsKeyPressed(ImGuiKey.F)) FrameSelected();
    }

    // ---- mouse ------------------------------------------------------------------------

    private void HandleMouse()
    {
        var io = ImGui.GetIO();
        var mouse = MouseLocal;

        if (_hovered && io.MouseWheel != 0)
        {
            var before = ScreenToWorld(mouse);
            _zoom = Math.Clamp(_zoom * MathF.Pow(1.15f, io.MouseWheel), 0.02f, 40f);
            var after = ScreenToWorld(mouse);
            _camPos += before - after;
        }

        if (_hovered && (ImGui.IsMouseClicked(ImGuiMouseButton.Right) || ImGui.IsMouseClicked(ImGuiMouseButton.Middle)))
            _drag = Drag.Pan;
        if (_drag == Drag.Pan)
        {
            _camPos -= io.MouseDelta.ToXna() / _zoom;
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Right) && !ImGui.IsMouseDown(ImGuiMouseButton.Middle)) _drag = Drag.None;
            return;
        }

        if (Ctx.PaintingTilemap is { } map)
        {
            _drag = Drag.None;
            HandleTilePainting(map, mouse);
            return;
        }
        _tileStroke = false;
        _tileHoverCell = null;

        if (_hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) BeginLeftDrag(mouse);

        if (_drag != Drag.None && ImGui.IsMouseDown(ImGuiMouseButton.Left)) UpdateDrag(mouse);
        else if (_drag != Drag.None && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) _drag = Drag.None;
    }

    // ---- tile painting ------------------------------------------------------------------

    private bool TileEraseHeld =>
        Ctx.TilePaint.Tool == TileTool.Erase || (ImGui.GetIO().KeyShift && Ctx.TilePaint.Tool is TileTool.Paint or TileTool.Rectangle);

    private void HandleTilePainting(Tilemap map, Vector2 mouse)
    {
        var state = Ctx.TilePaint;
        var cell = map.WorldToCell(ScreenToWorld(mouse));
        _tileHoverCell = _hovered || _tileStroke ? cell : null;
        bool erase = TileEraseHeld;

        if (_hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (state.Tool == TileTool.Pick)
            {
                int picked = map.GetTile(cell);
                if (picked >= 0) { state.Tile = picked; state.Tool = TileTool.Paint; }
                return;
            }
            _tileStroke = true;
            _tileStrokeRecorded = false;
            _tileRectStart = cell;
            _tileLastCell = null;
        }
        if (!_tileStroke) return;

        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            if (state.Tool == TileTool.Rectangle) return;
            // Paint every cell between the last mouse position and this one, so fast strokes leave no gaps.
            foreach (var c in CellLine(_tileLastCell ?? cell, cell))
            {
                int tile = erase ? -1 : state.Tile;
                if (map.GetTile(c) == tile) continue;
                RecordTileStroke(erase ? "Erase Tiles" : "Paint Tiles");
                map.SetTile(c, tile);
            }
            _tileLastCell = cell;
        }
        else
        {
            if (state.Tool == TileTool.Rectangle)
            {
                RecordTileStroke(erase ? "Erase Tiles" : "Fill Tiles");
                map.Fill(_tileRectStart, cell, erase ? -1 : state.Tile);
            }
            _tileStroke = false;
        }
    }

    /// <summary>One undo step per stroke, recorded just before its first change.</summary>
    private void RecordTileStroke(string label)
    {
        if (_tileStrokeRecorded) return;
        Ctx.RecordUndo(label);
        _tileStrokeRecorded = true;
    }

    private static IEnumerable<Point> CellLine(Point a, Point b)
    {
        int dx = Math.Abs(b.X - a.X), dy = -Math.Abs(b.Y - a.Y);
        int sx = a.X < b.X ? 1 : -1, sy = a.Y < b.Y ? 1 : -1, err = dx + dy;
        while (true)
        {
            yield return a;
            if (a == b) yield break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; a.X += sx; }
            if (e2 <= dx) { err += dx; a.Y += sy; }
        }
    }

    private void DrawTileCursor(ImDrawListPtr dl, Tilemap map)
    {
        if (_tileHoverCell is not { } cell) return;

        var state = Ctx.TilePaint;
        bool erase = TileEraseHeld;
        var area = state.Tool == TileTool.Rectangle && _tileStroke
            ? new Rectangle(Math.Min(_tileRectStart.X, cell.X), Math.Min(_tileRectStart.Y, cell.Y),
                            Math.Abs(cell.X - _tileRectStart.X) + 1, Math.Abs(cell.Y - _tileRectStart.Y) + 1)
            : new Rectangle(cell.X, cell.Y, 1, 1);

        if (!erase && state.Tool != TileTool.Pick && Ctx.Assets?.GetTexture(map.Tileset) is { } tex && !string.IsNullOrEmpty(map.Tileset))
        {
            // A see-through preview of the tile in every cell it would paint (up to a sensible number).
            var (uv0, uv1) = TilePalette.TileUv(map, state.Tile, tex);
            var id = _imgui.BindTexture(tex);
            uint tint = ImGui.GetColorU32(new Num.Vector4(1, 1, 1, 0.65f));
            if (area.Width * area.Height <= 4096)
                for (int y = area.Top; y < area.Bottom; y++)
                    for (int x = area.Left; x < area.Right; x++)
                    {
                        var q = CellQuad(map, new Rectangle(x, y, 1, 1));
                        dl.AddImageQuad(id, q[0], q[1], q[2], q[3], uv0, new Num.Vector2(uv1.X, uv0.Y), uv1, new Num.Vector2(uv0.X, uv1.Y), tint);
                    }
        }
        var color = erase ? new Color(255, 90, 80) : state.Tool == TileTool.Pick ? new Color(120, 220, 255) : Gui.Accent.ToXna();
        DrawCellRect(dl, map, area, color, erase);
    }

    private Num.Vector2[] CellQuad(Tilemap map, Rectangle cells)
    {
        var a = map.CellToLocal(cells.Location);
        var b = map.CellToLocal(new Point(cells.Right, cells.Bottom));
        var t = map.Transform;
        Num.Vector2 S(Vector2 local) => WorldToScreen(t.TransformPoint(local)).ToNum() + _imageMin;
        return new[] { S(a), S(new Vector2(b.X, a.Y)), S(b), S(new Vector2(a.X, b.Y)) };
    }

    private void DrawCellRect(ImDrawListPtr dl, Tilemap map, Rectangle cells, Color color, bool cross)
    {
        var q = CellQuad(map, cells);
        uint c = color.ToU32();
        dl.AddQuad(q[0], q[1], q[2], q[3], c, 2f);
        if (cross)
        {
            dl.AddLine(q[0], q[2], c, 1.5f);
            dl.AddLine(q[1], q[3], c, 1.5f);
        }
    }

    private void BeginLeftDrag(Vector2 mouse)
    {
        _dragRecorded = false;
        _dragStartMouse = mouse;
        var sel = Ctx.Selected;
        var handle = sel != null ? HitHandle(sel, mouse) : Drag.None;
        if (handle == Drag.None)
        {
            var picked = Pick(ScreenToWorld(mouse));
            Ctx.Select(picked);
            sel = picked;
            handle = picked != null ? Drag.PendingSelect : Drag.None;
        }
        _drag = handle;
        if (sel == null) return;
        _dragStartPos = sel.Transform.Position;
        _dragStartRot = sel.Transform.Rotation;
        _dragStartScale = sel.Transform.LocalScale;
        var o = WorldToScreen(_dragStartPos);
        _dragStartAngle = MathF.Atan2(mouse.Y - o.Y, mouse.X - o.X);
    }

    private void UpdateDrag(Vector2 mouse)
    {
        var go = Ctx.Selected;
        if (go == null || go.IsDestroyed) { _drag = Drag.None; return; }

        if (_drag == Drag.PendingSelect)
        {
            if (Vector2.Distance(mouse, _dragStartMouse) < 4) return;
            _drag = Drag.MoveFree; // clicked an object and started dragging it
        }
        if (!_dragRecorded)
        {
            if (Vector2.Distance(mouse, _dragStartMouse) < 1) return;
            Ctx.RecordUndo(_drag is Drag.Rotate ? "Rotate" : _drag is Drag.ScaleX or Drag.ScaleY or Drag.ScaleUniform ? "Scale" : "Move");
            _dragRecorded = true;
        }

        bool snap = Ctx.Settings.SnapToGrid ^ ImGui.GetIO().KeyCtrl;
        var deltaWorld = (mouse - _dragStartMouse) / _zoom;
        var t = go.Transform;

        switch (_drag)
        {
            case Drag.MoveFree:
            case Drag.MoveX:
            case Drag.MoveY:
                if (_drag == Drag.MoveX) deltaWorld.Y = 0;
                if (_drag == Drag.MoveY) deltaWorld.X = 0;
                var p = _dragStartPos + deltaWorld;
                if (snap)
                {
                    float g = Ctx.Settings.GridSize;
                    if (_drag != Drag.MoveY) p.X = MathF.Round(p.X / g) * g;
                    if (_drag != Drag.MoveX) p.Y = MathF.Round(p.Y / g) * g;
                }
                t.Position = p;
                break;
            case Drag.Rotate:
                var o = WorldToScreen(_dragStartPos);
                float angle = MathF.Atan2(mouse.Y - o.Y, mouse.X - o.X);
                float rot = _dragStartRot + (angle - _dragStartAngle) * MathUtil.Rad2Deg;
                if (snap) rot = MathF.Round(rot / 15f) * 15f;
                t.Rotation = rot;
                break;
            case Drag.ScaleX:
            case Drag.ScaleY:
            case Drag.ScaleUniform:
                var d = (mouse - _dragStartMouse) / HandleLength;
                var s = _dragStartScale;
                float k = _drag switch
                {
                    Drag.ScaleX => 1 + d.X,
                    Drag.ScaleY => 1 - d.Y,
                    _ => 1 + (d.X - d.Y) * 0.5f,
                };
                if (snap) k = MathF.Round(k * 4) / 4;
                if (_drag != Drag.ScaleY) s.X = _dragStartScale.X * k;
                if (_drag != Drag.ScaleX) s.Y = _dragStartScale.Y * k;
                t.LocalScale = s;
                break;
        }
    }

    private Drag HitHandle(GameObject go, Vector2 mouse)
    {
        var o = WorldToScreen(go.Transform.Position);
        switch (Ctx.Tool)
        {
            case TransformTool.Move:
                if (Math.Abs(mouse.X - o.X) < 8 && Math.Abs(mouse.Y - o.Y) < 8) return Drag.MoveFree;
                if (DistToSegment(mouse, o, o + new Vector2(HandleLength, 0)) < 6) return Drag.MoveX;
                if (DistToSegment(mouse, o, o - new Vector2(0, HandleLength)) < 6) return Drag.MoveY;
                break;
            case TransformTool.Rotate:
                if (Math.Abs(Vector2.Distance(mouse, o) - HandleLength) < 7) return Drag.Rotate;
                break;
            case TransformTool.Scale:
                if (Math.Abs(mouse.X - o.X) < 8 && Math.Abs(mouse.Y - o.Y) < 8) return Drag.ScaleUniform;
                if (DistToSegment(mouse, o, o + new Vector2(HandleLength, 0)) < 6) return Drag.ScaleX;
                if (DistToSegment(mouse, o, o - new Vector2(0, HandleLength)) < 6) return Drag.ScaleY;
                break;
        }
        return Drag.None;
    }

    private static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>The topmost object under a world point.</summary>
    private GameObject? Pick(Vector2 world)
    {
        var scene = Ctx.ActiveScene;
        if (scene == null) return null;
        var renderers = SceneRenderer.CollectRenderers(scene);
        for (int i = renderers.Count - 1; i >= 0; i--)
            if (renderers[i].GetBounds() is { } b && b.Contains(world))
                return renderers[i].GameObject;
        foreach (var go in scene.HierarchyOrder().Reverse())
        {
            if (!go.ActiveInHierarchy) continue;
            foreach (var col in go.GetComponents<Collider2D>())
                if (col.GetBounds().Contains(world)) return go;
            if (Vector2.Distance(go.Transform.Position, world) * _zoom < 10) return go;
        }
        return null;
    }

    private static Bounds? GetBounds(GameObject go)
    {
        Bounds? result = null;
        foreach (var g in Scene.HierarchyOrderOf(go))
        {
            foreach (var r in g.GetComponents<Renderer>())
                if (r.GetBounds() is { } b) result = result?.Encapsulate(b) ?? b;
            foreach (var c in g.GetComponents<Collider2D>())
            {
                var b = c.GetBounds();
                result = result?.Encapsulate(b) ?? b;
            }
        }
        return result;
    }

    private void OnAssetDropped(string asset)
    {
        var world = ScreenToWorld(MouseLocal);
        if (Ctx.Settings.SnapToGrid)
        {
            float g = Ctx.Settings.GridSize;
            world = new Vector2(MathF.Round(world.X / g) * g, MathF.Round(world.Y / g) * g);
        }
        var ext = Path.GetExtension(asset).ToLowerInvariant();
        if (AssetManager.TextureExtensions.Contains(ext)) Ctx.CreateSprite(asset, world);
        else if (ext == ".prefab") Ctx.InstantiatePrefab(asset, world);
        else if (ext == ".scene") Ctx.OpenScene(asset);
    }

    // ---- drawing ----------------------------------------------------------------------

    private void DrawHandles(ImDrawListPtr dl)
    {
        var go = Ctx.Selected;
        if (go == null || go.IsDestroyed || go.Scene != Ctx.ActiveScene) return;
        var o = (WorldToScreen(go.Transform.Position).ToNum() + _imageMin);

        // Selection outline.
        if (GetBounds(go) is { } b)
        {
            var min = WorldToScreen(b.Min).ToNum() + _imageMin;
            var max = WorldToScreen(b.Max).ToNum() + _imageMin;
            dl.AddRect(min - new Num.Vector2(2), max + new Num.Vector2(2), new Color(255, 160, 40).ToU32(), 0, 0, 1.5f);
        }

        var mouse = MouseLocal;
        var hot = _drag != Drag.None && _drag != Drag.PendingSelect ? _drag : (_hovered ? HitHandle(go, mouse) : Drag.None);
        uint Col(Drag d, Color c) => (hot == d ? Color.Yellow : c).ToU32();
        var red = new Color(240, 80, 80);
        var green = new Color(90, 220, 90);
        var blue = new Color(90, 160, 255);
        var x = o + new Num.Vector2(HandleLength, 0);
        var y = o - new Num.Vector2(0, HandleLength);

        switch (Ctx.Tool)
        {
            case TransformTool.Move:
                dl.AddLine(o, x, Col(Drag.MoveX, red), 3);
                dl.AddTriangleFilled(x + new Num.Vector2(10, 0), x + new Num.Vector2(-2, -6), x + new Num.Vector2(-2, 6), Col(Drag.MoveX, red));
                dl.AddLine(o, y, Col(Drag.MoveY, green), 3);
                dl.AddTriangleFilled(y + new Num.Vector2(0, -10), y + new Num.Vector2(-6, 2), y + new Num.Vector2(6, 2), Col(Drag.MoveY, green));
                dl.AddRectFilled(o - new Num.Vector2(6), o + new Num.Vector2(6), Col(Drag.MoveFree, blue with { A = 200 }));
                break;
            case TransformTool.Rotate:
                dl.AddCircle(o, HandleLength, Col(Drag.Rotate, blue), 48, 3);
                var dir = MathUtil.Rotate(Vector2.UnitX, go.Transform.RotationRadians).ToNum();
                dl.AddLine(o, o + dir * HandleLength, Col(Drag.Rotate, blue), 2);
                break;
            case TransformTool.Scale:
                dl.AddLine(o, x, Col(Drag.ScaleX, red), 3);
                dl.AddRectFilled(x - new Num.Vector2(5), x + new Num.Vector2(5), Col(Drag.ScaleX, red));
                dl.AddLine(o, y, Col(Drag.ScaleY, green), 3);
                dl.AddRectFilled(y - new Num.Vector2(5), y + new Num.Vector2(5), Col(Drag.ScaleY, green));
                dl.AddRectFilled(o - new Num.Vector2(6), o + new Num.Vector2(6), Col(Drag.ScaleUniform, Color.White));
                break;
        }
    }

    private void DrawOverlay(ImDrawListPtr dl)
    {
        var scene = Ctx.ActiveScene!;
        // Label cameras so empty objects are findable.
        foreach (var go in scene.HierarchyOrder())
        {
            if (!go.ActiveInHierarchy || go.GetComponent<Camera>() == null) continue;
            var p = WorldToScreen(go.Transform.Position).ToNum() + _imageMin;
            dl.AddText(p + new Num.Vector2(6, -18), new Color(200, 200, 255).ToU32(), "Camera");
        }
        var world = ScreenToWorld(MouseLocal);
        if (_hovered)
        {
            var text = $"{world.X:0}, {world.Y:0}";
            dl.AddText(_imageMin + new Num.Vector2(8, _size.Y - 20), new Color(220, 220, 220, 180).ToU32(), text);
        }
        if (Ctx.IsPlaying)
            dl.AddText(_imageMin + new Num.Vector2(8, 6), Color.Orange.ToU32(), Ctx.PlayState == PlayState.Paused ? "PAUSED" : "PLAYING");
        else if (Ctx.PaintingTilemap != null)
            dl.AddText(_imageMin + new Num.Vector2(8, 6), Gui.Accent.ToXna().ToU32(),
                $"Painting tiles ({TilePalette.ToolName(Ctx.TilePaint.Tool)}): Shift erases, right-drag pans, Esc stops");
    }

    /// <summary>Called after layout: draws the scene into the render target.</summary>
    public void Render()
    {
        if (!Open || _target.Target == null) return;
        var gd = Ctx.GraphicsDevice;
        gd.SetRenderTarget(_target.Target);
        gd.Clear(new Color(38, 38, 44));
        var scene = Ctx.ActiveScene;
        if (scene != null)
        {
            var view = View;
            float px = 1f / _zoom;
            var ctx = new RenderContext { GraphicsDevice = gd, SpriteBatch = _batch, Assets = scene.Assets, View = view, PixelSize = px };

            if (Ctx.Settings.ShowGrid) DrawGrid(ctx);
            SceneRenderer.Draw(scene, gd, _batch, view, px, Ctx.Project?.PixelArt ?? false);
            SceneRenderer.DrawGizmos(scene, ctx, g => DrawCameraFrames(scene, g), componentGizmos: Ctx.Settings.ShowColliders);
        }
        gd.SetRenderTarget(null);
    }

    private void DrawGrid(RenderContext ctx)
    {
        float step = Math.Max(1, Ctx.Settings.GridSize);
        while (step * _zoom < 12) step *= 4;
        var min = ScreenToWorld(Vector2.Zero);
        var max = ScreenToWorld(_size);
        _batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, RasterizerState.CullNone, null, ctx.View);
        var g = new Gizmos(ctx);
        var minor = new Color(255, 255, 255, 14);
        var major = new Color(255, 255, 255, 30);
        int i0 = (int)MathF.Floor(min.X / step), i1 = (int)MathF.Ceiling(max.X / step);
        for (int i = i0; i <= i1; i++) g.Line(new Vector2(i * step, min.Y), new Vector2(i * step, max.Y), i % 4 == 0 ? major : minor, 1);
        int j0 = (int)MathF.Floor(min.Y / step), j1 = (int)MathF.Ceiling(max.Y / step);
        for (int j = j0; j <= j1; j++) g.Line(new Vector2(min.X, j * step), new Vector2(max.X, j * step), j % 4 == 0 ? major : minor, 1);
        g.Line(new Vector2(0, min.Y), new Vector2(0, max.Y), new Color(90, 220, 90, 70), 1);
        g.Line(new Vector2(min.X, 0), new Vector2(max.X, 0), new Color(240, 80, 80, 70), 1);
        _batch.End();
    }

    private void DrawCameraFrames(Scene scene, Gizmos g)
    {
        float aspect = Ctx.Project is { } p ? p.WindowWidth / (float)Math.Max(1, p.WindowHeight) : 16f / 9f;
        var main = Camera.FindMain(scene);
        foreach (var cam in scene.FindObjectsOfType<Camera>())
        {
            if (!cam.GameObject.ActiveInHierarchy) continue;
            g.Polygon(cam.GetWorldCorners(aspect), cam == main ? new Color(255, 255, 255, 200) : new Color(160, 160, 160, 120), 1.5f);
        }
    }

    public void Dispose()
    {
        _target.Dispose();
        _batch.Dispose();
    }
}
