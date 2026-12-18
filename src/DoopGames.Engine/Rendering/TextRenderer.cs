using FontStashSharp;
using Microsoft.Xna.Framework;

namespace DoopGames;

public enum TextAlignment { Left, Center, Right }

/// <summary>
/// Draws text with any TrueType font (or the built-in one). For a HUD such as a score counter,
/// make the text a child of the Camera object so it moves with the view.
/// </summary>
[AddComponentMenu("Rendering/Text Renderer")]
public sealed class TextRenderer : Renderer
{
    [Multiline]
    public string Text { get; set; } = "Hello!";

    [AssetPath(AssetKind.Font), Tooltip("A .ttf or .otf file. Leave empty for the built-in font.")]
    public string Font { get; set; } = "";

    [Range(4, 256), Tooltip("Height of a line of text, in pixels.")]
    public float FontSize { get; set; } = 32;

    [Tooltip("How lines line up with each other and with the pivot.")]
    public TextAlignment Alignment { get; set; } = TextAlignment.Center;

    [Tooltip("Which point of the text block sits at the object's position. (0.5, 0.5) is the centre.")]
    public Vector2 Pivot { get; set; } = new(0.5f, 0.5f);

    [Tooltip("Extra space between letters, in pixels.")]
    public float LetterSpacing { get; set; }

    [Tooltip("Extra space between lines, in pixels.")]
    public float LineSpacing { get; set; }

    [Header("Drop shadow")]
    public bool Shadow { get; set; }
    public Vector2 ShadowOffset { get; set; } = new(2, 2);
    public Color ShadowColor { get; set; } = new(0, 0, 0, 160);

    public override bool AlwaysSmooth => true;

    private SpriteFontBase? GetFont() =>
        Scene?.Assets is { } assets ? assets.GetFont(Font).GetFont(Math.Clamp(FontSize, 1, 512)) : null;

    private string[] Lines => (Text ?? "").Replace("\r\n", "\n").Split('\n');

    /// <summary>The size of the text block in local pixels (before the object's scale).</summary>
    public Vector2 MeasureText()
    {
        var font = GetFont();
        if (font == null) return Vector2.Zero;
        return Measure(font, Lines, out _);
    }

    private Vector2 Measure(SpriteFontBase font, string[] lines, out float[] widths)
    {
        widths = new float[lines.Length];
        float w = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            widths[i] = lines[i].Length == 0 ? 0 : font.MeasureString(lines[i], null, LetterSpacing).X;
            w = MathF.Max(w, widths[i]);
        }
        return new Vector2(w, LineHeight(font) * lines.Length - LineSpacing);
    }

    private float LineHeight(SpriteFontBase font) => font.LineHeight + LineSpacing;

    public override void Draw(RenderContext ctx)
    {
        var font = GetFont();
        if (font == null || string.IsNullOrEmpty(Text)) return;
        var lines = Lines;
        var size = Measure(font, lines, out var widths);
        var (scale, _) = SplitFlip(Transform.Scale, false, false);
        float rotation = Transform.RotationRadians;
        var color = DrawColor;
        var shadow = Color.FromNonPremultiplied(ShadowColor.R, ShadowColor.G, ShadowColor.B, ShadowColor.A * Color.A / 255);
        var blockOrigin = size * Pivot;

        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length == 0) continue;
            float x = Alignment switch
            {
                TextAlignment.Center => (size.X - widths[i]) / 2,
                TextAlignment.Right => size.X - widths[i],
                _ => 0,
            };
            // Each line is drawn with an origin relative to the whole block, so rotation and scale act on the block.
            var origin = blockOrigin - new Vector2(x, i * LineHeight(font));
            if (Shadow)
            {
                var offset = MathUtil.Rotate(ShadowOffset * scale, rotation);
                font.DrawText(ctx.SpriteBatch, lines[i], Transform.Position + offset, shadow, rotation, origin, scale, 0f, LetterSpacing);
            }
            font.DrawText(ctx.SpriteBatch, lines[i], Transform.Position, color, rotation, origin, scale, 0f, LetterSpacing);
        }
    }

    public override Bounds? GetBounds()
    {
        var size = MeasureText();
        if (size == Vector2.Zero) return null;
        var min = -size * Pivot;
        return LocalRectToWorld(min, min + size);
    }
}
