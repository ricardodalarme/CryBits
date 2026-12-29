using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Persistence.Records;

namespace CryBits.Server.Saving;

/// <summary>
/// The characters in the world and the latest durable record of each, under one gate.
/// </summary>
/// <remarks>
/// The tick thread writes these tables while a session drain and a character load read them on their own
/// threads. Lock order is <c>handover gate -&gt; this gate -&gt; queue/worker</c>; the gate is never held
/// across an await or blocking I/O.
/// </remarks>
public sealed class CharacterRoster
{
    /// <summary>
    /// Guards every custody entry, ground stack, pending pair, and projection table.
    /// </summary>
    /// <remarks>
    /// The tick thread writes these tables, while a session drain and a character load read or mutate them
    /// on their own threads, so leaving them unguarded is a data race on a plain dictionary. One gate covers
    /// every access. Lock order is <c>_handoverGate -&gt; Gate -&gt; queue/worker</c>. The gate may be
    /// held across a non-blocking queue or worker enqueue: a pair must compute its durables, enqueue, and
    /// only then update the entries without a drain observing a half-committed pair. It is never held across
    /// an await or blocking I/O.
    /// </remarks>
    internal Lock Gate { get; } = new();

    internal Dictionary<EntityKey, CharacterEntry> ByKey { get; } = [];

    internal Dictionary<Guid, CharacterEntry> ByCharacter { get; } = [];

    private readonly SaveScheduler _scheduler;

    /// <summary>Whether something besides the binding still needs an entry; set by the item ledger.</summary>
    internal Func<CharacterEntry, bool> IsHeld { get; set; } = static _ => false;

    /// <summary>Invoked under <see cref="Gate"/> when an entry is bound into the roster.</summary>
    internal Action<Guid, Guid>? OnBound { get; set; }

    /// <summary>Invoked under <see cref="Gate"/> when an entry is pruned after leaving the world.</summary>
    internal Action<Guid, Guid>? OnPruned { get; set; }

    private readonly TimeProvider _timeProvider;

    internal CharacterRoster(SaveScheduler scheduler, TimeProvider timeProvider)
    {
        _scheduler = scheduler;
        _timeProvider = timeProvider;
    }

    /// <summary>The number of characters whose identity is currently bound to a durable record.</summary>
    /// <remarks>Read under the state gate: a drain may unbind a character on another thread.</remarks>
    public int BoundCharacterCount
    {
        get
        {
            lock (Gate)
            {
                var count = 0;
                foreach (var entry in ByCharacter.Values)
                {
                    if (entry.Bound)
                    {
                        count++;
                    }
                }

                return count;
            }
        }
    }

    /// <summary>Binds a spawned character entity to the durable record its session loaded.</summary>
    /// <param name="key">The stable entity key the spawn produced.</param>
    /// <param name="record">The loaded record.</param>
    /// <exception cref="ArgumentException"><paramref name="key"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>
    /// The binding is keyed by both the entity key the simulation uses and the durable character identity,
    /// so rebinding the same character under a new key (a reconnect after a zone handoff or a respawn on a
    /// fresh entity) replaces the old binding instead of leaking it. The identity is authoritative: a
    /// character has at most one binding at a time.
    /// </para>
    /// <para>
    /// The key must stay stable for the whole life of the spawned entity and is released through
    /// <see cref="UnbindCharacter(EntityKey)"/> on despawn or zone leave; a host that never unbinds keeps
    /// one small record per character that ever played, which is a leak, not a save.
    /// </para>
    /// </remarks>
    public void BindCharacter(EntityKey key, CharacterRecord record)
    {
        _ = EnsureCharacterBound(key, record);
    }

