using CryBits.Client.Events;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Chat;

namespace CryBits.Client.Chat;

/// <summary>A chat message arrived.</summary>
public sealed record ChatRaised : ClientEvent
{
    /// <summary>Creates a chat event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="sender">The entity that sent the message.</param>
    /// <param name="channel">The chat channel.</param>
    /// <param name="message">The message text.</param>
    /// <returns>The event.</returns>
    public static ChatRaised Create(ulong serverTick, EntityKey sender, ChatChannel channel, string message) =>
        new()
        {
            ServerTick = serverTick,
            Subject = sender,
            Channel = channel,
            Message = message,
        };

    /// <summary>The chat channel.</summary>
    public ChatChannel Channel { get; init; }

    /// <summary>The chat text.</summary>
    public string? Message { get; init; }

    /// <summary>The command word of a chat line's channel, or empty.</summary>
    public string Command { get; init; } = string.Empty;

    /// <summary>The name of a chat line's writer as the server has it.</summary>
    public string FromName { get; init; } = string.Empty;

    /// <summary>The name of a private line's recipient.</summary>
    public string ToName { get; init; } = string.Empty;
}
