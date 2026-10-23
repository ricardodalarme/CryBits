using CryBits.Core.Results;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.Repositories;

/// <summary>
/// Durable party membership.
/// </summary>
/// <remarks>
/// <para>
/// Every member is asynchronous and cancellation-aware. Party work belongs to the server's party
/// service and the persistence worker; no member may be called on the simulation tick thread.
/// </para>
/// <para>
/// The repository enforces one party per character: a character that already belongs to a party cannot
/// be added to another one, and that attempt returns <c>persistence.duplicate</c>. Removing the leader
/// returns <c>persistence.invalid_state</c>; leadership must be transferred or the party deleted
/// instead.
/// </para>
/// </remarks>
public interface IPartyRepository
{
    /// <summary>Finds the party a character belongs to.</summary>
    /// <param name="characterId">The character identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The party, or <c>persistence.not_found</c> when the character has no party.</returns>
    Task<Result<PartyRecord>> GetByCharacterAsync(
        Guid characterId,
        CancellationToken cancellationToken = default);

    /// <summary>Creates a party with its initial membership.</summary>
    /// <param name="party">The party to create. Its leader must already be a member.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The stored party, <c>persistence.duplicate</c> when a member already belongs to another party,
    /// or <c>persistence.invalid_state</c> when the membership shape is invalid.
    /// </returns>
    Task<Result<PartyRecord>> CreateAsync(
        PartyRecord party,
        CancellationToken cancellationToken = default);

    /// <summary>Adds a character to a party.</summary>
    /// <param name="partyId">The party identity.</param>
    /// <param name="characterId">The character to add.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The updated party, <c>persistence.not_found</c> when the party does not exist,
    /// <c>persistence.duplicate</c> when the character is already a member or is in another party, or
    /// <c>persistence.invalid_state</c> for an empty identity.
    /// </returns>
    Task<Result<PartyRecord>> AddMemberAsync(
        Guid partyId,
        Guid characterId,
        CancellationToken cancellationToken = default);

    /// <summary>Removes a member from a party.</summary>
    /// <param name="partyId">The party identity.</param>
    /// <param name="characterId">The character to remove.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The updated party, <c>persistence.not_found</c> when the party or membership does not exist, or
    /// <c>persistence.invalid_state</c> when the character is the leader.
    /// </returns>
    Task<Result<PartyRecord>> RemoveMemberAsync(
        Guid partyId,
        Guid characterId,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes a party and all of its membership.</summary>
    /// <param name="partyId">The party identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success, or <c>persistence.not_found</c> when the party does not exist.</returns>
    Task<Result> DeleteAsync(
        Guid partyId,
        CancellationToken cancellationToken = default);
}
