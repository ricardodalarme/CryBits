using CryBits.Contracts.Common;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>
/// A request to confirm the actor's side of a trade.
/// </summary>
/// <remarks>
/// The trade commits only when both participants have confirmed the same offer version. Changing an
/// offer after confirming clears both confirmations. The command names the offer version the client
/// saw, so a confirmation that arrives after the other side changed the offers is refused as stale
/// instead of silently confirming an offer set the player never saw.
/// </remarks>
public readonly record struct TradeConfirmCommand
{
    /// <summary>The version value that means "confirm whatever version is current".</summary>
    /// <remarks>
    /// A caller that has not tracked the trade version (for example an in-process test) may omit it.
    /// A real client always sends the version from the last trade update it received.
    /// </remarks>
    public const int CurrentOfferVersion = -1;

    /// <summary>Creates a trade confirm request that confirms the current offer version.</summary>
    /// <param name="actor">The player that confirms the trade.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="target">The other participant; must be a concrete handle.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, or <paramref name="actor"/> or <paramref name="target"/> is
    /// <see cref="EntityHandle.None"/>.
    /// </exception>
    public TradeConfirmCommand(EntityHandle actor, uint sequence, EntityHandle target)
        : this(actor, sequence, target, CurrentOfferVersion)
    {
    }

    /// <summary>Creates a trade confirm request naming the offer version the client saw.</summary>
    /// <param name="actor">The player that confirms the trade.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="target">The other participant; must be a concrete handle.</param>
    /// <param name="offerVersion">
    /// The offer version from the last trade update the client applied, or
    /// <see cref="CurrentOfferVersion"/> to confirm the current version.
    /// </param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> or <paramref name="target"/> is
    /// <see cref="EntityHandle.None"/>, or <paramref name="offerVersion"/> is negative other than
    /// <see cref="CurrentOfferVersion"/>.
    /// </exception>
    public TradeConfirmCommand(EntityHandle actor, uint sequence, EntityHandle target, int offerVersion)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Required(target, nameof(target));

        if (offerVersion < CurrentOfferVersion)
        {
            throw new CommandValidationException(
                CommandRejectionReason.OutOfRange,
                $"{nameof(offerVersion)} must be {CurrentOfferVersion} or a non-negative offer version.");
        }

        Actor = actor;
        Sequence = sequence;
        Target = target;
        OfferVersion = offerVersion;
    }

    /// <summary>Gets the player that confirms the trade.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the other participant.</summary>
    public EntityHandle Target { get; }

    /// <summary>Gets the offer version the client confirmed, or <see cref="CurrentOfferVersion"/>.</summary>
    public int OfferVersion { get; }
}
