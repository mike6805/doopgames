using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using DoopGames.Rendering;

namespace DoopGames;

/// <summary>Which icons button prompts show. Auto follows the device the player is using.</summary>
public enum PromptStyle { Auto, Keyboard, Xbox, PlayStation, Nintendo }

/// <summary>Something to draw as a button icon.</summary>
public abstract record ButtonGlyph;
public sealed record KeyGlyph(string Label) : ButtonGlyph;
public sealed record MouseGlyph(MouseButton Button) : ButtonGlyph;
public sealed record PadGlyph(Buttons Button) : ButtonGlyph;
/// <summary>A thumbstick to move (not click): "Move" and "Look".</summary>
public sealed record StickGlyph(bool Left) : ButtonGlyph;

/// <summary>
/// Turns prompts like "Press [Jump] to start" into icons for the device the player is using: Xbox, PlayStation or
/// Nintendo buttons, or keycaps and the mouse. Text Renderers do this automatically.
/// <para>Tokens: an action name (<c>[Jump]</c>, <c>[Fire]</c>, <c>[Submit]</c>, <c>[Cancel]</c>, <c>[Pause]</c>, or any
/// made with <see cref="Input.DefineAction"/>), <c>[Move]</c> / <c>[Look]</c>, or an exact control:
/// <c>[Key.Space]</c>, <c>[Mouse.Left]</c>, <c>[Pad.A]</c>, <c>[Pad.LeftShoulder]</c>, <c>[Pad.DPadUp]</c>.
/// Anything else in brackets is left as text; write <c>[[</c> and <c>]]</c> for plain brackets.</para>
/// </summary>
public static class ButtonPrompts
{
    /// <summary>The style Auto means right now: the active device and the connected controller's family.</summary>
    public static PromptStyle Current => Input.ActiveDevice == InputDevice.Keyboard ? PromptStyle.Keyboard
        : Input.PadStyle switch { PadStyle.PlayStation => PromptStyle.PlayStation, PadStyle.Nintendo => PromptStyle.Nintendo, _ => PromptStyle.Xbox };

    public static PromptStyle Effective(PromptStyle style) => style == PromptStyle.Auto ? Current : style;

    /// <summary>What a token shows in a style, or null if it isn't a prompt (then it stays as text).</summary>
    public static ButtonGlyph? Resolve(string token, PromptStyle style)
    {
        style = Effective(style);
        bool keyboard = style == PromptStyle.Keyboard;
        var t = token.Trim();
        if (t.Equals("Move", StringComparison.OrdinalIgnoreCase)) return keyboard ? new KeyGlyph("WASD") : new StickGlyph(true);
        if (t.Equals("Look", StringComparison.OrdinalIgnoreCase)) return keyboard ? new MouseGlyph(MouseButton.Middle) : new StickGlyph(false);

        int dot = t.IndexOf('.');
        if (dot > 0)
        {
            var kind = t[..dot];
            var name = t[(dot + 1)..];
            if (kind.Equals("Key", StringComparison.OrdinalIgnoreCase) && Enum.TryParse<Keys>(name, true, out var key)) return new KeyGlyph(KeyLabel(key));
            if (kind.Equals("Mouse", StringComparison.OrdinalIgnoreCase) && Enum.TryParse<MouseButton>(name, true, out var mb)) return new MouseGlyph(mb);
            if (kind.Equals("Pad", StringComparison.OrdinalIgnoreCase) && Enum.TryParse<Buttons>(name, true, out var pb)) return new PadGlyph(pb);
            return null;
        }
        if (Input.GetAction(t) is not { } action) return null;
        if (keyboard)
        {
            if (action.Keys.Count > 0) return new KeyGlyph(KeyLabel(action.Keys[0]));
            if (action.MouseButtons.Count > 0) return new MouseGlyph(action.MouseButtons[0]);
            return null;
        }
        return action.PadButtons.Count > 0 ? new PadGlyph(action.PadButtons[0]) : null;
    }

    /// <summary>The text on a keycap: "Space", "Esc", "Ctrl", "↑", "A", "1"...</summary>
    public static string KeyLabel(Keys key) => key switch
    {
        Keys.Escape => "Esc",
        Keys.Back => "Bksp",
        Keys.Enter => "Enter",
        Keys.Space => "Space",
        Keys.Tab => "Tab",
        Keys.LeftShift or Keys.RightShift => "Shift",
        Keys.LeftControl or Keys.RightControl => "Ctrl",
        Keys.LeftAlt or Keys.RightAlt => "Alt",
        Keys.Up => "↑",
        Keys.Down => "↓",
        Keys.Left => "←",
        Keys.Right => "→",
        >= Keys.D0 and <= Keys.D9 => ((int)key - (int)Keys.D0).ToString(),
        >= Keys.NumPad0 and <= Keys.NumPad9 => "Num" + ((int)key - (int)Keys.NumPad0),
        Keys.OemComma => ",",
        Keys.OemPeriod => ".",
        Keys.OemMinus => "-",
        Keys.OemPlus => "=",
        _ => key.ToString(),
    };

