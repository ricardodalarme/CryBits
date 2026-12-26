using CryBits.Content.Definitions;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Inventory;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using CryBits.Server.History;
using CryBits.Server.Ticking;
using CryBits.Simulation.GroundItems;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Trade;
using Microsoft.Extensions.Logging;
using System.Globalization;
using SimulationSnapshot = CryBits.Simulation.Snapshots.CharacterSnapshot;

namespace CryBits.Server.Persistence;

/// <summary>
/// The ledger of saves that write two characters at once, from staging until the worker stored them.
/// </summary>
/// <remarks>Guarded by the gate of <see cref="CharacterRoster"/>.</remarks>
public sealed class JointSaves
{
    private readonly ICharacterPersistenceWorker _worker;

    private readonly ILogger _logger;

    private readonly CharacterRoster _roster;

    private readonly Dictionary<Guid, PendingPair> _pendingPairs = [];

    private readonly List<Guid> _pendingPairScratch = [];

    private readonly int _stuckTradeTicks;

    internal JointSaves(
        ICharacterPersistenceWorker worker,
        CharacterRoster roster,
        int stuckTradeTicks,
        ILogger logger)
    {
        _worker = worker;
        _roster = roster;
        _stuckTradeTicks = stuckTradeTicks;
        _logger = logger;
    }

    /// <summary>Records a pair whose zone tick has not committed.</summary>
    internal void Stage(Guid changeId, TradeId? tradeId, EntityKey firstKey, EntityKey secondKey, Guid firstId, Guid secondId, long tick) =>
        _pendingPairs[changeId] = new PendingPair(
            changeId, tradeId, firstKey, secondKey, firstId, secondId, PendingPairState.Staged, tick, tick);

    /// <summary>Records that the worker accepted a pair.</summary>
    internal void Enqueued(Guid changeId, TradeId? tradeId, EntityKey firstKey, EntityKey secondKey, Guid firstId, Guid secondId, long tick)
    {
        if (_pendingPairs.TryGetValue(changeId, out var pending))
        {
            pending.State = PendingPairState.Enqueued;
            pending.EnqueuedTick = tick;
            pending.LastLoggedTick = tick;
            return;
        }

        _pendingPairs[changeId] = new PendingPair(
            changeId, tradeId, firstKey, secondKey, firstId, secondId, PendingPairState.Enqueued, tick, tick);
    }

