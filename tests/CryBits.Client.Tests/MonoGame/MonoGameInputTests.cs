using CryBits.Client.Input;
using CryBits.Client.MonoGame;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Tests.MonoGame;

/// <summary>The MonoGame device adapter feeds the neutral input controls the binding screen uses.</summary>
public sealed class MonoGameInputTests
{
    [Fact]
    public void Keys_and_gamepad_buttons_map_to_neutral_controls()
    {
        Assert.Equal(InputControl.W, MonoGameInput.FromKey(Keys.W));
        Assert.Equal(InputControl.Digit0, MonoGameInput.FromKey(Keys.D0));
        Assert.Equal(InputControl.Digit7, MonoGameInput.FromKey(Keys.NumPad7));
        Assert.Equal(InputControl.ArrowUp, MonoGameInput.FromKey(Keys.Up));
        Assert.Equal(InputControl.Escape, MonoGameInput.FromKey(Keys.Escape));
        Assert.Equal(InputControl.F12, MonoGameInput.FromKey(Keys.F12));
        Assert.Equal(InputControl.None, MonoGameInput.FromKey(Keys.F24));

        Assert.Equal(InputControl.GamepadA, MonoGameInput.FromButton(Buttons.A));
        Assert.Equal(InputControl.GamepadY, MonoGameInput.FromButton(Buttons.Y));
        Assert.Equal(InputControl.GamepadStart, MonoGameInput.FromButton(Buttons.Start));
        Assert.Equal(InputControl.GamepadDpadLeft, MonoGameInput.FromButton(Buttons.DPadLeft));
    }

    [Fact]
    public void Keyboard_sample_contains_the_pressed_controls()
    {
        var sample = MonoGameInput.Sample(new KeyboardState(Keys.W, Keys.Space, Keys.D1), default);

        Assert.True(sample.IsDown(InputControl.W));
        Assert.True(sample.IsDown(InputControl.Space));
        Assert.True(sample.IsDown(InputControl.Digit1));
        Assert.False(sample.IsDown(InputControl.S));
        Assert.False(sample.IsDown(InputControl.MouseLeft));
    }

    [Fact]
    public void Binding_capture_accepts_a_key_and_a_gamepad_button()
    {
        Assert.Equal(InputControl.P, MonoGameInput.FromKey(Keys.P));
        Assert.Equal(InputControl.GamepadBack, MonoGameInput.FromButton(Buttons.Back));
    }
}