    // ---- splitting text ---------------------------------------------------------------

    /// <summary>A piece of a prompt line: text, or an icon.</summary>
    public readonly record struct Run(string? Text, ButtonGlyph? Glyph);

    /// <summary>Splits a line into text and icons.</summary>
    public static List<Run> Split(string line, PromptStyle style)
    {
        var runs = new List<Run>();
        var text = new System.Text.StringBuilder();
        int i = 0;
        while (i < line.Length)
        {
            if (line[i] == '[' && i + 1 < line.Length && line[i + 1] == '[') { text.Append('['); i += 2; continue; }
            if (line[i] == ']' && i + 1 < line.Length && line[i + 1] == ']') { text.Append(']'); i += 2; continue; }
            if (line[i] == '[')
            {
                int end = line.IndexOf(']', i + 1);
                if (end > i + 1 && Resolve(line[(i + 1)..end], style) is { } glyph)
                {
                    if (text.Length > 0) { runs.Add(new Run(text.ToString(), null)); text.Clear(); }
                    runs.Add(new Run(null, glyph));
                    i = end + 1;
                    continue;
                }
            }
            text.Append(line[i]);
            i++;
        }
        if (text.Length > 0) runs.Add(new Run(text.ToString(), null));
        return runs;
    }

    /// <summary>True if a line has anything that could be a prompt (cheap check before splitting).</summary>
    public static bool MightHavePrompts(string text) => text.Contains('[');

    // ---- size -------------------------------------------------------------------------

    /// <summary>The width of an icon drawn <paramref name="height"/> tall.</summary>
    public static float Measure(ButtonGlyph glyph, float height, PromptStyle style, FontSystem fonts)
    {
        style = Effective(style);
        return glyph switch
        {
            KeyGlyph k => MathF.Max(height, LabelWidth(fonts, k.Label, height * KeyTextScale(k.Label)) + height * 0.55f),
            MouseGlyph => height * 0.72f,
            PadGlyph { Button: Buttons.LeftShoulder or Buttons.RightShoulder or Buttons.LeftTrigger or Buttons.RightTrigger or Buttons.Start or Buttons.Back } p =>
                MathF.Max(height * 1.35f, LabelWidth(fonts, PadLabel(p.Button, style), height * 0.42f) + height * 0.5f),
            _ => height,
        };
    }

    private static float KeyTextScale(string label) => label.Length <= 1 ? 0.55f : label.Length <= 5 ? 0.45f : 0.38f;

    private static float LabelWidth(FontSystem fonts, string text, float size) =>
        fonts.GetFont(Math.Max(4, MathF.Round(size))).MeasureString(text).X;

    // ---- drawing ----------------------------------------------------------------------

    /// <summary>
    /// Draws an icon whose top-left corner is at <paramref name="position"/> (world space), <paramref name="height"/> tall
    /// in local units, turned by <paramref name="rotation"/> and scaled by <paramref name="scale"/>. Call inside a SpriteBatch Begin/End.
    /// </summary>
    public static void Draw(SpriteBatch batch, Primitives prims, FontSystem fonts, ButtonGlyph glyph, Vector2 position, float height,
                            PromptStyle style, float rotation = 0, Vector2? scale = null, float alpha = 1)
    {
        style = Effective(style);
        var p = new Painter(batch, prims, fonts, position, rotation, scale ?? Vector2.One, alpha);
        float h = height, w = Measure(glyph, height, style, fonts);
        switch (glyph)
        {
            case KeyGlyph k: DrawKey(p, w, h, k.Label); break;
            case MouseGlyph m: DrawMouse(p, w, h, m.Button); break;
            case StickGlyph s: DrawStick(p, h, s.Left ? StickLabel(true, style, click: false) : StickLabel(false, style, click: false)); break;
            case PadGlyph g: DrawPad(p, w, h, g.Button, style); break;
        }
    }

    private static readonly Color Dark = new(43, 45, 51);
    private static readonly Color Light = new(236, 238, 242);
    private static readonly Color Accent = new(255, 160, 64);

    private static void DrawKey(Painter p, float w, float h, string label)
    {
        p.RoundRect(0, 0, w, h, h * 0.2f, Dark);
        p.RoundRect(h * 0.07f, h * 0.06f, w - h * 0.14f, h * 0.8f, h * 0.15f, Light); // the keycap's top face
        p.Label(label, w / 2, h * 0.46f, h * KeyTextScale(label), Dark);
    }

