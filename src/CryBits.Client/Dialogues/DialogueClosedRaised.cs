using CryBits.Client.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Dialogues;

/// <summary>The local player's dialogue closed.</summary>
public sealed record DialogueClosedRaised : ClientEvent
{
    /// <summary>Creates a dialogue-closed event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The player whose dialogue closed.</param>
    /// <returns>The event.</returns>
    public static DialogueClosedRaised Create(ulong serverTick, EntityKey entity) =>
        new() { ServerTick = serverTick, Subject = entity };
}
