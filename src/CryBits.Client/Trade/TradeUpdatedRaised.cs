using System.Collections.Immutable;
using CryBits.Client.Events;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Trade;

namespace CryBits.Client.Trade;

/// <summary>The visible state of an open trade changed.</summary>
public sealed record TradeUpdatedRaised : ClientEvent
{
    /// <summary>Creates a visible trade-state update event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="self">The local player's durable identity.</param>
    /// <param name="partner">The other participant's durable identity.</param>
    /// <param name="change">The kind of visible change.</param>
    /// <param name="version">The offer version.</param>
    /// <param name="ownConfirmed">Whether the local player confirmed the version.</param>
    /// <param name="partnerConfirmed">Whether the partner confirmed the version.</param>
    /// <param name="ownOffers">The local player's offers.</param>
    /// <param name="partnerOffers">The partner's offers.</param>
    /// <returns>The event.</returns>
    public static TradeUpdatedRaised Create(
        ulong serverTick,
        EntityKey self,
        EntityKey partner,
        TradeChangeKind change,
        int version,
        bool ownConfirmed,
        bool partnerConfirmed,
        ImmutableArray<ClientTradeOffer> ownOffers,
        ImmutableArray<ClientTradeOffer> partnerOffers
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = self,
            Target = partner,
            Version = version,
            Change = change,
            OwnConfirmed = ownConfirmed,
            PartnerConfirmed = partnerConfirmed,
            OwnOffers = ownOffers,
            PartnerOffers = partnerOffers,
        };

    /// <summary>The offer version.</summary>
    public int Version { get; init; }

    /// <summary>The kind of visible change.</summary>
    public TradeChangeKind Change { get; init; }

    /// <summary>Whether the local player confirmed the version.</summary>
    public bool OwnConfirmed { get; init; }

    /// <summary>Whether the partner confirmed the version.</summary>
    public bool PartnerConfirmed { get; init; }

    /// <summary>The local player's offers.</summary>
    public ImmutableArray<ClientTradeOffer> OwnOffers { get; init; }

    /// <summary>The partner's offers.</summary>
    public ImmutableArray<ClientTradeOffer> PartnerOffers { get; init; }
}