    private static void DrawMouse(Painter p, float w, float h, MouseButton button)
    {
        p.RoundRect(0, 0, w, h, w * 0.48f, Dark);
        p.RoundRect(w * 0.1f, h * 0.07f, w * 0.8f, h * 0.86f, w * 0.38f, Light);
        // The pressed part: left or right half of the top, or the wheel.
        float top = h * 0.07f, half = h * 0.4f;
        if (button == MouseButton.Left) p.RoundRect(w * 0.1f, top, w * 0.4f, half, w * 0.3f, Accent);
        else if (button == MouseButton.Right) p.RoundRect(w * 0.5f, top, w * 0.4f, half, w * 0.3f, Accent);
        p.Rect(w * 0.49f, top, w * 0.02f, half, Dark);
        p.RoundRect(w * 0.42f, h * 0.18f, w * 0.16f, h * 0.2f, w * 0.08f, button == MouseButton.Middle ? Accent : Dark);
    }

    private static void DrawStick(Painter p, float h, string label)
    {
        p.Circle(h / 2, h / 2, h / 2, Dark);
        p.Circle(h / 2, h / 2, h * 0.36f, new Color(84, 88, 98));
        p.Label(label, h / 2, h * 0.47f, h * (label.Length == 1 ? 0.46f : 0.38f), Color.White);
    }

    private static void DrawPad(Painter p, float w, float h, Buttons b, PromptStyle style)
    {
        switch (b)
        {
            case Buttons.A or Buttons.B or Buttons.X or Buttons.Y:
                DrawFaceButton(p, h, b, style);
                break;
            case Buttons.DPadUp or Buttons.DPadDown or Buttons.DPadLeft or Buttons.DPadRight:
                float t = h * 0.34f, c = (h - t) / 2;
                p.RoundRect(c, 0, t, h, t * 0.25f, Dark);
                p.RoundRect(0, c, h, t, t * 0.25f, Dark);
                var lit = Accent;
                if (b == Buttons.DPadUp) p.RoundRect(c + t * 0.15f, h * 0.05f, t * 0.7f, c, t * 0.2f, lit);
                if (b == Buttons.DPadDown) p.RoundRect(c + t * 0.15f, c + t - h * 0.02f, t * 0.7f, c - h * 0.03f, t * 0.2f, lit);
                if (b == Buttons.DPadLeft) p.RoundRect(h * 0.05f, c + t * 0.15f, c, t * 0.7f, t * 0.2f, lit);
                if (b == Buttons.DPadRight) p.RoundRect(c + t - h * 0.02f, c + t * 0.15f, c - h * 0.03f, t * 0.7f, t * 0.2f, lit);
                break;
            case Buttons.LeftStick or Buttons.RightStick:
                DrawStick(p, h, StickLabel(b == Buttons.LeftStick, style, click: true));
                break;
            default:
                // Shoulders, triggers, Start/Back: a rounded label.
                bool trigger = b is Buttons.LeftTrigger or Buttons.RightTrigger;
                p.RoundRect(0, trigger ? 0 : h * 0.12f, w, trigger ? h : h * 0.76f, h * (trigger ? 0.32f : 0.3f), Dark);
                p.Label(PadLabel(b, style), w / 2, h * 0.47f, h * 0.42f, Color.White);
                break;
        }
    }

    private static void DrawFaceButton(Painter p, float h, Buttons b, PromptStyle style)
    {
        float r = h / 2;
        if (style == PromptStyle.PlayStation)
        {
            // Dark button, coloured symbol.
            p.Circle(r, r, r, Dark);
            var (symbol, color) = b switch
            {
                Buttons.A => ("✕", new Color(124, 178, 232)),
                Buttons.B => ("○", new Color(255, 107, 107)),
                Buttons.X => ("□", new Color(232, 156, 200)),
                _ => ("△", new Color(79, 209, 165)),
            };
            p.Label(symbol, r, h * 0.47f, h * 0.62f, color);
            return;
        }
        if (style == PromptStyle.Nintendo)
        {
            p.Circle(r, r, r, Dark);
            p.Label(b.ToString(), r, h * 0.47f, h * 0.58f, Color.White);
            return;
        }
        // Xbox: coloured buttons with white letters.
        var fill = b switch
        {
            Buttons.A => new Color(108, 194, 74),
            Buttons.B => new Color(226, 70, 63),
            Buttons.X => new Color(59, 143, 230),
            _ => new Color(244, 196, 48),
        };
        p.Circle(r, r, r, Dark);
        p.Circle(r, r, r * 0.86f, fill);
        p.Label(b.ToString(), r, h * 0.47f, h * 0.56f, b == Buttons.Y ? new Color(60, 46, 0) : Color.White);
    }

