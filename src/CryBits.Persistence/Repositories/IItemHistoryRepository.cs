using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.Records;

namespace CryBits.Persistence.Repositories;

/// <summary>Append-only durable access to the item and money history ledger.</summary>
public interface IItemHistoryRepository
{
    /// <summary>Appends a batch of entries in one transaction.</summary>
    /// <param name="records">The entries to append; each identity is unique.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>Success, or a stable persistence failure.</returns>
    Task<Result> AppendBatchAsync(
        ImmutableArray<ItemHistoryRecord> records,
        CancellationToken cancellationToken = default
    );

    /// <summary>Lists one character's entries in time order.</summary>
    /// <param name="characterId">The character identity.</param>
    /// <param name="from">The inclusive lower bound, or <see langword="null"/>.</param>
    /// <param name="to">The inclusive upper bound, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The entries, oldest first.</returns>
    Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByCharacterAsync(
        Guid characterId,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>Lists every entry of one item lot trace, in time order.</summary>
    /// <param name="traceId">The trace identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The entries, oldest first.</returns>
    Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByTraceAsync(
        Guid traceId,
        CancellationToken cancellationToken = default
    );

    /// <summary>Lists the newest entries of one item definition.</summary>
    /// <param name="itemId">The item definition identity.</param>
    /// <param name="limit">The maximum number of rows.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The newest rows, oldest first.</returns>
    Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByItemAsync(
        Guid itemId,
        int limit = 200,
        CancellationToken cancellationToken = default
    );

    /// <summary>Lists every entry belonging to one trade reference.</summary>
    /// <param name="reference">The trade identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The entries, oldest first.</returns>
    Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByReferenceAsync(
        long reference,
        CancellationToken cancellationToken = default
    );

    /// <summary>Lists all entries, optionally bounded by time.</summary>
    /// <param name="from">The inclusive lower bound, or <see langword="null"/>.</param>
    /// <param name="to">The inclusive upper bound, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The entries, oldest first.</returns>
    Task<Result<ImmutableArray<ItemHistoryRecord>>> ListAllAsync(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>Returns the latest trace identity for each character and item pair in the ledger.</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A map from <c>(CharacterId, ItemId)</c> to the latest <c>TraceId</c>.</returns>
    Task<Result<ImmutableDictionary<(Guid CharacterId, Guid ItemId), Guid>>> GetLatestTracesAsync(
        CancellationToken cancellationToken = default
    );

    /// <summary>Removes entries older than a cutoff, optionally only one kind, for the retention policy.</summary>
    /// <param name="cutoff">Entries recorded before this time are removed.</param>
    /// <param name="kind">The kind to prune, or <see langword="null"/> for every kind.</param>
    /// <param name="cancellationToken">Cancels the prune.</param>
    /// <returns>The number of removed rows.</returns>
    Task<Result<int>> PruneBeforeAsync(
        DateTimeOffset cutoff,
        ItemHistoryKind? kind = null,
        CancellationToken cancellationToken = default
    );
}
