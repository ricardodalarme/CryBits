using CryBits.Core.Results;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// The narrow durable seam the character worker needs.
/// </summary>
/// <remarks>
/// The worker never holds a context across a debounce window. A gateway opens a fresh provider scope per
/// operation, which keeps a slow save from pinning a connection and lets the worker run headless in tests.
/// </remarks>
public interface ICharacterPersistenceGateway
{
    /// <summary>Reads the current stored character.</summary>
    /// <param name="characterId">The character identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The stored record, or a stable persistence failure.</returns>
    Task<Result<CharacterRecord>> LoadAsync(Guid characterId, CancellationToken cancellationToken);

    /// <summary>Writes a snapshot at the next optimistic version.</summary>
    /// <param name="record">The record to write; its version is the expected version.</param>
    /// <param name="expectedVersion">The version the snapshot was read at.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The stored record, <c>persistence.conflict</c>, or another stable failure.</returns>
    Task<Result<CharacterRecord>> SaveAsync(
        CharacterRecord record,
        long expectedVersion,
        CancellationToken cancellationToken);
}
