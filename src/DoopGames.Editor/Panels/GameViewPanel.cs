using DoopGames.Editor.ImGuiSupport;
using DoopGames.Rendering;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Num = System.Numerics;

namespace DoopGames.Editor.Panels;

/// <summary>Shows the game through the main camera, letterboxed to the project's aspect ratio. Click it to give the game input.</summary>
public sealed class GameViewPanel : Panel, IDisposable
{
    private readonly ViewportTarget _target;
    private readonly SpriteBatch _batch;
    private Vector2 _size = Vector2.One;

    public GameViewPanel(EditorContext ctx, ImGuiRenderer imgui) : base(ctx, "Game")
    {
        _target = new ViewportTarget(ctx.GraphicsDevice, imgui);
        _batch = new SpriteBatch(ctx.GraphicsDevice);
    }

    public Vector2 ViewportSize => _size;

    protected override void PushStyle() => ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Num.Vector2.Zero);
    protected override void PopStyle() => ImGui.PopStyleVar();
    protected override ImGuiWindowFlags WindowFlags => ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

    protected override void Draw()
    {
        var avail = ImGui.GetContentRegionAvail();
        // Same rule as the built game: keep the project's shape with bars, or fill the space.
        float aspect = Ctx.Project is { } p ? p.WindowWidth / (float)Math.Max(1, p.WindowHeight) : 16f / 9f;
        var size = new Num.Vector2(avail.X, avail.X / aspect);
        if (size.Y > avail.Y) size = new Num.Vector2(avail.Y * aspect, avail.Y);
        if (Ctx.Project is { KeepAspectRatio: false }) size = avail;
        size = new Num.Vector2(MathF.Max(1, MathF.Floor(size.X)), MathF.Max(1, MathF.Floor(size.Y)));
        _size = size.ToXna();
        _target.Ensure((int)size.X, (int)size.Y, Ctx.Project?.Antialiasing ?? true);

        var offset = (avail - size) / 2;
        var start = ImGui.GetCursorScreenPos();
        var min = start + offset;
        ImGui.SetCursorScreenPos(min);
        ImGui.InvisibleButton("##game", size);
        bool hovered = ImGui.IsItemHovered();
        ImGui.GetWindowDrawList().AddRectFilled(start, start + avail, ImGui.GetColorU32(new Num.Vector4(0, 0, 0, 1)));
        ImGui.GetWindowDrawList().AddImage(_target.TextureId, min, min + size);

        bool focused = ImGui.IsWindowFocused();
        Input.Enabled = Ctx.IsPlaying && focused;
        // The window's client area starts at (0,0) in ImGui screen space, so this maps straight to mouse coordinates.
        Input.ViewportBounds = new Rectangle((int)min.X, (int)min.Y, (int)size.X, (int)size.Y);

        var dl = ImGui.GetWindowDrawList();
        if (Ctx.IsPlaying && !focused)
            dl.AddText(min + new Num.Vector2(8, 6), new Color(255, 200, 80).ToU32(), "Click here to control the game");
        else if (!Ctx.IsPlaying && hovered)
            dl.AddText(min + new Num.Vector2(8, 6), new Color(200, 200, 200, 160).ToU32(), "Preview through the main camera. Press Play to run.");
        if (Ctx.ActiveScene != null && Camera.FindMain(Ctx.ActiveScene) == null)
            dl.AddText(min + new Num.Vector2(8, 24), new Color(255, 120, 120).ToU32(), "No camera in the scene: add one (GameObject > Camera).");
    }

    public void Render()
    {
        if (!Open || _target.Target == null) return;
        var gd = Ctx.GraphicsDevice;
        gd.SetRenderTarget(_target.Target);
        if (Ctx.IsPlaying && Ctx.Runtime != null) Ctx.Runtime.Draw(_size);
        else if (Ctx.EditScene != null) SceneRenderer.DrawGame(Ctx.EditScene, gd, _batch, _size, Ctx.Project?.PixelArt ?? false);
        else gd.Clear(Color.Black);
        gd.SetRenderTarget(null);
    }

    public void Dispose()
    {
        _target.Dispose();
        _batch.Dispose();
    }
}
