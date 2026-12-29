using CryBits.Client.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Progression;

/// <summary>An entity was awarded experience.</summary>
public sealed record ExperienceRaised : ClientEvent
{
    /// <summary>Creates an experience award event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity that was awarded.</param>
    /// <param name="amount">The experience, negative for a correction.</param>
    /// <returns>The event.</returns>
    public static ExperienceRaised Create(ulong serverTick, EntityKey entity, int amount) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            Amount = amount,
        };

    /// <summary>The experience awarded, negative for a correction.</summary>
    public int Amount { get; init; }
}
