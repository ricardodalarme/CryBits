using CryBits.Client.Input;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.MonoGame;

/// <summary>
/// Translates MonoGame keyboard and gamepad state into the neutral <see cref="InputSample"/> and
/// <see cref="InputControl"/> vocabulary the action map uses.
/// </summary>
public static class MonoGameInput
{
    /// <summary>Maps a MonoGame keyboard key to a neutral control.</summary>
    /// <param name="key">The key to map.</param>
    /// <returns>The control, or <see cref="InputControl.None"/> when the key is not bindable.</returns>
    public static InputControl FromKey(Keys key) =>
        key switch
        {
            Keys.A => InputControl.A,
            Keys.B => InputControl.B,
            Keys.C => InputControl.C,
            Keys.D => InputControl.D,
            Keys.E => InputControl.E,
            Keys.F => InputControl.F,
            Keys.G => InputControl.G,
            Keys.H => InputControl.H,
            Keys.I => InputControl.I,
            Keys.J => InputControl.J,
            Keys.K => InputControl.K,
            Keys.L => InputControl.L,
            Keys.M => InputControl.M,
            Keys.N => InputControl.N,
            Keys.O => InputControl.O,
            Keys.P => InputControl.P,
            Keys.Q => InputControl.Q,
            Keys.R => InputControl.R,
            Keys.S => InputControl.S,
            Keys.T => InputControl.T,
            Keys.U => InputControl.U,
            Keys.V => InputControl.V,
            Keys.W => InputControl.W,
            Keys.X => InputControl.X,
            Keys.Y => InputControl.Y,
            Keys.Z => InputControl.Z,
            Keys.D0 or Keys.NumPad0 => InputControl.Digit0,
            Keys.D1 or Keys.NumPad1 => InputControl.Digit1,
            Keys.D2 or Keys.NumPad2 => InputControl.Digit2,
            Keys.D3 or Keys.NumPad3 => InputControl.Digit3,
            Keys.D4 or Keys.NumPad4 => InputControl.Digit4,
            Keys.D5 or Keys.NumPad5 => InputControl.Digit5,
            Keys.D6 or Keys.NumPad6 => InputControl.Digit6,
            Keys.D7 or Keys.NumPad7 => InputControl.Digit7,
            Keys.D8 or Keys.NumPad8 => InputControl.Digit8,
            Keys.D9 or Keys.NumPad9 => InputControl.Digit9,
            Keys.Escape => InputControl.Escape,
            Keys.Enter => InputControl.Enter,
            Keys.Tab => InputControl.Tab,
            Keys.Space => InputControl.Space,
            Keys.Back => InputControl.Backspace,
            Keys.LeftShift or Keys.RightShift => InputControl.Shift,
            Keys.LeftControl or Keys.RightControl => InputControl.Control,
            Keys.LeftAlt or Keys.RightAlt => InputControl.Alt,
            Keys.Up => InputControl.ArrowUp,
            Keys.Down => InputControl.ArrowDown,
            Keys.Left => InputControl.ArrowLeft,
            Keys.Right => InputControl.ArrowRight,
            Keys.F1 => InputControl.F1,
            Keys.F2 => InputControl.F2,
            Keys.F3 => InputControl.F3,
            Keys.F4 => InputControl.F4,
            Keys.F5 => InputControl.F5,
            Keys.F6 => InputControl.F6,
            Keys.F7 => InputControl.F7,
            Keys.F8 => InputControl.F8,
            Keys.F9 => InputControl.F9,
            Keys.F10 => InputControl.F10,
            Keys.F11 => InputControl.F11,
            Keys.F12 => InputControl.F12,
            _ => InputControl.None,
        };

    /// <summary>Maps a MonoGame gamepad button to a neutral control.</summary>
    /// <param name="button">The button to map.</param>
    /// <returns>The control, or <see cref="InputControl.None"/> when the button is not bindable.</returns>
    public static InputControl FromButton(Buttons button) =>
        button switch
        {
            Buttons.A => InputControl.GamepadA,
            Buttons.B => InputControl.GamepadB,
            Buttons.X => InputControl.GamepadX,
            Buttons.Y => InputControl.GamepadY,
            Buttons.Back => InputControl.GamepadBack,
            Buttons.Start => InputControl.GamepadStart,
            Buttons.DPadUp => InputControl.GamepadDpadUp,
            Buttons.DPadDown => InputControl.GamepadDpadDown,
            Buttons.DPadLeft => InputControl.GamepadDpadLeft,
            Buttons.DPadRight => InputControl.GamepadDpadRight,
            Buttons.LeftShoulder => InputControl.GamepadShoulderLeft,
            Buttons.RightShoulder => InputControl.GamepadShoulderRight,
            Buttons.LeftStick => InputControl.GamepadStickLeft,
            Buttons.RightStick => InputControl.GamepadStickRight,
            Buttons.BigButton => InputControl.GamepadGuide,
            _ => InputControl.None,
        };

    /// <summary>Samples the keyboard and gamepad into one neutral input sample.</summary>
    /// <param name="keyboard">The current keyboard state.</param>
    /// <param name="pad">The current gamepad state.</param>
    /// <returns>The pressed controls and analog axes.</returns>
    public static InputSample Sample(KeyboardState keyboard, GamePadState pad)
    {
        var down = new List<InputControl>();
        foreach (var key in keyboard.GetPressedKeys())
        {
            var control = FromKey(key);
            if (control != InputControl.None)
            {
                down.Add(control);
            }
        }

        var leftX = 0f;
        var leftY = 0f;
        var rightX = 0f;
        var rightY = 0f;
        var leftTrigger = 0f;
        var rightTrigger = 0f;
        if (pad.IsConnected)
        {
            ReadOnlySpan<Buttons> buttons =
            [
                Buttons.A,
                Buttons.B,
                Buttons.X,
                Buttons.Y,
                Buttons.Back,
                Buttons.Start,
                Buttons.DPadUp,
                Buttons.DPadDown,
                Buttons.DPadLeft,
                Buttons.DPadRight,
                Buttons.LeftShoulder,
                Buttons.RightShoulder,
                Buttons.LeftStick,
                Buttons.RightStick,
                Buttons.BigButton,
            ];
            foreach (var button in buttons)
            {
                if (pad.IsButtonDown(button))
                {
                    down.Add(FromButton(button));
                }
            }

            leftX = pad.ThumbSticks.Left.X;
            leftY = pad.ThumbSticks.Left.Y;
            rightX = pad.ThumbSticks.Right.X;
            rightY = pad.ThumbSticks.Right.Y;
            leftTrigger = pad.Triggers.Left;
            rightTrigger = pad.Triggers.Right;
        }

        return new InputSample(
            [.. down],
            leftStickX: leftX,
            leftStickY: leftY,
            rightStickX: rightX,
            rightStickY: rightY,
            leftTrigger: leftTrigger,
            rightTrigger: rightTrigger
        );
    }
}
