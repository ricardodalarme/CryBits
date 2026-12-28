using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>
/// A fact: the visible state of one participant's view of a trade session changed.
/// </summary>
/// <remarks>
/// The fact carries both sides' offers, both confirmation flags, and the offer version, so a client can
/// rebuild the whole trade window without guessing from its own optimistic state. The server addresses it
/// only to the two participants and the wire mapper turns the side identities into the recipient's own
/// and partner perspectives.
/// </remarks>
/// <param name="Trade">The trade identity value.</param>
/// <param name="ParticipantA">The durable identity of the first participant.</param>
/// <param name="ParticipantB">The durable identity of the second participant.</param>
/// <param name="Change">The kind of change.</param>
/// <param name="Version">The offer version the confirmations refer to.</param>
/// <param name="ConfirmedA">Whether the first participant confirmed <paramref name="Version"/>.</param>
/// <param name="ConfirmedB">Whether the second participant confirmed <paramref name="Version"/>.</param>
/// <param name="OffersA">The inline offers the first participant made, valid for <paramref name="OfferCountA"/> entries.</param>
/// <param name="OffersB">The inline offers the second participant made, valid for <paramref name="OfferCountB"/> entries.</param>
/// <param name="OfferCountA">The number of offers the first participant made.</param>
/// <param name="OfferCountB">The number of offers the second participant made.</param>
/// <param name="Tick">The tick at which the change was applied.</param>
[Event("rpg.trade_changed")]
public readonly partial record struct TradeUpdatedEvent(
    ulong Trade,
    EntityKey ParticipantA,
    EntityKey ParticipantB,
    TradeChangeKind Change,
    int Version,
    bool ConfirmedA,
    bool ConfirmedB,
    TradeOfferList OffersA,
    TradeOfferList OffersB,
    int OfferCountA,
    int OfferCountB,
    Tick Tick
)
{
    /// <summary>The largest number of offers one side may make in one session.</summary>
    public const int MaxOffersPerSide = 8;
}
