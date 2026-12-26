using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Game;

/// <summary>What the program the game runs in decides about its window: its size and full screen.</summary>
public interface IGameWindow
{
    /// <summary>Sets up the window before it opens.</summary>
    /// <param name="game">The game that owns the window.</param>
    /// <param name="graphics">Its graphics settings.</param>
    void Attach(Microsoft.Xna.Framework.Game game, GraphicsDeviceManager graphics);

    /// <summary>Switches full screen when this frame's keys ask for it.</summary>
    /// <param name="pressed">Whether a key went down this frame.</param>
    /// <param name="held">Whether a key is down.</param>
    /// <returns><see langword="true"/> when the keys were used for the switch.</returns>
    bool SwitchFullScreen(Func<Keys, bool> pressed, Func<Keys, bool> held);
}
