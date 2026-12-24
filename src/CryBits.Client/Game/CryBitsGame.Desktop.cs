using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Game;

/// <summary>Full screen, minimising and losing the focus.</summary>
internal sealed partial class CryBitsGame
{
    // Nothing can be drawn into a window of no size, which some systems report while minimised.
    private bool Minimised => Window.ClientBounds.Width <= 0 || Window.ClientBounds.Height <= 0;

    /// <summary>F11 or Alt+Enter switches full screen; returns whether this frame's keys were used for it.</summary>
    private bool ReadFullScreenKeys(KeyboardState keyboard)
    {
        bool Pressed(Keys key) => keyboard.IsKeyDown(key) && _previous.IsKeyUp(key);
        bool alt = keyboard.IsKeyDown(Keys.LeftAlt) || keyboard.IsKeyDown(Keys.RightAlt);
        if (!Pressed(Keys.F11) && !(alt && Pressed(Keys.Enter)))
        {
            return false;
        }

        if (!_graphics.IsFullScreen)
        {
            _windowedSize = (GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        }

        _graphics.ToggleFullScreen();
        if (!_graphics.IsFullScreen)
        {
            _graphics.PreferredBackBufferWidth = _windowedSize.Width;
            _graphics.PreferredBackBufferHeight = _windowedSize.Height;
            _graphics.ApplyChanges();
        }

        return true;
    }

    private (int Width, int Height) _windowedSize;

    // Keys released while another program has the focus are never seen, so the character stops here.
    protected override void OnDeactivated(object sender, EventArgs args)
    {
        if (_script is null)
        {
            Stand();
        }

        base.OnDeactivated(sender, args);
    }
}
