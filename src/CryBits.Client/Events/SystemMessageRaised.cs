using CryBits.Core.Ids;

namespace CryBits.Client.Events;

/// <summary>The server or a module told the player one plain line, without a chat channel.</summary>
public sealed record SystemMessageRaised : ClientEvent
{
    /// <summary>Creates a system-message event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The player the line is about, or empty.</param>
    /// <param name="message">The text to show.</param>
    /// <returns>The event.</returns>
    public static SystemMessageRaised Create(ulong serverTick, EntityKey entity, string message) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            Message = message,
        };

    /// <summary>The text to show.</summary>
    public string Message { get; init; } = string.Empty;
}
