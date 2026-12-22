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
        // With fixed steps, "previous" moves on at the end of each step instead (EndStep), so a press is seen by
        // exactly one step: not lost when a frame runs no step, not repeated when it runs two.
        if (!StepMode) { _prevKb = _kb; _prevMouse = _mouse; _prevPad = _pad; }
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
        if (_pad.IsConnected != _prevPad.IsConnected) DetectPadStyle();
        UpdateActiveDevice();
    }

    /// <summary>Set by a scene playing with a fixed timestep (see <see cref="Scene.FixedTimestep"/>).</summary>
    public static bool StepMode { get; set; }

    /// <summary>Called after each fixed step: what was pressed has now been seen.</summary>
    internal static void EndStep()
    {
        if (!StepMode) return;
        _prevKb = _kb; _prevMouse = _mouse; _prevPad = _pad;
    }

    /// <summary>
    /// Feeds input in directly instead of reading the devices: for tests, replays and (later) network play.
    /// The previous frame's state becomes the "before" for WasPressed.
    /// </summary>
    public static void SetState(KeyboardState keyboard, MouseState mouse, GamePadState pad)
    {
        if (!StepMode) { _prevKb = _kb; _prevMouse = _mouse; _prevPad = _pad; }
        _kb = keyboard; _mouse = mouse; _pad = pad;
        UpdateActiveDevice();
    }

    /// <summary>Forget all held keys (e.g. when play mode stops).</summary>
    public static void Reset()
    {
        _kb = _prevKb = default;
        _mouse = _prevMouse = default;
        _pad = _prevPad = default;
    }

    // ---- which device is in use -------------------------------------------------------

    /// <summary>
    /// The device the player last used: it switches as soon as they press a key, click or move the mouse, or touch the
    /// controller. Button prompts follow it, so the game always shows the buttons the player is actually holding.
    /// </summary>
    public static InputDevice ActiveDevice { get; private set; } = InputDevice.Keyboard;

    /// <summary>Xbox, PlayStation or Nintendo, from the controller's name (Xbox if unknown).</summary>
    public static PadStyle PadStyle { get; set; } = PadStyle.Xbox;

    /// <summary>Raised when <see cref="ActiveDevice"/> changes.</summary>
    public static event Action<InputDevice>? ActiveDeviceChanged;

    private static bool _deviceChosen;

    private static void UpdateActiveDevice()
    {
        bool keyboard = _kb.GetPressedKeyCount() > 0 && !_kb.GetPressedKeys().SequenceEqual(_prevKb.GetPressedKeys())
                        || _mouse.LeftButton == ButtonState.Pressed && _prevMouse.LeftButton != ButtonState.Pressed
                        || _mouse.RightButton == ButtonState.Pressed && _prevMouse.RightButton != ButtonState.Pressed
                        || Math.Abs(_mouse.X - _prevMouse.X) + Math.Abs(_mouse.Y - _prevMouse.Y) > 4 && _prevMouse != default;
        bool pad = _pad.IsConnected && (PadButtonPressed()
                   || _pad.ThumbSticks.Left.Length() > 0.5f || _pad.ThumbSticks.Right.Length() > 0.5f
                   || _pad.Triggers.Left > 0.5f || _pad.Triggers.Right > 0.5f);
        var next = ActiveDevice;
        if (pad) next = InputDevice.Gamepad;
        else if (keyboard) next = InputDevice.Keyboard;
        else if (!_deviceChosen && _pad.IsConnected) next = InputDevice.Gamepad; // start on the pad if one is plugged in
        _deviceChosen |= pad || keyboard;
        if (next == ActiveDevice) return;
        ActiveDevice = next;
        ActiveDeviceChanged?.Invoke(next);
    }

    private static bool PadButtonPressed()
    {
        foreach (var b in AllPadButtons)
            if (_pad.IsButtonDown(b) && !_prevPad.IsButtonDown(b)) return true;
        return false;
    }

    private static readonly Buttons[] AllPadButtons =
    {
        Buttons.A, Buttons.B, Buttons.X, Buttons.Y, Buttons.Start, Buttons.Back, Buttons.LeftShoulder, Buttons.RightShoulder,
        Buttons.LeftStick, Buttons.RightStick, Buttons.DPadUp, Buttons.DPadDown, Buttons.DPadLeft, Buttons.DPadRight,
    };

    private static void DetectPadStyle()
    {
        string name = "";
        try { name = Microsoft.Xna.Framework.Input.GamePad.GetCapabilities(PlayerIndex.One).DisplayName ?? ""; } catch { }
        PadStyle = PadStyleFromName(name);
    }

    /// <summary>Guesses the controller family from its name ("Xbox Wireless Controller", "DualSense", "Pro Controller"...).</summary>
    public static PadStyle PadStyleFromName(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("playstation") || n.Contains("dualsense") || n.Contains("dualshock") || n.Contains("ps4") || n.Contains("ps5") || n.Contains("ps3"))
            return PadStyle.PlayStation;
        if (n.Contains("nintendo") || n.Contains("switch") || n.Contains("pro controller") || n.Contains("joy-con"))
            return PadStyle.Nintendo;
        return PadStyle.Xbox;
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
    public static bool WasReleased(Buttons b) => !_pad.IsButtonDown(b) && _prevPad.IsButtonDown(b);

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

    // ---- named actions ----------------------------------------------------------------

    private static readonly Dictionary<string, InputAction> ActionTable = new(StringComparer.OrdinalIgnoreCase);

    static Input() => ResetActions();

    /// <summary>All the named actions: the built-in ones plus any added with <see cref="DefineAction"/>.</summary>
    public static IReadOnlyCollection<InputAction> Actions => ActionTable.Values;

    public static InputAction? GetAction(string name) => ActionTable.TryGetValue(name, out var a) ? a : null;

    /// <summary>
    /// Adds (or replaces) a named action, e.g.
    /// <c>Input.DefineAction("Punch").Add(Keys.J).Add(Buttons.X);</c> then <c>Input.GetButtonDown("Punch")</c>.
    /// Button prompts like "[Punch]" in a Text Renderer show its first key or pad button.
    /// </summary>
    public static InputAction DefineAction(string name)
    {
        var action = new InputAction(name);
        ActionTable[name] = action;
        return action;
    }

    /// <summary>Puts back the built-in actions, removing custom ones.</summary>
    public static void ResetActions()
    {
        ActionTable.Clear();
        DefineAction("Jump").Add(Keys.Space, Keys.W, Keys.Up).Add(Buttons.A);
        DefineAction("Fire").Add(Keys.J, Keys.LeftControl).Add(MouseButton.Left).Add(Buttons.X);
        DefineAction("Submit").Add(Keys.Enter, Keys.Space).Add(Buttons.A, Buttons.Start);
        DefineAction("Cancel").Add(Keys.Escape, Keys.Back).Add(Buttons.B);
        DefineAction("Pause").Add(Keys.Escape, Keys.P).Add(Buttons.Start);
    }

    /// <summary>
    /// A named action is held down. Built in: "Jump" (Space, W, Up, pad A), "Fire" (J, Left Ctrl, left mouse, pad X),
    /// "Submit" (Enter, Space, pad A), "Cancel" (Esc, Backspace, pad B), "Pause" (Esc, P, pad Start).
    /// Add your own with <see cref="DefineAction"/>.
    /// </summary>
    public static bool GetButton(string button) => CheckButton(button, IsDown, IsDown, IsDown);

    /// <summary>Like <see cref="GetButton"/> but only on the frame it went down.</summary>
    public static bool GetButtonDown(string button) => CheckButton(button, WasPressed, WasPressed, WasPressed);

    /// <summary>Like <see cref="GetButton"/> but only on the frame it was let go.</summary>
    public static bool GetButtonUp(string button) => CheckButton(button, WasReleased, WasReleased, WasReleased);

    private static bool CheckButton(string button, Func<Keys, bool> key, Func<MouseButton, bool> mouse, Func<Buttons, bool> pad)
    {
        if (!ActionTable.TryGetValue(button, out var action))
            throw new ArgumentException($"Unknown button '{button}'. Known: {string.Join(", ", ActionTable.Keys)}. Add more with Input.DefineAction.");
        return action.Keys.Any(key) || action.MouseButtons.Any(mouse) || action.PadButtons.Any(pad);
    }
}