    /// <summary>Binds a character unless the same entity key is already bound to the same durable version.</summary>
    /// <param name="key">The stable entity key the spawn produced.</param>
    /// <param name="record">The loaded record.</param>
    /// <returns>
    /// <see langword="true"/> when a binding was created or replaced; <see langword="false"/> when the same
    /// entity key was already bound to the same durable record version and nothing changed.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="key"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="record"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The spawn step binds the character once and replication registration calls this again when the
    /// first observer is created. The second call must not reset the played-time origin or discard the
    /// projection the tick already produced, so an already-bound identical version is a no-op.
    /// </remarks>
    public bool EnsureCharacterBound(EntityKey key, CharacterRecord record)
    {
        if (key.IsEmpty)
        {
            throw new ArgumentException("A character binding must name a real entity key.", nameof(key));
        }

        ArgumentNullException.ThrowIfNull(record);

        lock (Gate)
        {
            ByCharacter.TryGetValue(record.Id, out var entry);

            if (
                entry is not null
                && entry.Bound
                && entry.Key.Equals(key)
                && entry.Raw.Id == record.Id
                && entry.Raw.Version == record.Version
            )
            {
                return false;
            }

            if (entry is null)
            {
                entry = new CharacterEntry(record.Id, key);
                ByCharacter[record.Id] = entry;
            }
            else if (!entry.Key.Equals(key))
            {
                if (ByKey.TryGetValue(entry.Key, out var previous) && ReferenceEquals(previous, entry))
                {
                    ByKey.Remove(entry.Key);
                }

                entry.Key = key;
            }

            if (ByKey.TryGetValue(key, out var occupant) && !ReferenceEquals(occupant, entry))
            {
                if (
                    ByCharacter.TryGetValue(occupant.CharacterId, out var byCharacter)
                    && ReferenceEquals(byCharacter, occupant)
                )
                {
                    ByCharacter.Remove(occupant.CharacterId);
                }

                occupant.Bound = false;
            }

            ByKey[key] = entry;

            var wasBound = entry.Bound;
            entry.Raw = record;
            entry.RawTick = _scheduler.CurrentTick().Value;
            entry.Bound = true;
            entry.ProjectionConsumed = false;
            entry.Lingering = false;

            if (!wasBound || entry.Played is null)
            {
                // A rebind starts a fresh clock from the loaded record; a bound character keeps the running
                // accumulator so a second Ensure cannot reset played time.
                entry.Played = new PlayedClock(record.State.PlayedTicks, _scheduler.CurrentTick().Value);
            }

            OnBound?.Invoke(entry.CharacterId, entry.Raw.AccountId);
            return true;
        }
    }

    /// <summary>Releases the binding of a character that left the world.</summary>
    /// <param name="key">The entity key the session bound.</param>
    /// <returns><see langword="true"/> when a binding was released.</returns>
    /// <remarks>
    /// The entry is kept while it owns custody, has a pending pair, or still carries the projection the
    /// session drain must write; only then is it pruned. The drain save consumes the projection.
    /// </remarks>
    public bool UnbindCharacter(EntityKey key)
    {
        lock (Gate)
        {
            if (!ByKey.TryGetValue(key, out var entry) || !entry.Bound)
            {
                return false;
            }

            entry.Bound = false;
            PruneEntryLocked(entry);
            return true;
        }
    }

    /// <summary>Releases the binding of a character by its durable identity.</summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <returns><see langword="true"/> when a binding was released.</returns>
    public bool UnbindCharacter(Guid characterId)
    {
        lock (Gate)
        {
            if (!ByCharacter.TryGetValue(characterId, out var entry) || !entry.Bound)
            {
                return false;
            }

            entry.Bound = false;
            PruneEntryLocked(entry);
            return true;
        }
    }

    /// <summary>
    /// Marks a character that stays in the world without a session. It stays bound, so what happens to it is
    /// still saved.
    /// </summary>
    /// <param name="key">The entity key the session bound.</param>
    public void Linger(EntityKey key)
    {
        lock (Gate)
        {
            if (ByKey.TryGetValue(key, out var entry) && entry.Bound)
            {
                entry.Lingering = true;
            }
        }
    }

    /// <summary>Gives a lingering character back to a session, keeping its live state over the stored copy.</summary>
    /// <param name="key">The entity key of the lingering character.</param>
    /// <returns><see langword="true"/> when the character was still bound.</returns>
    public bool Return(EntityKey key)
    {
        lock (Gate)
        {
            if (!ByKey.TryGetValue(key, out var entry) || !entry.Bound)
            {
                return false;
            }

            entry.Lingering = false;
            entry.ProjectionConsumed = false;
            return true;
        }
    }

    /// <summary>Whether a character is in the world without a session.</summary>
    /// <param name="characterId">The durable character identity.</param>
    public bool IsLingering(Guid characterId)
    {
        lock (Gate)
        {
            return ByCharacter.TryGetValue(characterId, out var entry) && entry.Bound && entry.Lingering;
        }
    }

    /// <summary>
    /// Releases a lingering character whose time in the world is over, unless a session or an operation holds
    /// it. A login that loaded it must return to the live character, never to the copy it loaded.
    /// </summary>
    /// <param name="key">The entity key of the lingering character.</param>
    /// <param name="isClaimed">Whether a character is held; a claim is taken before the character is loaded.</param>
    /// <returns><see langword="true"/> when the character was released and may leave the world.</returns>
    public bool TryReleaseLingering(EntityKey key, Func<Guid, bool> isClaimed)
    {
        ArgumentNullException.ThrowIfNull(isClaimed);

        // Decided under the gate a claim reads through, so a claim sees either the character or its last save.
        lock (Gate)
        {
            if (ByKey.TryGetValue(key, out var entry) && isClaimed(entry.CharacterId))
            {
                return false;
            }

            Release(key);
            return true;
        }
    }