    private static string StickLabel(bool left, PromptStyle style, bool click) => style switch
    {
        PromptStyle.PlayStation => click ? (left ? "L3" : "R3") : (left ? "L" : "R"),
        PromptStyle.Nintendo => left ? "L" : "R",
        _ => click ? (left ? "LS" : "RS") : (left ? "L" : "R"),
    };

    private static string PadLabel(Buttons b, PromptStyle style) => (style, b) switch
    {
        (PromptStyle.PlayStation, Buttons.LeftShoulder) => "L1",
        (PromptStyle.PlayStation, Buttons.RightShoulder) => "R1",
        (PromptStyle.PlayStation, Buttons.LeftTrigger) => "L2",
        (PromptStyle.PlayStation, Buttons.RightTrigger) => "R2",
        (PromptStyle.PlayStation, Buttons.Start) => "Options",
        (PromptStyle.PlayStation, Buttons.Back) => "Create",
        (PromptStyle.Nintendo, Buttons.LeftShoulder) => "L",
        (PromptStyle.Nintendo, Buttons.RightShoulder) => "R",
        (PromptStyle.Nintendo, Buttons.LeftTrigger) => "ZL",
        (PromptStyle.Nintendo, Buttons.RightTrigger) => "ZR",
        (PromptStyle.Nintendo, Buttons.Start) => "+",
        (PromptStyle.Nintendo, Buttons.Back) => "−",
        (_, Buttons.LeftShoulder) => "LB",
        (_, Buttons.RightShoulder) => "RB",
        (_, Buttons.LeftTrigger) => "LT",
        (_, Buttons.RightTrigger) => "RT",
        (_, Buttons.Start) => "Menu",
        (_, Buttons.Back) => "View",
        _ => b.ToString(),
    };

    /// <summary>Draws shapes in an icon's own coordinates, placed, turned and scaled into the world.</summary>
    private readonly struct Painter(SpriteBatch batch, Primitives prims, FontSystem fonts, Vector2 origin, float rotation, Vector2 scale, float alpha)
    {
        private Vector2 ToWorld(float x, float y) => origin + MathUtil.Rotate(new Vector2(x, y) * scale, rotation);
        private Color Pm(Color c) => Color.FromNonPremultiplied(c.R, c.G, c.B, (int)(c.A * alpha));

        public void Rect(float x, float y, float w, float h, Color color)
        {
            if (w <= 0 || h <= 0) return;
            batch.Draw(prims.Pixel, ToWorld(x, y), null, Pm(color), rotation, Vector2.Zero, new Vector2(w, h) * scale, SpriteEffects.None, 0);
        }

        public void Circle(float cx, float cy, float r, Color color)
        {
            var tex = prims.Circle;
            batch.Draw(tex, ToWorld(cx, cy), null, Pm(color), rotation, new Vector2(tex.Width / 2f, tex.Height / 2f),
                scale * (2 * r / tex.Width), SpriteEffects.None, 0);
        }

        public void RoundRect(float x, float y, float w, float h, float r, Color color)
        {
            r = MathF.Min(r, MathF.Min(w, h) / 2);
            Rect(x + r, y, w - 2 * r, h, color);
            Rect(x, y + r, r, h - 2 * r, color);
            Rect(x + w - r, y + r, r, h - 2 * r, color);
            Circle(x + r, y + r, r, color);
            Circle(x + w - r, y + r, r, color);
            Circle(x + r, y + h - r, r, color);
            Circle(x + w - r, y + h - r, r, color);
        }

        /// <summary>Text centred on (cx, cy), <paramref name="size"/> pixels tall.</summary>
        public void Label(string text, float cx, float cy, float size, Color color)
        {
            var font = fonts.GetFont(Math.Max(4, MathF.Round(size)));
            var m = font.MeasureString(text);
            // Centre on the text's ink rather than its line box, which has room for descenders below.
            var bounds = font.TextBounds(text, Vector2.Zero);
            var inkCentre = new Vector2((bounds.X + bounds.X2) / 2, (bounds.Y + bounds.Y2) / 2);
            if (float.IsNaN(inkCentre.X) || bounds.X2 <= bounds.X) inkCentre = m / 2;
            batch.DrawText(font, text, ToWorld(cx, cy), Pm(color), rotation, inkCentre, scale);
        }
    }
}

internal static class FontBatchExtensions
{
    public static void DrawText(this SpriteBatch batch, SpriteFontBase font, string text, Vector2 position, Color color,
                                float rotation, Vector2 origin, Vector2 scale) =>
        font.DrawText(batch, text, position, color, rotation, origin, scale);
}
