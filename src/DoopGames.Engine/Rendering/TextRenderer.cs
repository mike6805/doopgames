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

    [Header("Button prompts"), Tooltip("Icons for [Jump], [Fire], [Move], [Pad.A], [Key.Space]... Auto shows the device the player is using; " +
                                        "pick one to preview it. Write [[ for a plain [.")]
    public PromptStyle Prompts { get; set; } = PromptStyle.Auto;

    private FontSystem? Fonts => Scene?.Assets?.GetFont(Font);

    private SpriteFontBase? GetFont() => Fonts?.GetFont(Math.Clamp(FontSize, 1, 512));

    private string[] Lines => (Text ?? "").Replace("\r\n", "\n").Split('\n');

    /// <summary>The size of the text block in local pixels (before the object's scale).</summary>
    public Vector2 MeasureText()
    {
        var font = GetFont();
        if (font == null || Fonts is not { } fonts) return Vector2.Zero;
        return Measure(font, fonts, Layout(Lines), out _);
    }

    /// <summary>Each line split into text and button icons (one plain run when there are no prompts).</summary>
    private List<ButtonPrompts.Run>[] Layout(string[] lines) =>
        lines.Select(l => ButtonPrompts.MightHavePrompts(l) ? ButtonPrompts.Split(l, Prompts) : new List<ButtonPrompts.Run> { new(l, null) }).ToArray();

    private float IconHeight => Math.Clamp(FontSize, 1, 512) * 1.1f;
    private float IconGap => IconHeight * 0.12f;

    private float RunWidth(SpriteFontBase font, FontSystem fonts, ButtonPrompts.Run run) => run.Glyph != null
        ? ButtonPrompts.Measure(run.Glyph, IconHeight, Prompts, fonts) + 2 * IconGap
        : string.IsNullOrEmpty(run.Text) ? 0 : font.MeasureString(run.Text, null, LetterSpacing).X;

    private Vector2 Measure(SpriteFontBase font, FontSystem fonts, List<ButtonPrompts.Run>[] lines, out float[] widths)
    {
        widths = new float[lines.Length];
        float w = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            widths[i] = lines[i].Sum(r => RunWidth(font, fonts, r));
            w = MathF.Max(w, widths[i]);
        }
        return new Vector2(w, LineHeight(font) * lines.Length - LineSpacing);
    }

    private float LineHeight(SpriteFontBase font) => font.LineHeight + LineSpacing;

    public override void Draw(RenderContext ctx)
    {
        var font = GetFont();
        if (font == null || Fonts is not { } fonts || string.IsNullOrEmpty(Text)) return;
        var lines = Layout(Lines);
        var size = Measure(font, fonts, lines, out var widths);
        var (scale, _) = SplitFlip(Transform.Scale, false, false);
        float rotation = Transform.RotationRadians;
        var color = DrawColor;
        var shadow = Color.FromNonPremultiplied(ShadowColor.R, ShadowColor.G, ShadowColor.B, ShadowColor.A * Color.A / 255);
        var blockOrigin = size * Pivot;
        var shadowOffset = MathUtil.Rotate(ShadowOffset * scale, rotation);
        // A point in the text block (0,0 = its top-left corner) in the world: rotation and scale act on the whole block.
        Vector2 ToWorld(Vector2 local) => Transform.Position + MathUtil.Rotate((local - blockOrigin) * scale, rotation);

        for (int i = 0; i < lines.Length; i++)
        {
            float x = Alignment switch
            {
                TextAlignment.Center => (size.X - widths[i]) / 2,
                TextAlignment.Right => size.X - widths[i],
                _ => 0,
            };
            float y = i * LineHeight(font);
            foreach (var run in lines[i])
            {
                float w = RunWidth(font, fonts, run);
                if (run.Glyph != null)
                {
                    // Icons sit centred on the line's capital letters.
                    float iconY = y + font.LineHeight * 0.52f - IconHeight * 0.5f;
                    var at = ToWorld(new Vector2(x + IconGap, iconY));
                    float alpha = Color.A / 255f;
                    ButtonPrompts.Draw(ctx.SpriteBatch, ctx.Primitives, fonts, run.Glyph, at, IconHeight, Prompts, rotation, scale, alpha);
                }
                else if (!string.IsNullOrEmpty(run.Text))
                {
                    var at = ToWorld(new Vector2(x, y));
                    if (Shadow) font.DrawText(ctx.SpriteBatch, run.Text, at + shadowOffset, shadow, rotation, Vector2.Zero, scale, 0f, LetterSpacing);
                    font.DrawText(ctx.SpriteBatch, run.Text, at, color, rotation, Vector2.Zero, scale, 0f, LetterSpacing);
                }
                x += w;
            }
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
