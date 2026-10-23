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
/// instead. The member roster is stored in the deterministic order defined by
/// <see cref="PartyRecord.MemberCharacterIds"/>, so it round-trips unchanged.
/// </para>
/// <para>
/// <see cref="AddMemberAsync"/> is optimistic: the caller cites the <see cref="PartyRecord.Version"/>
/// it read and the repository stores <c>Version + 1</c>. A record whose version differs from
/// <c>expectedVersion</c> is rejected with <c>persistence.invalid_state</c>. A stale
/// stored version is <c>persistence.conflict</c>, so two concurrent joins cannot both be accepted.
/// </para>
/// <para>Failure matrix:</para>
/// <list type="bullet">
///   <item><description><c>persistence.not_found</c>: a party or membership does not exist.</description></item>
///   <item><description><c>persistence.conflict</c>: the stored party version differs from <c>expectedVersion</c>.</description></item>
///   <item><description><c>persistence.duplicate</c>: a party identity exists, a member repeats, or a character already belongs to a party.</description></item>
///   <item><description><c>persistence.invalid_state</c>: empty identity, leader removal, negative or inconsistent expected version.</description></item>
///   <item><description><c>persistence.unavailable</c>: storage cannot be reached.</description></item>
///   <item><description><see cref="OperationCanceledException"/>: the supplied token is cancelled before the call completes.</description></item>
/// </list>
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

    /// <summary>Creates a party with its initial membership atomically.</summary>
    /// <param name="party">The party to create. Its leader must already be a member.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The stored party, <c>persistence.duplicate</c> when the identity exists or any member already
    /// belongs to another party, or <c>persistence.invalid_state</c> when the membership shape is
    /// invalid.
    /// </returns>
    /// <remarks>
    /// Creation is all-or-nothing: if a later member collides, no party and no partial membership row
    /// is stored.
    /// </remarks>
    Task<Result<PartyRecord>> CreateAsync(
        PartyRecord party,
        CancellationToken cancellationToken = default);

    /// <summary>Adds a character to a party at the next optimistic version.</summary>
    /// <param name="partyId">The party identity.</param>
    /// <param name="characterId">The character to add.</param>
    /// <param name="expectedVersion">The party version the caller read.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The updated party with <see cref="PartyRecord.Version"/> incremented,
    /// <c>persistence.not_found</c> when the party does not exist, <c>persistence.conflict</c> when the
    /// stored version differs from <c>expectedVersion</c>, <c>persistence.duplicate</c>
    /// when the character is already a member or is in another party, or
    /// <c>persistence.invalid_state</c> for an empty identity, a negative expected version, or an
    /// inconsistent record version.
    /// </returns>
    Task<Result<PartyRecord>> AddMemberAsync(
        Guid partyId,
        Guid characterId,
        long expectedVersion,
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
