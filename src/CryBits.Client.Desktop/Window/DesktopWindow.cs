using CryBits.Client.Game;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Desktop.Window;

/// <summary>A resizable desktop window that covers the screen with F11 or Alt+Enter.</summary>
/// <param name="width">The width of the window at start.</param>
/// <param name="height">The height of the window at start.</param>
public sealed class DesktopWindow(int width, int height) : IGameWindow
{
    private GraphicsDeviceManager _graphics = null!;
    private (int Width, int Height) _windowed;

    /// <inheritdoc />
    public void Attach(Microsoft.Xna.Framework.Game game, GraphicsDeviceManager graphics)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(graphics);

        _graphics = graphics;
        graphics.PreferredBackBufferWidth = width;
        graphics.PreferredBackBufferHeight = height;
        // Full screen covers the desktop without changing the monitor's mode.
        graphics.HardwareModeSwitch = false;
        game.Window.AllowUserResizing = true;
    }

    /// <inheritdoc />
    public bool SwitchFullScreen(Func<Keys, bool> pressed, Func<Keys, bool> held)
    {
        ArgumentNullException.ThrowIfNull(pressed);
        ArgumentNullException.ThrowIfNull(held);

        if (!pressed(Keys.F11) && !((held(Keys.LeftAlt) || held(Keys.RightAlt)) && pressed(Keys.Enter)))
        {
            return false;
        }

        if (!_graphics.IsFullScreen)
        {
            var viewport = _graphics.GraphicsDevice.Viewport;
            _windowed = (viewport.Width, viewport.Height);
        }

        _graphics.ToggleFullScreen();
        if (!_graphics.IsFullScreen)
        {
            _graphics.PreferredBackBufferWidth = _windowed.Width;
            _graphics.PreferredBackBufferHeight = _windowed.Height;
            _graphics.ApplyChanges();
        }

        return true;
    }
}