    /// <summary>Releases a character that leaves the world, writing the last state of one that lingered.</summary>
    /// <param name="key">The entity key the session bound.</param>
    public void Release(EntityKey key)
    {
        lock (Gate)
        {
            if (ByKey.TryGetValue(key, out var entry) && entry.Bound && entry.Lingering)
            {
                entry.Lingering = false;
                if (_scheduler.TryEnqueue(entry.Raw, CharacterSavePriority.Disconnect))
                {
                    entry.ProjectionConsumed = true;
                    entry.Played = null;
                }
            }
        }

        _ = UnbindCharacter(key);
    }

    /// <summary>Drops an entry that no longer has any reason to exist.</summary>
    internal void PruneEntryLocked(CharacterEntry entry)
    {
        if (entry.Bound || !entry.ProjectionConsumed || IsHeld(entry))
        {
            return;
        }

        if (ByKey.TryGetValue(entry.Key, out var byKey) && ReferenceEquals(byKey, entry))
        {
            ByKey.Remove(entry.Key);
        }

        if (ByCharacter.TryGetValue(entry.CharacterId, out var byCharacter) && ReferenceEquals(byCharacter, entry))
        {
            ByCharacter.Remove(entry.CharacterId);
        }

        OnPruned?.Invoke(entry.CharacterId, entry.Raw.AccountId);
    }

    /// <summary>Prunes the entry of one character when it has no reason to remain.</summary>
    internal void PruneByIdLocked(Guid characterId)
    {
        if (ByCharacter.TryGetValue(characterId, out var entry))
        {
            PruneEntryLocked(entry);
        }
    }

    /// <summary>Updates one entry's raw state and drain readiness after an accepted custody change.</summary>
    internal static void UpdateEntryRawLocked(CharacterEntry entry, CharacterRecord raw, long tick)
    {
        entry.Raw = raw;
        entry.RawTick = tick;
        entry.ProjectionConsumed = false;
    }

    /// <summary>Builds a new durable record from one entry's raw state and post-change components.</summary>
    internal CharacterRecord BuildInventoryRecordLocked(
        CharacterEntry entry,
        InventoryState inventory,
        EquipmentState? equipment,
        long tick
    ) => BuildInventoryRecord(entry.Raw, entry.Played, inventory, equipment, tick);

    /// <summary>Builds a new durable record from a supplied current raw state and post-change components.</summary>
    internal CharacterRecord BuildInventoryRecordLocked(
        CharacterEntry entry,
        CharacterRecord current,
        InventoryState inventory,
        EquipmentState? equipment,
        long tick
    ) => BuildInventoryRecord(current, entry.Played, inventory, equipment, tick);

    /// <summary>Builds a durable record from a baseline raw state and a played clock.</summary>
    private CharacterRecord BuildInventoryRecord(
        CharacterRecord current,
        PlayedClock? played,
        InventoryState inventory,
        EquipmentState? equipment,
        long tick
    )
    {
        return current.WithState(
            current.State with
            {
                Inventory = CharacterGoods.Bag(inventory),
                Equipment = equipment is { } worn ? CharacterGoods.Worn(worn) : current.State.Equipment,
                PlayedTicks = played is { } clock
                    ? clock.TotalTicks + Math.Max(0, tick - clock.SavedAtTick)
                    : current.State.PlayedTicks,
            },
            current.ContentRevision,
            _timeProvider.GetUtcNow(),
            current.LastSeenAt
        );
    }

    /// <summary>Builds a copy of a raw state with played time advanced to one tick.</summary>
    internal CharacterRecord AdvancePlayedRecordLocked(CharacterEntry entry, CharacterRecord current, long tick) =>
        AdvancePlayedRecord(current, entry.Played, tick);

    /// <summary>Builds a copy of a raw state with played time advanced to one tick.</summary>
    private CharacterRecord AdvancePlayedRecord(CharacterRecord current, PlayedClock? played, long tick)
    {
        var total = played is { } clock
            ? clock.TotalTicks + Math.Max(0, tick - clock.SavedAtTick)
            : current.State.PlayedTicks;
        if (total == current.State.PlayedTicks)
        {
            return current;
        }

        return current.WithState(
            current.State with
            {
                PlayedTicks = total,
            },
            current.ContentRevision,
            _timeProvider.GetUtcNow(),
            current.LastSeenAt
        );
    }

    /// <summary>Advances the played-time clock of a participant after its durable state was accepted.</summary>
    internal static void MarkPlayedLocked(CharacterEntry entry, long totalTicks, long tick)
    {
        if (entry.Bound || entry.Played is not null)
        {
            entry.Played = new PlayedClock(totalTicks, tick);
        }
    }
}
