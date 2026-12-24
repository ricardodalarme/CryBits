namespace CryBits.Client.Screens;

/// <summary>What is left of a frame's keys once the windows have read them.</summary>
public enum KeyReach
{
    /// <summary>A text box or a question took them all; the character stands.</summary>
    Captured,

    /// <summary>A window is in the way of the game: only WASD walks.</summary>
    Modal,

    /// <summary>They play the game.</summary>
    Free,
}
