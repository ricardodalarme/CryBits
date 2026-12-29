using CryBits.Client.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Combat;

/// <summary>A weapon was swung or shot with nobody under it.</summary>
public sealed record SwungRaised : ClientEvent
{
    /// <summary>Creates an attack that hit nobody.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="attacker">Who swung.</param>
    /// <returns>The event.</returns>
    public static SwungRaised Create(ulong serverTick, EntityKey attacker) =>
        new() { ServerTick = serverTick, Subject = attacker };
}
