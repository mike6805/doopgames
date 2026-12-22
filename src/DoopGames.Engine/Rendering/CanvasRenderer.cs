using Microsoft.Xna.Framework;

namespace DoopGames;

/// <summary>
/// Draws with a <see cref="Canvas"/> in code. Subclass it and override <see cref="DrawShapes"/>:
/// <code>
/// public class Sun : CanvasRenderer
/// {
///     public float Radius = 40;
///     public override void DrawShapes(Canvas c)
///     {
///         c.Blend = CanvasBlend.Additive;
///         c.Glow(0, 0, Radius * 2.5f, new Color(255, 180, 60, 140));
///         c.Blend = CanvasBlend.Normal;
///         c.FillCircle(0, 0, Radius, Color.Gold);
///     }
/// }
/// </code>
/// It draws in the object's own coordinates (0,0 is its position) and sorts with sprites by layer like any renderer.
/// It also draws in the Scene view while you edit, and is selected by clicking what it drew.
/// The renderer's Color tints everything it draws.
/// </summary>
public abstract class CanvasRenderer : Renderer
{
    private Bounds? _lastBounds;

    /// <summary>Draw here, in local coordinates. Runs every frame it's visible (also in the editor).</summary>
    public abstract void DrawShapes(Canvas canvas);

    public override bool AlwaysSmooth => true;
    public override bool UsesSpriteBatch => false;

    public override void Draw(RenderContext ctx)
    {
        var canvas = ctx.Canvas;
        canvas.Begin(ctx.View);
        canvas.Transform = Transform.WorldMatrix;
        canvas.Tint = Color;
        try { DrawShapes(canvas); }
        finally
        {
            _lastBounds = canvas.DrawnBounds;
            canvas.End();
        }
    }

    /// <summary>What it drew last time (for clicking it in the Scene view); a small box at its position before that.</summary>
    public override Bounds? GetBounds() =>
        _lastBounds ?? new Bounds(Transform.Position - new Vector2(16), Transform.Position + new Vector2(16));
}
