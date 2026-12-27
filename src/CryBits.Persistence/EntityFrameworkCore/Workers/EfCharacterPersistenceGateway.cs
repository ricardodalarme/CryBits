using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Repositories;
using CryBits.Persistence.Models;
using CryBits.Persistence.Outbox;

namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// The EF Core gateway for the character persistence worker.
/// </summary>
/// <remarks>
/// Every operation opens and disposes its own store, so a save never shares a context with another
/// character and a debounce window never holds a database connection.
/// </remarks>
public sealed class EfCharacterPersistenceGateway : ICharacterPersistenceGateway
{
    private readonly Func<EfPersistenceStore> _storeFactory;

    /// <summary>Creates the gateway over a store factory.</summary>
    /// <param name="storeFactory">Creates a new, caller-owned store for one operation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="storeFactory"/> is <see langword="null"/>.</exception>
    public EfCharacterPersistenceGateway(Func<EfPersistenceStore> storeFactory)
    {
        ArgumentNullException.ThrowIfNull(storeFactory);
        _storeFactory = storeFactory;
    }

    /// <summary>Creates the gateway for a provider and connection string.</summary>
    /// <param name="provider">The provider to use.</param>
    /// <param name="connectionString">The provider connection string.</param>
    /// <returns>A gateway that opens one store per operation.</returns>
    public static EfCharacterPersistenceGateway For(
        PersistenceProvider provider,
        string connectionString) =>
        new(() => EfPersistenceStore.Create(provider, connectionString));

    /// <inheritdoc />
    public async Task<Result<CharacterRecord>> LoadAsync(
        Guid characterId,
        CancellationToken cancellationToken)
    {
        await using var store = _storeFactory();
        return await store.Characters.GetAsync(characterId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result<CharacterRecord>> SaveAsync(
        CharacterRecord record,
        long expectedVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var store = _storeFactory();
        return await store.Characters
            .UpdateAsync(record, expectedVersion, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<CharacterRecord>>> SaveTogetherAsync(
        ImmutableArray<CharacterRecord> records,
        ImmutableArray<OutboxMessage> changes,
        CancellationToken cancellationToken)
    {
        await using var store = _storeFactory();

        var begun = await store.UnitOfWork.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (begun.IsFailure)
        {
            return Result<ImmutableArray<CharacterRecord>>.Fail(begun.Error);
        }

        // Disposing an uncommitted transaction rolls it back, which covers every early return.
        await using var transaction = begun.Value;
        var stored = ImmutableArray.CreateBuilder<CharacterRecord>(records.Length);
        foreach (var record in records)
        {
            var saved = await store.Characters
                .UpdateAsync(record, record.Version, cancellationToken)
                .ConfigureAwait(false);
            if (saved.IsFailure)
            {
                return Result<ImmutableArray<CharacterRecord>>.Fail(saved.Error);
            }

            stored.Add(saved.Value);
        }

        foreach (var change in changes)
        {
            foreach (var bank in change.Banks)
            {
                await store.Banks.SaveAsync(bank, cancellationToken).ConfigureAwait(false);
            }

            var appended = await store.Outbox.EnqueueAsync(change, cancellationToken).ConfigureAwait(false);
            // Already stored means an earlier attempt committed and its answer was lost.
            if (appended.IsFailure && appended.Error.Code != PersistenceErrors.Duplicate)
            {
                return Result<ImmutableArray<CharacterRecord>>.Fail(appended.Error);
            }

            if (appended.IsSuccess && !change.History.IsDefaultOrEmpty)
            {
                var written = await store.History.AppendBatchAsync(change.History, cancellationToken).ConfigureAwait(false);
                if (written.IsFailure)
                {
                    return Result<ImmutableArray<CharacterRecord>>.Fail(written.Error);
                }
            }
        }

        var committed = await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return committed.IsSuccess
            ? Result<ImmutableArray<CharacterRecord>>.Ok(stored.MoveToImmutable())
            : Result<ImmutableArray<CharacterRecord>>.Fail(committed.Error);
    }
}
