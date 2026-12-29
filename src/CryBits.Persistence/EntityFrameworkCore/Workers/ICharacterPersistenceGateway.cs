using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.Outbox;
using CryBits.Persistence.Records;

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
        CancellationToken cancellationToken
    );

    /// <summary>Writes several characters and the records of why they changed in one transaction.</summary>
    /// <param name="records">The characters to write, each carrying the version it expects to replace.</param>
    /// <param name="changes">The durable records of the change, such as committed trades.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The stored characters, or a stable failure after which nothing was written.</returns>
    Task<Result<ImmutableArray<CharacterRecord>>> SaveTogetherAsync(
        ImmutableArray<CharacterRecord> records,
        ImmutableArray<OutboxMessage> changes,
        CancellationToken cancellationToken
    );
}
