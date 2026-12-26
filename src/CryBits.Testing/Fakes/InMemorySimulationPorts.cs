using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Snapshots;

namespace CryBits.Testing.Fakes;

/// <summary>
/// An in-memory trade journal for isolated harness runs.
/// </summary>
/// <remarks>
/// A harness run commits trades through the same journal gate a server uses. The fake records the entries and
/// can refuse them, which is how a test proves a rejected journal entry leaves both inventories untouched.
/// </remarks>
public sealed class InMemoryTradeJournal : ITradeJournal
{
    private readonly List<TradeJournalEntry> _entries = [];

    /// <summary>Gets or sets a value indicating whether the journal accepts entries.</summary>
    public bool Accept { get; set; } = true;

    /// <summary>Gets the accepted entries, in recording order.</summary>
    public IReadOnlyList<TradeJournalEntry> Entries => _entries;

    /// <summary>Gets the number of record attempts.</summary>
    public int AttemptCount { get; private set; }

    /// <summary>Gets the number of refused entries.</summary>
    public int RejectedCount { get; private set; }

    /// <inheritdoc />
    public bool TryRecord(in TradeJournalEntry entry)
    {
        AttemptCount++;

        if (!Accept)
        {
            RejectedCount++;
            return false;
        }

        _entries.Add(entry);
        return true;
    }
}

/// <summary>
/// A character snapshot sink that records every accepted snapshot for isolated harness runs.
/// </summary>
/// <remarks>
/// The sink copies the value snapshot and never performs I/O, so the persistence phase of a harness tick can
/// run exactly as it does on a server. <see cref="Accept"/> lets a test exercise the degraded-retry path.
/// </remarks>
public sealed class RecordingCharacterSnapshotSink : ICharacterSnapshotSink
{
    private readonly List<CharacterSnapshot> _snapshots = [];

    /// <summary>Gets or sets a value indicating whether the sink accepts snapshots.</summary>
    public bool Accept { get; set; } = true;

    /// <summary>Gets the accepted snapshots, in enqueue order.</summary>
    public IReadOnlyList<CharacterSnapshot> Snapshots => _snapshots;

    /// <summary>Gets the number of refused snapshots.</summary>
    public int RejectedCount { get; private set; }

    /// <inheritdoc />
    public bool TryEnqueue(in CharacterSnapshot snapshot)
    {
        if (!Accept)
        {
            RejectedCount++;
            return false;
        }

        _snapshots.Add(snapshot);
        return true;
    }
}
