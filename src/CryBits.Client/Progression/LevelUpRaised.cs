using CryBits.Client.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Progression;

/// <summary>An entity gained a level.</summary>
public sealed record LevelUpRaised : ClientEvent
{
    /// <summary>Creates a level-up event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that gained the level.</param>
    /// <param name="level">The new level.</param>
    /// <returns>The event.</returns>
    public static LevelUpRaised Create(ulong serverTick, EntityKey entity, int level) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            Amount = level,
        };

    /// <summary>The new level.</summary>
    public int Amount { get; init; }
}
