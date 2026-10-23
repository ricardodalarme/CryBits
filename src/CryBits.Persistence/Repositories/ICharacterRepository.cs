using CryBits.Core.Results;
using CryBits.Persistence.Models;
using System.Collections.Immutable;

namespace CryBits.Persistence.Repositories;

/// <summary>
/// Durable access to character rows and their versioned state document.
/// </summary>
/// <remarks>
/// <para>
/// Every member is asynchronous and cancellation-aware. Character persistence belongs to the
/// persistence worker; no member may be called on the simulation tick thread.
/// </para>
/// <para>
/// <see cref="UpdateAsync"/> is optimistic: the caller passes the version it read and the repository
/// stores version + 1. The repository is the only owner of the increment:
/// <see cref="CharacterRecord.WithState"/> deliberately leaves <see cref="CharacterRecord.Version"/>
/// unchanged, so the passed record must carry the expected version. A mismatch between
/// <see cref="CharacterRecord.Version"/> and <c>expectedVersion</c> is
/// <c>persistence.invalid_state</c>; a stale stored version is <c>persistence.conflict</c> and leaves
/// the stored record untouched.
/// </para>
/// <para>Failure matrix:</para>
/// <list type="bullet">
///   <item><description><c>persistence.not_found</c>: read, update, or delete of a missing character.</description></item>
///   <item><description><c>persistence.conflict</c>: the stored version differs from <c>expectedVersion</c>.</description></item>
///   <item><description><c>persistence.duplicate</c>: create or rename collides on the normalized name.</description></item>
///   <item><description><c>persistence.invalid_state</c>: negative or inconsistent expected/record version, or a row/document mismatch (the provider maps record construction failure to this code).</description></item>
///   <item><description><c>persistence.unavailable</c>: storage cannot be reached.</description></item>
///   <item><description><see cref="OperationCanceledException"/>: the supplied token is cancelled before the call completes.</description></item>
/// </list>
/// </remarks>
public interface ICharacterRepository
{
    /// <summary>Reads a character by identity.</summary>
    /// <param name="characterId">The character identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The character, or <c>persistence.not_found</c>.</returns>
    Task<Result<CharacterRecord>> GetAsync(
        Guid characterId,
        CancellationToken cancellationToken = default);

    /// <summary>Lists the characters owned by an account.</summary>
    /// <param name="accountId">The owning account identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The characters, ordered by normalized name; empty when the account has none.</returns>
    Task<Result<ImmutableArray<CharacterRecord>>> ListByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);

    /// <summary>Creates a character and its initial state document.</summary>
    /// <param name="character">The character to create. Its state should be persisted by the same call.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The stored character, or <c>persistence.duplicate</c> when the normalized name already exists.
    /// </returns>
    Task<Result<CharacterRecord>> CreateAsync(
        CharacterRecord character,
        CancellationToken cancellationToken = default);

    /// <summary>Stores a new state document at the next optimistic version.</summary>
    /// <param name="record">
    /// The record to store. Its <see cref="CharacterRecord.Version"/> must equal
    /// <c>expectedVersion</c>; the repository is the only writer of the increment.
    /// </param>
    /// <param name="expectedVersion">The version the caller read.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The stored record with <see cref="CharacterRecord.Version"/> incremented,
    /// <c>persistence.conflict</c> when the stored version differs from <c>expectedVersion</c>,
    /// <c>persistence.not_found</c> when the character does not exist, <c>persistence.invalid_state</c>
    /// when the record version is inconsistent or negative, or <c>persistence.duplicate</c> when the
    /// normalized name is already held by another character.
    /// </returns>
    Task<Result<CharacterRecord>> UpdateAsync(
        CharacterRecord record,
        long expectedVersion,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes a character row.</summary>
    /// <param name="characterId">The character identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success, or <c>persistence.not_found</c> when the character does not exist.</returns>
    Task<Result> DeleteAsync(
        Guid characterId,
        CancellationToken cancellationToken = default);
}
