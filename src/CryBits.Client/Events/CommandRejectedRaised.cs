using CryBits.Contracts.Commands;
using CryBits.Core.Ids;

namespace CryBits.Client.Events;

/// <summary>The server rejected a command this client sent.</summary>
public sealed record CommandRejectedRaised : ClientEvent
{
    /// <summary>Creates a command-rejected event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity whose command was rejected.</param>
    /// <param name="reason">The structured rejection reason.</param>
    /// <param name="textKey">The localization key of a game's own refusal.</param>
    /// <returns>The event.</returns>
    public static CommandRejectedRaised Create(
        ulong serverTick,
        EntityKey entity,
        CommandRejectionReason reason,
        string? textKey = null
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            Reason = reason,
            Message = textKey,
        };

    /// <summary>The structured rejection reason.</summary>
    public CommandRejectionReason Reason { get; init; }

    /// <summary>The localization key of a game's own refusal, or <see langword="null"/>.</summary>
    public string? Message { get; init; }
}
