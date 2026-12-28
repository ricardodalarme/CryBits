namespace CryBits.Client.Screens;

/// <summary>Shows the player a message from the screens themselves.</summary>
public interface IScreenMessages
{
    /// <summary>Adds one line of the game itself.</summary>
    /// <param name="line">The line.</param>
    void Add(string line);
}
