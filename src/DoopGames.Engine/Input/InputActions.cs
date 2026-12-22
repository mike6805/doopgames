using Microsoft.Xna.Framework.Input;

namespace DoopGames;

/// <summary>Which kind of device the player is using right now.</summary>
public enum InputDevice { Keyboard, Gamepad }

/// <summary>The family of the connected controller, for showing the right button icons.</summary>
public enum PadStyle { Xbox, PlayStation, Nintendo }

/// <summary>
/// A named game action ("Jump", "Fire") and the keys, mouse buttons and pad buttons that trigger it.
/// The first key and the first pad button are the ones shown in button prompts.
/// </summary>
public sealed class InputAction(string name)
{
    public string Name { get; } = name;
    public List<Keys> Keys { get; } = new();
    public List<MouseButton> MouseButtons { get; } = new();
    public List<Buttons> PadButtons { get; } = new();

    public InputAction Add(params Keys[] keys) { Keys.AddRange(keys); return this; }
    public InputAction Add(params MouseButton[] buttons) { MouseButtons.AddRange(buttons); return this; }
    public InputAction Add(params Buttons[] buttons) { PadButtons.AddRange(buttons); return this; }
}
