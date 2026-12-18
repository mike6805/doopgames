using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace DoopGames;

public enum MouseButton { Left, Right, Middle }

/// <summary>
/// Keyboard, mouse and gamepad input. Call these from Update, e.g.
/// <c>if (Input.WasPressed(Keys.Space)) Jump();</c> or <c>var x = Input.GetAxis("Horizontal");</c>.
/// </summary>
public static class Input
{
    private static KeyboardState _kb, _prevKb;
    private static MouseState _mouse, _prevMouse;
    private static GamePadState _pad, _prevPad;

    /// <summary>The host turns input off when the game doesn't have focus (e.g. in the editor).</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>Where the game is drawn on the real window, so mouse coordinates can be mapped into it.</summary>
    public static Rectangle ViewportBounds { get; set; }

    /// <summary>Converts a game-viewport position to world space. Set by the host each frame.</summary>
    public static Func<Vector2, Vector2>? ScreenToWorld { get; set; }

    /// <summary>Reads the devices. Called once per frame by the host before the scene updates.</summary>
    public static void Update()
    {
        _prevKb = _kb; _prevMouse = _mouse; _prevPad = _pad;
        if (!Enabled)
        {
            _kb = default; _mouse = default; _pad = default;
            return;
        }
        _kb = Keyboard.GetState();
        _mouse = Mouse.GetState();
        if (Platform.SdlMouse.TryGetPosition(out var p))
            _mouse = new MouseState(p.X, p.Y, _mouse.ScrollWheelValue, _mouse.LeftButton, _mouse.MiddleButton,
                _mouse.RightButton, _mouse.XButton1, _mouse.XButton2, _mouse.HorizontalScrollWheelValue);
        try { _pad = Microsoft.Xna.Framework.Input.GamePad.GetState(PlayerIndex.One); } catch { _pad = default; }
    }

    /// <summary>Forget all held keys (e.g. when play mode stops).</summary>
    public static void Reset()
    {
        _kb = _prevKb = default;
        _mouse = _prevMouse = default;
        _pad = _prevPad = default;
    }

    // ---- keyboard ---------------------------------------------------------------------

    public static bool IsDown(Keys key) => _kb.IsKeyDown(key);
    public static bool WasPressed(Keys key) => _kb.IsKeyDown(key) && !_prevKb.IsKeyDown(key);
    public static bool WasReleased(Keys key) => !_kb.IsKeyDown(key) && _prevKb.IsKeyDown(key);
    public static Keys[] PressedKeys => _kb.GetPressedKeys();

    // ---- mouse ------------------------------------------------------------------------

    /// <summary>Mouse position inside the game view, in game-viewport pixels.</summary>
    public static Vector2 MousePosition => new Vector2(_mouse.X, _mouse.Y) - ViewportBounds.Location.ToVector2();

    /// <summary>Mouse position in the world (accounts for the main camera).</summary>
    public static Vector2 MouseWorldPosition => ScreenToWorld?.Invoke(MousePosition) ?? MousePosition;

    public static int ScrollDelta => (_mouse.ScrollWheelValue - _prevMouse.ScrollWheelValue) / 120;

    public static bool IsDown(MouseButton b) => Button(_mouse, b);
    public static bool WasPressed(MouseButton b) => Button(_mouse, b) && !Button(_prevMouse, b);
    public static bool WasReleased(MouseButton b) => !Button(_mouse, b) && Button(_prevMouse, b);

    private static bool Button(MouseState s, MouseButton b) => b switch
    {
        MouseButton.Left => s.LeftButton == ButtonState.Pressed,
        MouseButton.Right => s.RightButton == ButtonState.Pressed,
        _ => s.MiddleButton == ButtonState.Pressed,
    };

    // ---- gamepad ----------------------------------------------------------------------

    public static GamePadState GamePad => _pad;
    public static bool IsDown(Buttons b) => _pad.IsButtonDown(b);
    public static bool WasPressed(Buttons b) => _pad.IsButtonDown(b) && !_prevPad.IsButtonDown(b);

    // ---- virtual axes and buttons -----------------------------------------------------

    /// <summary>
    /// "Horizontal" (A/D, arrows, left stick) or "Vertical" (W/S, arrows, left stick; down is +1).
    /// Returns -1..1.
    /// </summary>
    public static float GetAxis(string axis)
    {
        float v = 0;
        switch (axis.ToLowerInvariant())
        {
            case "horizontal":
                if (IsDown(Keys.A) || IsDown(Keys.Left)) v -= 1;
                if (IsDown(Keys.D) || IsDown(Keys.Right)) v += 1;
                if (v == 0) v = _pad.ThumbSticks.Left.X;
                if (v == 0 && _pad.IsButtonDown(Buttons.DPadLeft)) v = -1;
                if (v == 0 && _pad.IsButtonDown(Buttons.DPadRight)) v = 1;
                break;
            case "vertical":
                if (IsDown(Keys.W) || IsDown(Keys.Up)) v -= 1;
                if (IsDown(Keys.S) || IsDown(Keys.Down)) v += 1;
                if (v == 0) v = -_pad.ThumbSticks.Left.Y;
                if (v == 0 && _pad.IsButtonDown(Buttons.DPadUp)) v = -1;
                if (v == 0 && _pad.IsButtonDown(Buttons.DPadDown)) v = 1;
                break;
            default:
                throw new ArgumentException($"Unknown axis '{axis}'. Use \"Horizontal\" or \"Vertical\".");
        }
        return Math.Clamp(v, -1f, 1f);
    }

    /// <summary>Both axes as a vector, normalised so diagonals aren't faster.</summary>
    public static Vector2 GetMovement()
    {
        var v = new Vector2(GetAxis("Horizontal"), GetAxis("Vertical"));
        return v.LengthSquared() > 1 ? Vector2.Normalize(v) : v;
    }

    /// <summary>"Jump" (Space, W, Up, pad A) or "Fire" (left mouse, Left Ctrl, J, pad X), held down.</summary>
    public static bool GetButton(string button) => CheckButton(button, IsDown, IsDown, IsDown);

    /// <summary>Like <see cref="GetButton"/> but only on the frame it went down.</summary>
    public static bool GetButtonDown(string button) => CheckButton(button, WasPressed, WasPressed, WasPressed);

    private static bool CheckButton(string button, Func<Keys, bool> key, Func<MouseButton, bool> mouse, Func<Buttons, bool> pad) =>
        button.ToLowerInvariant() switch
        {
            "jump" => key(Keys.Space) || key(Keys.W) || key(Keys.Up) || pad(Buttons.A),
            "fire" => mouse(MouseButton.Left) || key(Keys.LeftControl) || key(Keys.J) || pad(Buttons.X),
            _ => throw new ArgumentException($"Unknown button '{button}'. Use \"Jump\" or \"Fire\"."),
        };
}