    /// <summary>Reports whether a trade has reached durable storage.</summary>
    /// <param name="trade">The trade identity.</param>
    /// <returns><see langword="true"/> once the worker no longer holds the pair.</returns>
    public bool IsStored(TradeId trade)
    {
        lock (_roster.Gate)
        {
            foreach (var pending in _pendingPairs.Values)
            {
                if (pending.TradeId is { } pendingTrade && pendingTrade.Equals(trade))
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Determines whether a character is named by a not-yet-stored joint save.</summary>
    internal bool HasPendingPairLocked(Guid characterId)
    {
        foreach (var pending in _pendingPairs.Values)
        {
            if (pending.FirstId == characterId || pending.SecondId == characterId)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Removes a staged pending pair when its trade is refused before acceptance.</summary>
    internal void RemoveStagedLocked(Guid changeId)
    {
        if (_pendingPairs.TryGetValue(changeId, out var pending)
            && pending.State == PendingPairState.Staged)
        {
            _pendingPairs.Remove(changeId);
        }
    }

    /// <summary>Forgets every pair of a zone tick that will not commit.</summary>
    internal void DiscardStaged()
    {
        lock (_roster.Gate)
        {
            // Scan the pending-pair ledger itself: CommitZoneEffects clears the staged lists in its finally
            // before the pipeline calls this, so a staged trade left uncommitted by an earlier refusal would
            // otherwise keep HasPendingSave stuck forever.
            _pendingPairScratch.Clear();
            foreach (var pair in _pendingPairs)
            {
                if (pair.Value.State == PendingPairState.Staged)
                {
                    _pendingPairScratch.Add(pair.Key);
                }
            }

            for (var index = 0; index < _pendingPairScratch.Count; index++)
            {
                _pendingPairs.Remove(_pendingPairScratch[index]);
            }

            _pendingPairScratch.Clear();
        }
    }

    /// <summary>Marks stored pairs done and logs a pair that stays unstored past the threshold.</summary>
    internal void Update(Tick tick)
    {
        if (_pendingPairs.Count == 0)
        {
            return;
        }

        lock (_roster.Gate)
        {
            _pendingPairScratch.Clear();

            foreach (var pair in _pendingPairs)
            {
                var changeId = pair.Key;
                var pending = pair.Value;
                if (pending.State != PendingPairState.Enqueued)
                {
                    continue;
                }

                if (!_worker.IsJointSavePending(changeId))
                {
                    _pendingPairScratch.Add(changeId);
                    continue;
                }

                var elapsed = tick.Value - pending.EnqueuedTick;
                if (elapsed >= _stuckTradeTicks && tick.Value - pending.LastLoggedTick >= _stuckTradeTicks)
                {
                    pending.LastLoggedTick = tick.Value;
                    if (pending.TradeId is { } trade)
                    {
                        _logger.LogError(
                            "The joint save of trade {TradeId} for characters {FirstCharacterId} and {SecondCharacterId} has not been stored after {ElapsedTicks} ticks (threshold {ThresholdTicks}); the trade completion stays withheld while the pair is retried.",
                            trade,
                            pending.FirstId,
                            pending.SecondId,
                            elapsed,
                            _stuckTradeTicks);
                    }
                    else
                    {
                        _logger.LogError(
                            "The joint save of item pickup change {ChangeId} for characters {FirstCharacterId} and {SecondCharacterId} has not been stored after {ElapsedTicks} ticks (threshold {ThresholdTicks}); the pair is retried while both claims wait.",
                            changeId,
                            pending.FirstId,
                            pending.SecondId,
                            elapsed,
                            _stuckTradeTicks);
                    }
                }
            }

            for (var index = 0; index < _pendingPairScratch.Count; index++)
            {
                var changeId = _pendingPairScratch[index];
                if (_pendingPairs.Remove(changeId, out var removed))
                {
                    _roster.PruneByIdLocked(removed.FirstId);
                    _roster.PruneByIdLocked(removed.SecondId);
                }
            }

            _pendingPairScratch.Clear();
        }
    }

    /// <summary>Builds a deterministic non-empty change identity for an outbox record.</summary>
    internal static Guid ChangeId(ulong domain, Guid identity, long tick)
    {
        Span<byte> bytes = stackalloc byte[16];
        _ = identity.TryWriteBytes(bytes);
        return BuildChangeId(domain, bytes, tick);
    }

    /// <summary>Builds a deterministic non-empty change identity for an outbox record.</summary>
    internal static Guid ChangeId(ulong domain, ulong identity, long tick)
    {
        Span<byte> bytes = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes, identity);
        return BuildChangeId(domain, bytes, tick);
    }

    /// <summary>Mixes a domain, identity, and tick into a versioned non-empty GUID.</summary>
    private static Guid BuildChangeId(ulong domain, ReadOnlySpan<byte> identity, long tick)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;

        var hash = offsetBasis;
        for (var index = 0; index < identity.Length; index++)
        {
            hash = (hash ^ identity[index]) * prime;
        }

        hash = (hash ^ domain) * prime;
        hash = (hash ^ unchecked((ulong)tick)) * prime;

        var second = hash;
        second ^= second >> 30;
        second *= 0xBF58476D1CE4E5B9UL;
        second ^= second >> 27;
        second *= 0x94D049BB133111EBUL;
        second ^= second >> 31;

        Span<byte> bytes = stackalloc byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes, hash);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], second);
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x70);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }

    /// <summary>The state of a joint save in the pending-pair ledger.</summary>
    private enum PendingPairState
    {
        /// <summary>The pair was recorded for a staged zone tick and not yet handed to the worker.</summary>
        Staged = 0,

        /// <summary>The worker accepted the pair and has not reported it stored yet.</summary>
        Enqueued = 1,
    }

    /// <summary>One joint save in the ledger, covering a trade or a pickup between two characters.</summary>
    private sealed class PendingPair(
        Guid changeId,
        TradeId? tradeId,
        EntityKey firstKey,
        EntityKey secondKey,
        Guid firstId,
        Guid secondId,
        PendingPairState state,
        long enqueuedTick,
        long lastLoggedTick)
    {
        /// <summary>The identity of the outbox change record this pair is written with.</summary>
        public Guid ChangeId { get; } = changeId;

        /// <summary>The trade identity, or <see langword="null"/> for an item pickup pair.</summary>
        public TradeId? TradeId { get; } = tradeId;

        /// <summary>The durable identity of the first participant.</summary>
        public EntityKey FirstKey { get; } = firstKey;

        /// <summary>The durable identity of the second participant.</summary>
        public EntityKey SecondKey { get; } = secondKey;

        /// <summary>The durable identity of the first stored character.</summary>
        public Guid FirstId { get; } = firstId;

        /// <summary>The durable identity of the second stored character.</summary>
        public Guid SecondId { get; } = secondId;

        /// <summary>Whether the pair is staged for a zone tick or already accepted by the worker.</summary>
        public PendingPairState State { get; set; } = state;

        /// <summary>The tick the pair was enqueued at.</summary>
        public long EnqueuedTick { get; set; } = enqueuedTick;

        /// <summary>The last tick a stuck-pair log was written.</summary>
        public long LastLoggedTick { get; set; } = lastLoggedTick;
    }
}
