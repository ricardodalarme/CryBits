using CryBits.Core.Ids;
using CryBits.Simulation.Contracts.Components;
using System.Runtime.CompilerServices;

namespace CryBits.Simulation.Domain.Trade;

/// <summary>
/// An immutable, allocation-free projection of one trade session.
/// </summary>
/// <remarks>
/// <para>
/// The view copies the scalar state of a session, so it stays readable after the registry mutates the
/// session or reuses its slot. It deliberately does not copy the offers: those stay in registry storage and
/// are read through <see cref="TradeRegistry.OffersOf"/>, which keeps the per-tick projection small.
/// </para>
/// <para>
/// <see cref="ParticipantA"/> and <see cref="ParticipantB"/> are durable identities; the handles are the
/// zone-local handles the session was opened with and are valid only while both participants stay in the
/// zone that opened it. A zone handoff or a disconnect cancels the session, so a view never carries a
/// handle past its validity.
/// </para>
/// </remarks>
public readonly struct TradeSessionView
{
    /// <summary>Creates a session projection.</summary>
    /// <param name="id">The trade identity.</param>
    /// <param name="participantA">The durable identity of the first participant.</param>
    /// <param name="participantB">The durable identity of the second participant.</param>
    /// <param name="handleA">The zone-local handle of the first participant.</param>
    /// <param name="handleB">The zone-local handle of the second participant.</param>
    /// <param name="state">The lifecycle state.</param>
    /// <param name="failure">The failure the session ended with, or <see cref="TradeFailure.None"/>.</param>
    /// <param name="cancelReason">The reason the session was cancelled, or <see cref="TradeCancelReason.Command"/>.</param>
    /// <param name="offerCountA">The number of offers the first participant made.</param>
    /// <param name="offerCountB">The number of offers the second participant made.</param>
    /// <param name="version">The offer version both confirmations refer to.</param>
    /// <param name="confirmedA">Whether the first participant confirmed the current version.</param>
    /// <param name="confirmedB">Whether the second participant confirmed the current version.</param>
    /// <param name="createdTick">The tick the session was invited at.</param>
    /// <param name="inviteExpiryTick">The tick the invite expires at.</param>
    /// <param name="exists">Whether the projection names an active session.</param>
    public TradeSessionView(
        TradeId id,
        EntityKey participantA,
        EntityKey participantB,
        EntityHandle handleA,
        EntityHandle handleB,
        TradeState state,
        TradeFailure failure,
        TradeCancelReason cancelReason,
        int offerCountA,
        int offerCountB,
        int version,
        bool confirmedA,
        bool confirmedB,
        long createdTick,
        long inviteExpiryTick,
        bool exists)
    {
        Id = id;
        ParticipantA = participantA;
        ParticipantB = participantB;
        HandleA = handleA;
        HandleB = handleB;
        State = state;
        Failure = failure;
        CancelReason = cancelReason;
        OfferCountA = offerCountA;
        OfferCountB = offerCountB;
        Version = version;
        ConfirmedA = confirmedA;
        ConfirmedB = confirmedB;
        CreatedTick = createdTick;
        InviteExpiryTick = inviteExpiryTick;
        Exists = exists;
    }

    /// <summary>Gets the trade identity.</summary>
    public TradeId Id { get; }

    /// <summary>Gets the durable identity of the first participant.</summary>
    public EntityKey ParticipantA { get; }

    /// <summary>Gets the durable identity of the second participant.</summary>
    public EntityKey ParticipantB { get; }

    /// <summary>Gets the zone-local handle of the first participant.</summary>
    public EntityHandle HandleA { get; }

    /// <summary>Gets the zone-local handle of the second participant.</summary>
    public EntityHandle HandleB { get; }

    /// <summary>Gets the lifecycle state.</summary>
    public TradeState State { get; }

    /// <summary>Gets the failure the session ended with, or <see cref="TradeFailure.None"/>.</summary>
    public TradeFailure Failure { get; }

    /// <summary>Gets the reason the session was cancelled.</summary>
    public TradeCancelReason CancelReason { get; }

    /// <summary>Gets the number of offers the first participant made.</summary>
    public int OfferCountA { get; }

    /// <summary>Gets the number of offers the second participant made.</summary>
    public int OfferCountB { get; }

    /// <summary>Gets the offer version both confirmations refer to.</summary>
    public int Version { get; }

    /// <summary>Gets a value indicating whether the first participant confirmed the current version.</summary>
    public bool ConfirmedA { get; }

    /// <summary>Gets a value indicating whether the second participant confirmed the current version.</summary>
    public bool ConfirmedB { get; }

    /// <summary>Gets the tick the session was invited at.</summary>
    public long CreatedTick { get; }

    /// <summary>Gets the tick the invite expires at.</summary>
    public long InviteExpiryTick { get; }

    /// <summary>Gets a value indicating whether this projection names an active session.</summary>
    public bool Exists { get; }

    /// <summary>Determines whether a durable identity is one of the two participants.</summary>
    /// <param name="participant">The identity to test.</param>
    /// <returns><see langword="true"/> when the identity participates in this session.</returns>
    public bool HasParticipant(EntityKey participant) =>
        Exists && (ParticipantA.Equals(participant) || ParticipantB.Equals(participant));

    /// <summary>Gets the other participant of a session the identity belongs to.</summary>
    /// <param name="participant">One of the two participant identities.</param>
    /// <returns>The other participant, or <see cref="EntityKey.Empty"/> when the identity is not a participant.</returns>
    public EntityKey Other(EntityKey participant)
    {
        if (ParticipantA.Equals(participant))
        {
            return ParticipantB;
        }

        return ParticipantB.Equals(participant) ? ParticipantA : EntityKey.Empty;
    }

    /// <summary>Gets the zone-local handle of one participant.</summary>
    /// <param name="participant">One of the two participant identities.</param>
    /// <returns>The handle, or <see cref="EntityHandle.None"/> when the identity is not a participant.</returns>
    public EntityHandle HandleOf(EntityKey participant)
    {
        if (ParticipantA.Equals(participant))
        {
            return HandleA;
        }

        return ParticipantB.Equals(participant) ? HandleB : EntityHandle.None;
    }

    /// <summary>Gets the number of offers one participant made.</summary>
    /// <param name="participant">One of the two participant identities.</param>
    /// <returns>The offer count, or zero when the identity is not a participant.</returns>
    public int OfferCountOf(EntityKey participant)
    {
        if (ParticipantA.Equals(participant))
        {
            return OfferCountA;
        }

        return ParticipantB.Equals(participant) ? OfferCountB : 0;
    }

    /// <summary>Gets a value indicating whether a participant confirmed the current version.</summary>
    /// <param name="participant">One of the two participant identities.</param>
    /// <returns><see langword="true"/> when that participant confirmed the current offer version.</returns>
    public bool IsConfirmed(EntityKey participant)
    {
        if (ParticipantA.Equals(participant))
        {
            return ConfirmedA;
        }

        return ParticipantB.Equals(participant) && ConfirmedB;
    }

    /// <summary>Gets a value indicating whether the session still holds reservations.</summary>
    public bool HoldsReservations => State is TradeState.Offering or TradeState.Confirmed or TradeState.Committing;
}

/// <summary>The inline offer storage behind a trade session.</summary>
[InlineArray(TradeRegistry.MaxOffersPerSide)]
internal struct TradeOfferBuffer
{
    private TradeOffer _element0;

    /// <summary>Gets a read-only view over the first <paramref name="count"/> offers.</summary>
    /// <param name="count">The number of offers to expose.</param>
    /// <returns>A span over the buffer's own storage.</returns>
    internal readonly ReadOnlySpan<TradeOffer> AsReadOnlySpan(int count) =>
        System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(
            ref Unsafe.AsRef(in _element0),
            count);
}
