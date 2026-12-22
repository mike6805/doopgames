using DoopGames.Assets;
using DoopGames.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DoopGames;

/// <summary>Everything a renderer needs to draw itself.</summary>
public sealed class RenderContext
{
    public required GraphicsDevice GraphicsDevice { get; init; }
    public required SpriteBatch SpriteBatch { get; init; }
    public AssetManager? Assets { get; init; }
    public Primitives Primitives => Primitives.For(GraphicsDevice);
    /// <summary>The shared vector canvas (see <see cref="CanvasRenderer"/>).</summary>
    public Canvas Canvas => Canvas.For(GraphicsDevice);
    /// <summary>World-to-screen transform for this pass.</summary>
    public Matrix View { get; init; } = Matrix.Identity;
    /// <summary>How big one screen pixel is in world units (for constant-width lines).</summary>
    public float PixelSize { get; init; } = 1f;
}

/// <summary>Base class for anything that draws. Renderers are drawn by sorting layer, then order in layer, then hierarchy order.</summary>
public abstract class Renderer : Component
{
    [Tooltip("Higher layers draw on top. E.g. 0 = background, 10 = characters, 20 = UI.")]
    public int SortingLayer { get; set; }

    [Tooltip("Draw order within the same sorting layer.")]
    public int OrderInLayer { get; set; }

    /// <summary>Tint (sprites) or fill colour (shapes). Alpha below 255 makes it see-through.</summary>
    public Color Color { get; set; } = Color.White;

    /// <summary><see cref="Color"/> converted to the premultiplied form SpriteBatch expects.</summary>
    protected Color DrawColor => Color.FromNonPremultiplied(Color.R, Color.G, Color.B, Color.A);

    public abstract void Draw(RenderContext context);

    /// <summary>
    /// True for vector-style content (shapes) that should stay smooth even when the project uses pixel-art
    /// (nearest-neighbour) sampling for sprites.
    /// </summary>
    public virtual bool AlwaysSmooth => false;

    /// <summary>False for renderers that draw straight to the GPU (like <see cref="CanvasRenderer"/>): the SpriteBatch is ended around them so draw order is kept.</summary>
    public virtual bool UsesSpriteBatch => true;

    /// <summary>World-space bounds, used for clicking objects in the Scene view.</summary>
    public abstract Bounds? GetBounds();

    /// <summary>Converts a negative scale into a flip, because SpriteBatch can't draw negative scales.</summary>
    protected static (Vector2 scale, SpriteEffects effects) SplitFlip(Vector2 scale, bool flipX, bool flipY)
    {
        var fx = SpriteEffects.None;
        if (scale.X < 0 ^ flipX) fx |= SpriteEffects.FlipHorizontally;
        if (scale.Y < 0 ^ flipY) fx |= SpriteEffects.FlipVertically;
        return (new Vector2(MathF.Abs(scale.X), MathF.Abs(scale.Y)), fx);
    }

    protected Bounds LocalRectToWorld(Vector2 localMin, Vector2 localMax)
    {
        var m = Transform.WorldMatrix;
        Span<Vector2> pts = stackalloc Vector2[4];
        pts[0] = Vector2.Transform(localMin, m);
        pts[1] = Vector2.Transform(new Vector2(localMax.X, localMin.Y), m);
        pts[2] = Vector2.Transform(localMax, m);
        pts[3] = Vector2.Transform(new Vector2(localMin.X, localMax.Y), m);
        return Bounds.FromPoints(pts);
    }
}

/// <summary>Draws an image (or one frame of a sprite sheet).</summary>
[AddComponentMenu("Rendering/Sprite Renderer")]
public sealed class SpriteRenderer : Renderer
{
    [AssetPath(AssetKind.Texture)]
    public string Texture { get; set; } = "";

    [Tooltip("The point the sprite rotates around. (0.5, 0.5) is the centre, (0.5, 1) the bottom middle.")]
    public Vector2 Pivot { get; set; } = new(0.5f, 0.5f);

    public bool FlipX { get; set; }
    public bool FlipY { get; set; }

    [Header("Sprite sheet"), Tooltip("Columns in the sprite sheet (1 for a single image).")]
    public int Columns { get; set; } = 1;
    [Tooltip("Rows in the sprite sheet (1 for a single image).")]
    public int Rows { get; set; } = 1;
    [Tooltip("Which cell of the sheet to show, counting left-to-right, top-to-bottom from 0.")]
    public int Frame { get; set; }

    private Texture2D? Resolve() => Scene?.Assets?.GetTexture(Texture);

    private Rectangle SourceRect(Texture2D tex)
    {
        int cols = Math.Max(1, Columns), rows = Math.Max(1, Rows);
        int w = tex.Width / cols, h = tex.Height / rows;
        int frame = ((Frame % (cols * rows)) + cols * rows) % (cols * rows);
        return new Rectangle(frame % cols * w, frame / cols * h, w, h);
    }

    /// <summary>The size of one frame in pixels, or zero if there's no texture.</summary>
    public Vector2 FrameSize
    {
        get
        {
            var tex = Resolve();
            if (tex == null) return Vector2.Zero;
            var r = SourceRect(tex);
            return new Vector2(r.Width, r.Height);
        }
    }

    public override void Draw(RenderContext ctx)
    {
        var tex = Resolve();
        if (tex == null) return;
        var src = SourceRect(tex);
        var (scale, fx) = SplitFlip(Transform.Scale, FlipX, FlipY);
        var origin = new Vector2(src.Width * Pivot.X, src.Height * Pivot.Y);
        if ((fx & SpriteEffects.FlipHorizontally) != 0) origin.X = src.Width - origin.X;
        if ((fx & SpriteEffects.FlipVertically) != 0) origin.Y = src.Height - origin.Y;
        ctx.SpriteBatch.Draw(tex, Transform.Position, src, DrawColor, Transform.RotationRadians, origin, scale, fx, 0f);
    }

    public override Bounds? GetBounds()
    {
        var size = FrameSize;
        if (size == Vector2.Zero) return null;
        var min = -size * Pivot;
        return LocalRectToWorld(min, min + size);
    }
}

public enum ShapeType { Rectangle, Circle }

/// <summary>Draws a solid rectangle or circle. Handy for prototyping before you have art.</summary>
[AddComponentMenu("Rendering/Shape Renderer")]
public sealed class ShapeRenderer : Renderer
{
    public ShapeType Shape { get; set; } = ShapeType.Rectangle;

    /// <summary>Width and height in pixels.</summary>
    public Vector2 Size { get; set; } = new(64, 64);

    public override bool AlwaysSmooth => true;

    public override void Draw(RenderContext ctx)
    {
        var tex = Shape == ShapeType.Circle ? ctx.Primitives.Circle : ctx.Primitives.Pixel;
        var (scale, _) = SplitFlip(Transform.Scale, false, false);
        var drawScale = new Vector2(Size.X / tex.Width, Size.Y / tex.Height) * scale;
        ctx.SpriteBatch.Draw(tex, Transform.Position, null, DrawColor, Transform.RotationRadians,
            new Vector2(tex.Width / 2f, tex.Height / 2f), drawScale, SpriteEffects.None, 0f);
    }

    public override Bounds? GetBounds() => LocalRectToWorld(-Size / 2, Size / 2);
}
