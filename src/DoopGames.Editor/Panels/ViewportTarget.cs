using DoopGames.Editor.ImGuiSupport;
using Microsoft.Xna.Framework.Graphics;

namespace DoopGames.Editor.Panels;

/// <summary>A render target shown inside an ImGui window, resized to fit.</summary>
public sealed class ViewportTarget(GraphicsDevice gd, ImGuiRenderer imgui) : IDisposable
{
    public RenderTarget2D? Target { get; private set; }
    private int _samples;
    public IntPtr TextureId { get; private set; }

    /// <summary>Call during layout, before using <see cref="TextureId"/>. The previous frame is already drawn, so the old target can go.</summary>
    public void Ensure(int width, int height, bool antialias = false)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        int samples = antialias ? 4 : 0;
        if (Target != null && Target.Width == width && Target.Height == height && _samples == samples) return;
        _samples = samples;
        if (Target != null)
        {
            imgui.UnbindTexture(Target);
            Target.Dispose();
        }
        Target = new RenderTarget2D(gd, width, height, false, SurfaceFormat.Color, DepthFormat.None, samples, RenderTargetUsage.PreserveContents);
        TextureId = imgui.BindTexture(Target);
    }

    public void Dispose()
    {
        if (Target != null) imgui.UnbindTexture(Target);
        Target?.Dispose();
    }
}
