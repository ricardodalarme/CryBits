using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Core.Ids;

namespace CryBits.Client.Screens;

/// <summary>How a window behaves while it is open.</summary>
public enum WindowKind
{
    /// <summary>Part of the screen: Escape leaves it alone.</summary>
    Fixed,

    /// <summary>Escape closes it; the game keys keep working.</summary>
    Panel,

    /// <summary>Escape closes it; while it is open the game keys do nothing and only WASD walks.</summary>
    Modal,

    /// <summary>Like <see cref="Modal"/>, with item squares the keyboard and gamepad move between.</summary>
    Items,
}

/// <summary>
/// One window of the game. A new window is a class like this and one <c>AddWindow</c> line on the client
/// builder. Opening, closing, Escape and which keys reach whom are decided by the window list.
/// </summary>
/// <param name="context">What every window can see.</param>
public abstract class ClientWindow(ScreenContext context) : ScreenPart(context)
{
    private bool _open;

    /// <summary>Whether the window is on screen.</summary>
    public virtual bool IsOpen
    {
        get => _open;
        set
        {
            if (_open != value)
            {
                _open = value;
                Context.Changed();
            }
        }
    }

    /// <summary>How the window behaves while open.</summary>
    public virtual WindowKind Kind => WindowKind.Fixed;

    /// <summary>The action whose key opens and closes the window.</summary>
    public virtual InputAction ToggleAction => InputAction.None;

    /// <summary>Whether the window lists the players around, so it is redrawn when they change.</summary>
    public virtual bool ShowsNearbyPlayers => false;

    /// <summary>What this window offers to do with another player, as rows of the player menu.</summary>
    /// <param name="player">The player that was picked.</param>
    public virtual IEnumerable<ListEntry> PlayerActions(EntityKey player) => [];

    /// <summary>Handles a chat line such as <c>/trade Name</c> on this side, without sending it.</summary>
    /// <param name="line">The trimmed line, starting with a slash.</param>
    /// <returns><see langword="true"/> when the line was this window's command.</returns>
    public virtual bool ReadChatCommand(string line) => false;

    /// <summary>Closes the window, as Escape does.</summary>
    public virtual void Close() => IsOpen = false;

    /// <summary>
    /// Forgets what the window keeps of the last world. Called on entering and leaving the world; a window
    /// that holds more than its open flag overrides it.
    /// </summary>
    public virtual void Reset()
    {
        if (Kind != WindowKind.Fixed && IsOpen)
        {
            Close();
        }
    }

    /// <summary>Takes the whole keyboard, as a text box or a question does.</summary>
    /// <param name="keys">This frame's keys.</param>
    /// <returns><see langword="true"/> when no one else may read this frame.</returns>
    public virtual bool ReadCapturedKeys(ScreenKeys keys) => false;

    /// <summary>Reads keys that work whenever playing and no text box has the keyboard.</summary>
    /// <param name="keys">This frame's keys.</param>
    public virtual void ReadAlwaysKeys(ScreenKeys keys) { }

    /// <summary>Reads keys while the window is open and no item window is.</summary>
    /// <param name="keys">This frame's keys.</param>
    public virtual void ReadOpenKeys(ScreenKeys keys) { }

    /// <summary>Reads keys while an item window is open; every window is asked.</summary>
    /// <param name="keys">This frame's keys.</param>
    public virtual void ReadItemKeys(ScreenKeys keys) { }

    /// <summary>Reads keys while no window is in the way of the game.</summary>
    /// <param name="keys">This frame's keys.</param>
    public virtual void ReadWorldKeys(ScreenKeys keys) { }

    /// <summary>A screen file was put on display; a window that reads typed text takes hold of its boxes.</summary>
    /// <param name="screen">The screen's name.</param>
    /// <param name="ui">The interface showing it.</param>
    public virtual void Shown(string screen, GumInterface ui) { }
}
