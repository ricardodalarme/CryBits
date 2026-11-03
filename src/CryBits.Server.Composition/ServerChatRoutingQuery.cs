using CryBits.Core.Ids;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Systems.Chat;

namespace CryBits.Server.Composition;

/// <summary>
/// The composed chat audience query: the world-scoped party registry plus one zone's trade registry.
/// </summary>
/// <remarks>
/// <para>
/// The chat system validates that a sender may address a party or trade audience before it emits the line.
/// Without a query it accepts both channels, so a player who belongs to no party could post a "party" line
/// that no client is entitled to see. This adapter answers from the aggregates the zone already owns, on the
/// tick thread, without I/O or allocation.
/// </para>
/// <para>
/// Party membership is world-scoped and keyed by <see cref="EntityKey"/> (ADR-053), so one registry serves
/// every zone. A trade session holds zone-local handles, so the trade half is the registry of the zone whose
/// chat system asks.
/// </para>
/// <para>
/// Moderation (mute and ban) is a different port, <see cref="IChatModerationQuery"/>. It is not wired by this
/// composition because no durable mute store exists yet; the chat system's documented null-query behaviour
/// (nobody is silenced) applies until W7-K supplies one. That gap is recorded, not silently assumed.
/// </para>
/// </remarks>
public sealed class ServerChatRoutingQuery : IChatRoutingQuery
{
    private readonly IPartyQuery _parties;
    private readonly TradeRegistry _trades;

    /// <summary>Creates the query over the party and trade aggregates of one zone.</summary>
    /// <param name="parties">The world-scoped party query.</param>
    /// <param name="trades">The trade registry of the zone whose chat is validated.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public ServerChatRoutingQuery(IPartyQuery parties, TradeRegistry trades)
    {
        _parties = parties ?? throw new ArgumentNullException(nameof(parties));
        _trades = trades ?? throw new ArgumentNullException(nameof(trades));
    }

    /// <inheritdoc />
    /// <remarks>
    /// A channel that carries no audience is always routable; only party and trade are gated. A sender in a
    /// party may address the party channel, and a sender with a live trade session may address the trade
    /// channel.
    /// </remarks>
    public bool CanRoute(EntityKey sender, ChatChannel channel)
    {
        if (sender.IsEmpty)
        {
            return false;
        }

        return channel switch
        {
            ChatChannel.Party => _parties.TryGetParty(sender, out _),
            ChatChannel.Trade => _trades.IsTrading(sender),
            _ => true,
        };
    }
}
