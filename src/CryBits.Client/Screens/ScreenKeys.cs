using CryBits.Client.Input;
using CryBits.Client.Interface;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Screens;

/// <summary>The keyboard and gamepad of one frame, as windows read them.</summary>
/// <param name="ui">The interface on display.</param>
/// <param name="input">The bound actions.</param>
public sealed class ScreenKeys(GumInterface ui, InputState input)
{
    private KeyboardState _previous;
    private GamePadState _previousPad;

    /// <summary>The interface on display.</summary>
    public GumInterface Ui { get; } = ui;

    /// <summary>The bound actions.</summary>
    public InputState Input { get; } = input;

    /// <summary>The keyboard now.</summary>
    public KeyboardState Keyboard { get; private set; }

    /// <summary>The gamepad now.</summary>
    public GamePadState Pad { get; private set; }

    /// <summary>The gamepad in the frame before.</summary>
    public GamePadState PreviousPad => _previousPad;

    /// <summary>Takes this frame's devices.</summary>
    /// <param name="keyboard">The keyboard now.</param>
    /// <param name="pad">The gamepad now.</param>
    public void Begin(KeyboardState keyboard, GamePadState pad) => (Keyboard, Pad) = (keyboard, pad);

    /// <summary>Remembers this frame's devices, so the next one can tell what was just pressed.</summary>
    public void End() => (_previous, _previousPad) = (Keyboard, Pad);

    /// <summary>Whether a key went down in this frame.</summary>
    /// <param name="key">The key.</param>
    public bool Pressed(Keys key) => Keyboard.IsKeyDown(key) && _previous.IsKeyUp(key);

    /// <summary>Whether a gamepad button went down in this frame.</summary>
    /// <param name="button">The button.</param>
    public bool PadPressed(Buttons button) => Pad.IsButtonDown(button) && _previousPad.IsButtonUp(button);

    /// <summary>Whether a bound action started in this frame.</summary>
    /// <param name="action">The action.</param>
    public bool WasPressed(InputAction action) => Input.WasPressed(action);

    /// <summary>The hotbar slot whose key went down in this frame, or -1.</summary>
    public int PressedHotbarSlot()
    {
        for (var index = 0; index < InputActions.Hotbar.Length; index++)
        {
            if (Input.WasPressed(InputActions.Hotbar[index]))
            {
                return index;
            }
        }

        return -1;
    }
}
