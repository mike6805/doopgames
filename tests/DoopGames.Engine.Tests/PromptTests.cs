using DoopGames;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace DoopGames.Tests;

[Collection("Engine")]
public class PromptTests
{
    private static GamePadState Pad(params Buttons[] buttons) =>
        new(Vector2.Zero, Vector2.Zero, 0, 0, buttons.Length == 0 ? Array.Empty<Buttons>() : buttons);

    [Fact]
    public void Active_device_follows_the_last_thing_touched()
    {
        Input.Reset();
        var changes = new List<InputDevice>();
        Input.ActiveDeviceChanged += changes.Add;
        try
        {
            Input.SetState(default, default, Pad(Buttons.A));
            Assert.Equal(InputDevice.Gamepad, Input.ActiveDevice);
            Input.SetState(new KeyboardState(Keys.Space), default, Pad());
            Assert.Equal(InputDevice.Keyboard, Input.ActiveDevice);
            // Holding a key doesn't stop the pad taking over again.
            Input.SetState(new KeyboardState(Keys.Space), default, Pad(Buttons.B));
            Assert.Equal(InputDevice.Gamepad, Input.ActiveDevice);
            Assert.Equal(new[] { InputDevice.Gamepad, InputDevice.Keyboard, InputDevice.Gamepad }, changes);
        }
        finally
        {
            Input.ActiveDeviceChanged -= changes.Add;
            Input.SetState(new KeyboardState(Keys.Space), default, Pad()); // back to the keyboard for other tests
            Input.Reset();
        }
    }

    [Theory]
    [InlineData("Xbox Wireless Controller", PadStyle.Xbox)]
    [InlineData("PS5 Controller", PadStyle.PlayStation)]
    [InlineData("Sony DualSense", PadStyle.PlayStation)]
    [InlineData("Nintendo Switch Pro Controller", PadStyle.Nintendo)]
    [InlineData("Some Generic Gamepad", PadStyle.Xbox)]
    public void Controller_family_comes_from_its_name(string name, PadStyle expected) =>
        Assert.Equal(expected, Input.PadStyleFromName(name));

    [Fact]
    public void Actions_can_be_defined_and_checked()
    {
        try
        {
            Input.DefineAction("Punch").Add(Keys.J).Add(Buttons.X);
            Input.SetState(default, default, Pad());
            Input.SetState(new KeyboardState(Keys.J), default, Pad());
            Assert.True(Input.GetButtonDown("punch")); // names aren't case-sensitive
            Input.SetState(new KeyboardState(Keys.J), default, Pad());
            Assert.True(Input.GetButton("Punch"));
            Assert.False(Input.GetButtonDown("Punch"));
            Input.SetState(default, default, Pad());
            Assert.True(Input.GetButtonUp("Punch"));
            Assert.Throws<ArgumentException>(() => Input.GetButton("Kick"));

            // Built-in menu actions.
            Input.SetState(default, default, Pad(Buttons.B));
            Assert.True(Input.GetButtonDown("Cancel"));
        }
        finally
        {
            Input.ResetActions();
            Input.Reset();
        }
    }

    [Fact]
    public void Prompts_pick_the_binding_for_each_device()
    {
        Assert.Equal(new KeyGlyph("Space"), ButtonPrompts.Resolve("Jump", PromptStyle.Keyboard));
        Assert.Equal(new PadGlyph(Buttons.A), ButtonPrompts.Resolve("Jump", PromptStyle.Xbox));
        Assert.Equal(new PadGlyph(Buttons.A), ButtonPrompts.Resolve("jump", PromptStyle.PlayStation));
        Assert.Equal(new KeyGlyph("WASD"), ButtonPrompts.Resolve("Move", PromptStyle.Keyboard));
        Assert.Equal(new StickGlyph(true), ButtonPrompts.Resolve("Move", PromptStyle.Nintendo));
        Assert.Equal(new KeyGlyph("Esc"), ButtonPrompts.Resolve("Key.Escape", PromptStyle.Xbox));
        Assert.Equal(new PadGlyph(Buttons.LeftShoulder), ButtonPrompts.Resolve("Pad.LeftShoulder", PromptStyle.Keyboard));
        Assert.Equal(new MouseGlyph(MouseButton.Right), ButtonPrompts.Resolve("Mouse.Right", PromptStyle.Keyboard));
        Assert.Null(ButtonPrompts.Resolve("Unknown", PromptStyle.Xbox));
        Assert.Null(ButtonPrompts.Resolve("Key.NotAKey", PromptStyle.Xbox));
    }

    [Fact]
    public void Text_splits_into_words_and_icons()
    {
        var runs = ButtonPrompts.Split("Press [Jump] to start, [[not]] a [Prompt]", PromptStyle.Xbox);
        Assert.Equal(3, runs.Count);
        Assert.Equal("Press ", runs[0].Text);
        Assert.Equal(new PadGlyph(Buttons.A), runs[1].Glyph);
        Assert.Equal(" to start, [not] a [Prompt]", runs[2].Text);
    }

    [Fact]
    public void Text_with_prompts_measures_wider_than_without()
    {
        var scene = new Scene();
        using var assets = new DoopGames.Assets.AssetManager(null, Path.GetTempPath());
        scene.Assets = assets;
        var plain = scene.CreateGameObject("Plain").AddComponent<TextRenderer>();
        plain.Text = "Press  to jump";
        var withIcon = scene.CreateGameObject("Prompt").AddComponent<TextRenderer>();
        withIcon.Text = "Press [Jump] to jump";
        withIcon.Prompts = PromptStyle.Keyboard;
        float a = plain.MeasureText().X, b = withIcon.MeasureText().X;
        Assert.True(b > a + plain.FontSize, $"{b} vs {a}"); // the Space keycap is wider than a letter
    }
}
