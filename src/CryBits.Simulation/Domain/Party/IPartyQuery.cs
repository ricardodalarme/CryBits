using CryBits.Core.Ids;

namespace CryBits.Simulation.Domain.Party;

/// <summary>
/// The read-only party view a simulation system consults.
/// </summary>
/// <remarks>
/// <para>
/// The contract mirrors the target architecture's <c>IPartyQuery</c>: experience splitting reads the party
/// registry directly instead of a per-entity component, so there is no <c>XpShareComponent</c> to keep in
/// sync and no recursive share intent that re-splits a share.
/// </para>
/// <para>
/// Every method is a pure read: it must not allocate, mutate the registry, or consult the wall clock. The
/// composition root hands the same registry instance to the leveling system and to the party system.
/// </para>
/// </remarks>
public interface IPartyQuery
{
    /// <summary>Reads the roster of the party a member belongs to.</summary>
    /// <param name="member">The durable member identity.</param>
    /// <param name="party">The immutable roster view when the member belongs to a party.</param>
    /// <returns><see langword="true"/> when the member belongs to a party.</returns>
    bool TryGetParty(EntityKey member, out PartyView party);

    /// <summary>Copies the durable identities of the members of a member's party.</summary>
    /// <param name="member">The durable member identity.</param>
    /// <param name="destination">
    /// The buffer to fill with member identities, in join order. Extra slots are left untouched.
    /// </param>
    /// <returns>
    /// The number of members copied, or zero when the member belongs to no party or the destination is
    /// empty.
    /// </returns>
    int CopyPartyMembers(EntityKey member, Span<EntityKey> destination);
}
