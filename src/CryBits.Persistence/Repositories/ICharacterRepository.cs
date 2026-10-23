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
/// stores version + 1. A stale version returns <c>persistence.conflict</c> and leaves the stored record
/// untouched. A duplicate <see cref="CharacterRecord.NameNormalized"/> returns
/// <c>persistence.duplicate</c>.
/// </para>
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
    /// <param name="record">The record to store; its <see cref="CharacterRecord.Version"/> is ignored.</param>
    /// <param name="expectedVersion">The version the caller read.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>
    /// The stored record with <see cref="CharacterRecord.Version"/> incremented,
    /// <c>persistence.conflict</c> when the stored version differs from <paramref name="expectedVersion"/>,
    /// <c>persistence.not_found</c> when the character does not exist, or <c>persistence.duplicate</c>
    /// when the normalized name is already held by another character.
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
