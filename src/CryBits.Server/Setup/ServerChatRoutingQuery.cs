using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Server.Zones;

namespace CryBits.Server.Setup;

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
    private readonly OnlinePlayers? _online;

    /// <summary>Creates the query over the party and trade aggregates of one zone.</summary>
    /// <param name="parties">The world-scoped party query.</param>
    /// <param name="trades">The trade registry of the zone whose chat is validated.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <param name="online">Who is in the world, or <see langword="null"/> when only zones are known.</param>
    public ServerChatRoutingQuery(IPartyQuery parties, TradeRegistry trades, OnlinePlayers? online = null)
    {
        _online = online;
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

    /// <inheritdoc />
    public int Audience(EntityKey sender, ChatChannel channel, Span<EntityKey> members)
    {
        if (channel == ChatChannel.Party && _parties.TryGetParty(sender, out var party))
        {
            var count = Math.Min(party.MemberCount, members.Length);
            for (var index = 0; index < count; index++)
            {
                members[index] = party.MemberAt(index);
            }

            return count;
        }

        if (channel == ChatChannel.Trade && members.Length >= 2 && _trades.TryGetSession(sender, out var trade))
        {
            members[0] = trade.ParticipantA;
            members[1] = trade.ParticipantB;
            return 2;
        }

        return 0;
    }

    /// <inheritdoc />
    public bool TryFindPlayer(string name, out EntityKey player, out FixedString64 exactName)
    {
        player = EntityKey.Empty;
        exactName = default;
        return _online?.TryFind(name, out player, out exactName) == true;
    }
}
