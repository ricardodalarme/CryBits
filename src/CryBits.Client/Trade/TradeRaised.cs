using CryBits.Client.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Trade;

/// <summary>A trade completed.</summary>
public sealed record TradeRaised : ClientEvent
{
    /// <summary>Creates a trade event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="first">The first trader.</param>
    /// <param name="second">The second trader.</param>
    /// <returns>The event.</returns>
    public static TradeRaised Create(ulong serverTick, EntityKey first, EntityKey second) =>
        new()
        {
            ServerTick = serverTick,
            Subject = first,
            Target = second,
        };
}
