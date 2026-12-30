using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Persistence.Records;
using CryBits.Server.Metrics;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Saving.Ledgers;

/// <summary>
/// Stores a trade as one transaction with both characters, staged until its zone tick commits.
/// </summary>
public sealed class TradeLedger : ITradeJournal, IZoneStagedLedger
{
    private readonly ICharacterPersistenceWorker _worker;

    private readonly ItemHistoryWriter? _history;

    private readonly PersistenceMetrics? _metrics;

    private readonly ILogger _logger;

    private readonly SaveScheduler _scheduler;
    private readonly CharacterRoster _roster;
    private readonly JointSaves _jointSaves;

    private readonly List<StagedTrade> _stagedTrades = [];

    private const ulong TradeChangeDomain = 0x74726164652E636DUL;

    private ZoneId _stagingZone = ZoneId.Empty;

    internal TradeLedger(
        ICharacterPersistenceWorker worker,
        SaveScheduler scheduler,
        CharacterRoster roster,
        JointSaves jointSaves,
        PersistenceMetrics? metrics,
        ILogger logger,
        ItemHistoryWriter? history
    )
    {
        _worker = worker;
        _scheduler = scheduler;
        _roster = roster;
        _jointSaves = jointSaves;
        _metrics = metrics;
        _logger = logger;
        _history = history;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Refuses, which cancels the trade, when either character cannot be saved. An accepted trade is written
    /// as one transaction with both characters. Inside a zone effect scope the record is staged, preflighted
    /// before <c>EndTick</c>, and applied only after the zone tick commits (ADR-069).
    /// </remarks>
    public bool TryRecord(in TradeJournalEntry entry)
    {
        if (_scheduler.IsSealed)
        {
            return false;
        }

        lock (_scheduler.HandoverGate)
            lock (_roster.Gate)
            {
                if (
                    _scheduler.IsSealed
                    || !TryApplyTrade(entry, entry.ParticipantA, entry.InventoryA, entry.EquipmentA, out var first)
                    || !TryApplyTrade(entry, entry.ParticipantB, entry.InventoryB, entry.EquipmentB, out var second)
                )
                {
                    return false;
                }

                var json = string.Create(
                    CultureInfo.InvariantCulture,
                    $$"""{"trade":"{{entry.Trade}}","tick":{{entry.Tick.Value}},"characters":["{{first.Id}}","{{second.Id}}"]}"""
                );
                var changeId = JointSaves.ChangeId(TradeChangeDomain, entry.Trade.Value, entry.Tick.Value);

                _jointSaves.Stage(
                    changeId,
                    entry.Trade,
                    entry.ParticipantA,
                    entry.ParticipantB,
                    first.Id,
                    second.Id,
                    _scheduler.CurrentTick().Value
                );

                if (!_stagingZone.IsEmpty)
                {
                    _stagedTrades.Add(new StagedTrade(entry, first, second, json));
                    return true;
                }

                return CommitTradeLocked(in entry, first, second, json);
            }
    }

    /// <summary>Hands one validated trade to the worker and updates the entries only on acceptance.</summary>
    private bool CommitTradeLocked(
        in TradeJournalEntry entry,
        CharacterRecord first,
        CharacterRecord second,
        string json
    )
    {
        var changeId = JointSaves.ChangeId(TradeChangeDomain, entry.Trade.Value, entry.Tick.Value);

        if (
            !_roster.ByKey.TryGetValue(entry.ParticipantA, out var firstEntry)
            || !_roster.ByKey.TryGetValue(entry.ParticipantB, out var secondEntry)
        )
        {
            _jointSaves.RemoveStagedLocked(changeId);
            _metrics?.Rejected();
            return false;
        }

        // Custody effects and same-tick custom-equipment updates advance entry.Raw between staging and commit.
        first = PendingReturns.With(
            first with
            {
                State = first.State with { CustomEquipment = firstEntry.Raw.State.CustomEquipment },
            },
            PendingReturns.Read(firstEntry.Raw)
        );
        second = PendingReturns.With(
            second with
            {
                State = second.State with { CustomEquipment = secondEntry.Raw.State.CustomEquipment },
            },
            PendingReturns.Read(secondEntry.Raw)
        );

        // Stored with the two characters, so a crash never keeps a trade without its history.
        if (
            _scheduler.IsSealed
            || !_worker.TryEnqueueJointSave(
                first,
                second,
                "trade.committed",
                json,
                changeId,
                _history?.BuildTradeRows(entry.History) ?? []
            )
        )
        {
            _metrics?.Rejected();
            _jointSaves.RemoveStagedLocked(changeId);
            return false;
        }

        // Worker accepted: only now apply entries, clocks, ticks, and the pending pair.
        _scheduler.Queue.Discard(first.Id);
        _scheduler.Queue.Discard(second.Id);
        firstEntry.Raw = first;
        firstEntry.RawTick = entry.Tick.Value;
        firstEntry.ProjectionConsumed = false;
        secondEntry.Raw = second;
        secondEntry.RawTick = entry.Tick.Value;
        secondEntry.ProjectionConsumed = false;
        CharacterRoster.MarkPlayedLocked(firstEntry, first.State.PlayedTicks, entry.Tick.Value);
        CharacterRoster.MarkPlayedLocked(secondEntry, second.State.PlayedTicks, entry.Tick.Value);

        _jointSaves.Enqueued(
            changeId,
            entry.Trade,
            entry.ParticipantA,
            entry.ParticipantB,
            first.Id,
            second.Id,
            _scheduler.CurrentTick().Value
        );

        return true;
    }

    /// <inheritdoc />
    public bool StoresHistory => _history is not null;

    /// <inheritdoc />
    public bool IsStored(TradeId trade) => _jointSaves.IsStored(trade);

    /// <summary>Builds a trade participant's raw record from the staged result and its current raw state.</summary>
    private bool TryApplyTrade(
        in TradeJournalEntry entry,
        EntityKey key,
        InventoryState inventory,
        EquipmentState? equipment,
        [NotNullWhen(true)] out CharacterRecord? record
    )
    {
        if (!_roster.ByKey.TryGetValue(key, out var entryState))
        {
            record = null;
            return false;
        }

        record = _roster.BuildInventoryRecordLocked(entryState, entryState.Raw, inventory, equipment, entry.Tick.Value);
        return true;
    }

    bool IZoneStagedLedger.HasStaged => _stagedTrades.Count > 0;

    void IZoneStagedLedger.BeginZone(ZoneId zone)
    {
        _stagedTrades.Clear();
        _stagingZone = zone;
    }

    void IZoneStagedLedger.CloseZone() => _stagingZone = ZoneId.Empty;

    void IZoneStagedLedger.DiscardStaged()
    {
        _stagedTrades.Clear();
        _stagingZone = ZoneId.Empty;
    }

    void IZoneStagedLedger.AddStagedKeys(HashSet<EntityKey> saved)
    {
        foreach (var trade in _stagedTrades)
        {
            saved.Add(trade.Entry.ParticipantA);
            saved.Add(trade.Entry.ParticipantB);
        }
    }

    /// <summary>Checks that every staged trade can commit.</summary>
    int IZoneStagedLedger.PrepareStaged(ZoneId zone)
    {
        lock (_roster.Gate)
        {
            foreach (var trade in _stagedTrades)
            {
                if (trade.First.Id == trade.Second.Id)
                {
                    throw ItemLedger.CommitRefusal(
                        $"The staged trade {trade.Entry.Trade} of zone {zone} names character {trade.First.Id} on both sides and cannot be committed."
                    );
                }

                if (
                    !_roster.ByKey.ContainsKey(trade.Entry.ParticipantA)
                    || !_roster.ByKey.ContainsKey(trade.Entry.ParticipantB)
                )
                {
                    throw ItemLedger.CommitRefusal(
                        $"The staged trade {trade.Entry.Trade} of zone {zone} names a participant without a durable binding and cannot be committed."
                    );
                }
            }
        }

        return _stagedTrades.Count;
    }

    void IZoneStagedLedger.CommitStaged(ZoneId zone)
    {
        // Trades are recorded in the global-domain phase and snapshots in the persistence phase, so this
        // is the same order the effects would have been applied in without staging.
        for (var index = 0; index < _stagedTrades.Count; index++)
        {
            var trade = _stagedTrades[index];
            var entry = trade.Entry;
            bool committed;
            lock (_scheduler.HandoverGate)
                lock (_roster.Gate)
                {
                    committed = CommitTradeLocked(in entry, trade.First, trade.Second, trade.Json);
                }

            if (!committed)
            {
                _logger.LogError(
                    "The staged trade of {TradeId} in zone {ZoneId} was refused when its zone committed; the tick is aborted so the applied trade is discarded.",
                    entry.Trade,
                    zone
                );
                throw ItemLedger.CommitRefusal(
                    $"The staged trade {entry.Trade} of zone {zone} was refused when its zone committed; the zone tick must not commit."
                );
            }
        }
    }

    /// <summary>A validated trade record waiting for its zone tick to commit.</summary>
    private readonly record struct StagedTrade(
        TradeJournalEntry Entry,
        CharacterRecord First,
        CharacterRecord Second,
        string Json
    );
}
