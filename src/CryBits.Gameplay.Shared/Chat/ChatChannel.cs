namespace CryBits.Gameplay.Shared.Chat;

/// <summary>
/// The audience a chat message is addressed to.
/// </summary>
/// <remarks>
/// The zero value is <see cref="Local"/> so a default value describes the smallest, most local
/// audience instead of an invalid channel.
/// </remarks>
public enum ChatChannel
{
    /// <summary>Players near the sender in the same zone.</summary>
    Local = 0,

    /// <summary>Every player connected to the server, in every zone.</summary>
    Global = 1,

    /// <summary>The sender's party.</summary>
    Party = 2,

    /// <summary>The participants of the sender's open trade session.</summary>
    Trade = 3,

    /// <summary>A single player named by <see cref="SendChat.TargetName"/>.</summary>
    Private = 4,

    /// <summary>A server-authored notice. Clients are not allowed to send this channel.</summary>
    System = 5,

    /// <summary>Every player on the sender's map.</summary>
    Map = 6,
}
