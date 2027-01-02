using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Game;

/// <summary>A phone's screen: always full, always landscape.</summary>
public sealed class PhoneWindow : IGameWindow
{
    /// <inheritdoc />
    public void Attach(Microsoft.Xna.Framework.Game game, GraphicsDeviceManager graphics)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        graphics.IsFullScreen = true;
        graphics.SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight;
    }

    /// <inheritdoc />
    public bool SwitchFullScreen(Func<Keys, bool> pressed, Func<Keys, bool> held) => false;
}
