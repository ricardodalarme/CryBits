using System.Globalization;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Persistence.Records;
using CryBits.Server.Metrics;
using CryBits.Simulation.Scheduling;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Saving.Ledgers;

/// <summary>
/// What lies on the ground and who dropped it: drops, pickups and the return of stacks that were lost with
/// their zone, so that no stop or failure loses or doubles one.
/// </summary>
/// <remarks>Guarded by the gate of <see cref="CharacterRoster"/>.</remarks>
public sealed class ItemLedger : IItemCustodyJournal, IZoneStagedLedger
{
    private readonly ICharacterPersistenceWorker _worker;

    private readonly TimeProvider _timeProvider;

    private readonly PersistenceMetrics? _metrics;

    private readonly ILogger _logger;

    private readonly SaveScheduler _scheduler;
    private readonly CharacterRoster _roster;
    private readonly JointSaves _jointSaves;

    /// <summary>Who dropped each player-dropped stack still on the ground, so its pickup is paired.</summary>
    private readonly Dictionary<EntityKey, DroppedStack> _droppedStacks = [];

    private readonly List<StagedCustody> _stagedCustody = [];

    private const ulong ItemCustodyChangeDomain = 0x6974656D2E706963UL;

    /// <summary>Owners named by a staged drop still waiting for their zone tick to commit.</summary>
    /// <remarks>Guarded by the roster gate; keeps a concurrent drain from pruning the owner entry.</remarks>
    private readonly HashSet<EntityKey> _pinnedDropOwners = [];

    private ZoneId _stagingZone = ZoneId.Empty;

    internal ItemLedger(
        ICharacterPersistenceWorker worker,
        SaveScheduler scheduler,
        CharacterRoster roster,
        JointSaves jointSaves,
        TimeProvider timeProvider,
        PersistenceMetrics? metrics,
        ILogger logger
    )
    {
        _worker = worker;
        _scheduler = scheduler;
        _roster = roster;
        _jointSaves = jointSaves;
        _timeProvider = timeProvider;
        _metrics = metrics;
        _logger = logger;
        roster.IsHeld = entry =>
            OwnsAnyStackLocked(entry.CharacterId)
            || _pinnedDropOwners.Contains(entry.Key)
            || jointSaves.HasPendingPairLocked(entry.CharacterId);
    }

    /// <inheritdoc />
    public bool TryRecordDrop(in ItemDropCustody drop)
    {
        if (
            _scheduler.IsSealed
            || drop.GroundItem.IsEmpty
            || drop.Owner.IsEmpty
            || drop.Item.IsEmpty
            || drop.Amount <= 0
            || (uint)drop.Slot >= InventorySlotState.Capacity
        )
        {
            return false;
        }

        lock (_roster.Gate)
        {
            if (!_roster.ByKey.ContainsKey(drop.Owner))
            {
                return false;
            }

            if (_droppedStacks.ContainsKey(drop.GroundItem) || HasStagedGroundLocked(drop.GroundItem))
            {
                return false;
            }

            if (!_stagingZone.IsEmpty)
            {
                if (!drop.Zone.Equals(_stagingZone))
                {
                    _logger.LogError(
                        "A drop in zone {DropZone} was offered while zone {StagingZone} had an open effect scope; the drop was refused.",
                        drop.Zone,
                        _stagingZone
                    );
                    return false;
                }

                _pinnedDropOwners.Add(drop.Owner);
                _stagedCustody.Add(StagedCustody.ForDrop(drop));
                return true;
            }

            return CommitDropLocked(in drop);
        }
    }

    /// <inheritdoc />
    public bool TryRecordPickup(in ItemPickupCustody pickup)
    {
        if (_scheduler.IsSealed || pickup.GroundItem.IsEmpty || pickup.Actor.IsEmpty)
        {
            return false;
        }

        lock (_scheduler.HandoverGate)
            lock (_roster.Gate)
            {
                if (!_roster.ByKey.TryGetValue(pickup.Actor, out var actor))
                {
                    return false;
                }

                CharacterEntry? pairOwner = null;
                if (_droppedStacks.TryGetValue(pickup.GroundItem, out var stack))
                {
                    if (!_roster.ByCharacter.TryGetValue(stack.OwnerCharacterId, out pairOwner))
                    {
                        _logger.LogError(
                            "The ground stack {GroundItem} owned by character {CharacterId} has no custody entry; the pickup was refused as an invariant violation.",
                            pickup.GroundItem,
                            stack.OwnerCharacterId
                        );
                        return false;
                    }
                }
                else if (TryGetStagedDropLocked(pickup.GroundItem, out var stagedDrop))
                {
                    if (!_roster.ByKey.TryGetValue(stagedDrop.Owner, out pairOwner))
                    {
                        _logger.LogError(
                            "The staged drop of ground item {GroundItem} owned by character {CharacterId} has no custody entry; the pickup was refused as an invariant violation.",
                            pickup.GroundItem,
                            stagedDrop.Owner
                        );
                        return false;
                    }
                }

                if (!_stagingZone.IsEmpty)
                {
                    if (!pickup.Zone.Equals(_stagingZone))
                    {
                        _logger.LogError(
                            "A pickup in zone {PickupZone} was offered while zone {StagingZone} had an open effect scope; the pickup was refused.",
                            pickup.Zone,
                            _stagingZone
                        );
                        return false;
                    }

                    AddStagedPickupPairLocked(pickup, actor, pairOwner);
                    _stagedCustody.Add(StagedCustody.ForPickup(pickup));
                    return true;
                }

                AddStagedPickupPairLocked(pickup, actor, pairOwner);
                return CommitPickupLocked(in pickup);
            }
    }

    /// <summary>Registers a staged pending pair for a pickup between two characters.</summary>
    private void AddStagedPickupPairLocked(in ItemPickupCustody pickup, CharacterEntry actor, CharacterEntry? owner)
    {
        if (owner is null || owner.CharacterId == actor.CharacterId)
        {
            return;
        }

        var changeId = JointSaves.ChangeId(ItemCustodyChangeDomain, pickup.GroundItem.Value, pickup.Tick.Value);
        _jointSaves.Stage(
            changeId,
            tradeId: null,
            owner.Key,
            actor.Key,
            owner.Raw.Id,
            actor.Raw.Id,
            _scheduler.CurrentTick().Value
        );
    }

    /// <summary>Finds the latest staged custody operation for one ground key and whether it is a drop.</summary>
    private bool TryGetStagedDropLocked(EntityKey groundItem, out ItemDropCustody drop)
    {
        for (var index = _stagedCustody.Count - 1; index >= 0; index--)
        {
            var staged = _stagedCustody[index];
            if (!staged.GroundItem.Equals(groundItem))
            {
                continue;
            }

            if (staged.Kind == CustodyKind.Drop)
            {
                drop = staged.Drop;
                return true;
            }

            break;
        }

        drop = default;
        return false;
    }

    /// <inheritdoc />
    public void DiscardGround(ZoneId zone, EntityKey groundItem)
    {
        if (groundItem.IsEmpty)
        {
            return;
        }

        lock (_roster.Gate)
        {
            if (!_droppedStacks.ContainsKey(groundItem) && !HasStagedDropLocked(groundItem))
            {
                return;
            }

            if (!_stagingZone.IsEmpty)
            {
                if (zone.Equals(_stagingZone))
                {
                    _stagedCustody.Add(StagedCustody.ForDiscard(zone, groundItem));
                }

                return;
            }

            ForgetDropLocked(groundItem);
        }
    }

    /// <summary>Records one drop: the raw state after it, and who the ground stack came from.</summary>
    private bool CommitDropLocked(in ItemDropCustody drop)
    {
        if (!_roster.ByKey.TryGetValue(drop.Owner, out var owner) || _droppedStacks.ContainsKey(drop.GroundItem))
        {
            return false;
        }

        var raw = _roster.BuildInventoryRecordLocked(
            owner,
            owner.Raw,
            drop.OwnerInventory,
            drop.OwnerEquipment,
            drop.Tick.Value
        );

        var pending = new PendingReturn(drop.Item.Value, drop.Amount, drop.MaxStack > 0 ? drop.MaxStack : int.MaxValue);
        owner.Raw = PendingReturns.Add(raw, pending);
        owner.RawTick = drop.Tick.Value;
        owner.ProjectionConsumed = false;

        _droppedStacks[drop.GroundItem] = new DroppedStack(
            drop.Zone,
            drop.Owner,
            owner.CharacterId,
            pending.Item,
            drop.Amount
        );
        return true;
    }

    /// <summary>Applies one pickup: self pickups update the owner, other pickers pair both sides.</summary>
    private bool CommitPickupLocked(in ItemPickupCustody pickup)
    {
        if (!_roster.ByKey.TryGetValue(pickup.Actor, out var actor))
        {
            return false;
        }

        if (!_droppedStacks.TryGetValue(pickup.GroundItem, out var stack))
        {
            // A loot stack or any other ground stack without a tracked drop has no second character:
            // update the picker's raw state and let its normal save carry it.
            CharacterRoster.UpdateEntryRawLocked(
                actor,
                _roster.BuildInventoryRecordLocked(
                    actor,
                    actor.Raw,
                    pickup.ActorInventory,
                    pickup.ActorEquipment,
                    pickup.Tick.Value
                ),
                pickup.Tick.Value
            );
            return true;
        }

        if (!_roster.ByCharacter.TryGetValue(stack.OwnerCharacterId, out var owner))
        {
            _logger.LogError(
                "The ground stack {GroundItem} owned by character {CharacterId} has no custody entry; the pickup was refused as an invariant violation.",
                pickup.GroundItem,
                stack.OwnerCharacterId
            );
            return false;
        }

        if (actor.CharacterId == owner.CharacterId)
        {
            var raw = _roster.BuildInventoryRecordLocked(
                actor,
                actor.Raw,
                pickup.ActorInventory,
                pickup.ActorEquipment,
                pickup.Tick.Value
            );
            CharacterRoster.UpdateEntryRawLocked(
                actor,
                PendingReturns.Remove(raw, stack.Item, stack.Amount),
                pickup.Tick.Value
            );
            _droppedStacks.Remove(pickup.GroundItem);
            _roster.PruneEntryLocked(actor);
            return true;
        }

        var ownerRaw =
            pickup.HasOwnerState && (pickup.Owner.Equals(stack.OwnerKey) || pickup.Owner.Equals(owner.Key))
                ? _roster.BuildInventoryRecordLocked(
                    owner,
                    owner.Raw,
                    pickup.OwnerInventory,
                    pickup.OwnerEquipment,
                    pickup.Tick.Value
                )
                : _roster.AdvancePlayedRecordLocked(owner, owner.Raw, pickup.Tick.Value);
        ownerRaw = PendingReturns.Remove(ownerRaw, stack.Item, stack.Amount);

        var actorRaw = _roster.BuildInventoryRecordLocked(
            actor,
            actor.Raw,
            pickup.ActorInventory,
            pickup.ActorEquipment,
            pickup.Tick.Value
        );

        var json = string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"schema":1,"item":"{{pickup.GroundItem}}","tick":{{pickup.Tick.Value}},"characters":["{{ownerRaw.Id}}","{{actorRaw.Id}}"]}"""
        );
        var changeId = JointSaves.ChangeId(ItemCustodyChangeDomain, pickup.GroundItem.Value, pickup.Tick.Value);

        if (
            _scheduler.IsSealed
            || !_worker.TryEnqueueJointSave(ownerRaw, actorRaw, "item.custody.pickup", json, changeId)
        )
        {
            _metrics?.Rejected();
            _jointSaves.RemoveStagedLocked(changeId);
            return false;
        }

        // Accepted: apply the state change only now, so a refusal leaves every entry and stack untouched.
        _scheduler.Queue.Discard(ownerRaw.Id);
        _scheduler.Queue.Discard(actorRaw.Id);
        CharacterRoster.UpdateEntryRawLocked(owner, ownerRaw, pickup.Tick.Value);
        CharacterRoster.UpdateEntryRawLocked(actor, actorRaw, pickup.Tick.Value);
        CharacterRoster.MarkPlayedLocked(owner, ownerRaw.State.PlayedTicks, pickup.Tick.Value);
        CharacterRoster.MarkPlayedLocked(actor, actorRaw.State.PlayedTicks, pickup.Tick.Value);
        _droppedStacks.Remove(pickup.GroundItem);

        _jointSaves.Enqueued(
            changeId,
            tradeId: null,
            owner.Key,
            actor.Key,
            ownerRaw.Id,
            actorRaw.Id,
            _scheduler.CurrentTick().Value
        );

        _roster.PruneEntryLocked(owner);
        _roster.PruneEntryLocked(actor);
        return true;
    }

    /// <summary>Determines whether a ground key is already pending in the staged custody list.</summary>
    private bool HasStagedGroundLocked(EntityKey groundItem)
    {
        for (var index = 0; index < _stagedCustody.Count; index++)
        {
            if (_stagedCustody[index].GroundItem.Equals(groundItem))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Determines whether a staged drop names a ground key.</summary>
    private bool HasStagedDropLocked(EntityKey groundItem)
    {
        for (var index = _stagedCustody.Count - 1; index >= 0; index--)
        {
            var staged = _stagedCustody[index];
            if (staged.GroundItem.Equals(groundItem))
            {
                return staged.Kind == CustodyKind.Drop;
            }
        }

        return false;
    }

    /// <summary>Stops tracking the ground stacks of a zone that is being torn down.</summary>
    /// <param name="zone">The zone being torn down.</param>
    /// <remarks>
    /// The stacks stay listed in their droppers' records, so <see cref="ReturnPending"/> gives them back the
    /// next time each dropper enters the world.
    /// </remarks>
    public void ForgetZoneGround(ZoneId zone)
    {
        if (zone.IsEmpty)
        {
            return;
        }

        lock (_roster.Gate)
        {
            foreach (
                var key in _droppedStacks
                    .Where(stack => stack.Value.Zone.Equals(zone))
                    .Select(stack => stack.Key)
                    .ToArray()
            )
            {
                ReleaseDropLocked(key);
            }
        }
    }

    /// <summary>Stops tracking every ground stack before a shutdown flush.</summary>
    /// <remarks>Each stack stays listed in its dropper's record, so clearing the zone worlds loses nothing.</remarks>
    public void ReturnAllGround()
    {
        lock (_roster.Gate)
        {
            foreach (var key in _droppedStacks.Keys.ToArray())
            {
                ReleaseDropLocked(key);
            }
        }
    }

    /// <summary>
    /// Puts the dropped stacks that are no longer on the ground back into the inventory of a character about
    /// to enter the world.
    /// </summary>
    /// <param name="spawn">The spawn request built from the loaded record.</param>
    /// <returns>
    /// The request to spawn and bind. A stack that does not fit stays pending for a later entry. Nothing is
    /// stored here: the returned record holds the item and no longer lists it, and is saved as one row.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="spawn"/> is <see langword="null"/>.</exception>
    public CharacterSpawnRequest ReturnPending(CharacterSpawnRequest spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        lock (_roster.Gate)
        {
            // A retained entry knows about pickups made after the record was loaded.
            _roster.ByCharacter.TryGetValue(spawn.CharacterId, out var entry);
            var listed = PendingReturns.Read(entry?.Raw ?? spawn.Record);
            var record = spawn.Record;
            var kept = new List<PendingReturn>(listed.Count);

            foreach (var pending in listed)
            {
                // What still lies on the ground is not the character's to take back.
                var onGround = _droppedStacks
                    .Values.Where(stack => stack.OwnerCharacterId == spawn.CharacterId && stack.Item == pending.Item)
                    .Sum(stack => (long)stack.Amount);
                var missing = (int)Math.Max(0, pending.Amount - onGround);
                record = WithReturnedStack(
                    record,
                    new ContentId<ItemDefinition>(pending.Item),
                    missing,
                    pending.MaxStack,
                    out var unfit
                );
                var stays = pending.Amount - (missing - unfit);
                if (stays > 0)
                {
                    kept.Add(pending with { Amount = stays });
                }
            }

            record = PendingReturns.With(record, kept);
            return spawn with { Record = record };
        }
    }

    /// <summary>Stops tracking one ground stack whose entry stays pending.</summary>
    private void ReleaseDropLocked(EntityKey groundItem)
    {
        if (_droppedStacks.Remove(groundItem, out var stack))
        {
            _roster.PruneByIdLocked(stack.OwnerCharacterId);
        }
    }

    /// <summary>Builds a record whose inventory holds as much of a returned dropped stack as fits.</summary>
    private CharacterRecord WithReturnedStack(
        CharacterRecord record,
        ContentId<ItemDefinition> item,
        int amount,
        int maxStack,
        out int unfit
    )
    {
        var slots = record.State.Inventory;
        var next = new List<InventorySlotState>(slots.Length + 1);
        next.AddRange(slots);
        var remaining = amount;
        var cap = maxStack > 0 ? maxStack : int.MaxValue;

        for (var index = 0; index < next.Count && remaining > 0; index++)
        {
            var slot = next[index];
            if (slot.IsEmpty || !slot.Item.Equals(item))
            {
                continue;
            }

            var room = Math.Max(0, cap - slot.Amount);
            var take = Math.Min(room, remaining);
            if (take > 0)
            {
                next[index] = slot with { Amount = slot.Amount + take };
                remaining -= take;
            }
        }

        var used = new bool[InventorySlotState.Capacity];
        foreach (var slot in next)
        {
            if (slot.Slot >= 0 && slot.Slot < used.Length)
            {
                used[slot.Slot] = true;
            }
        }

        for (var index = 0; index < used.Length && remaining > 0; index++)
        {
            if (used[index])
            {
                continue;
            }

            var take = Math.Min(remaining, cap);
            next.Add(new InventorySlotState(index, item, take));
            remaining -= take;
        }

        unfit = remaining;
        if (remaining == amount)
        {
            return record;
        }

        var state = record.State with { Inventory = [.. next] };
        return record.WithState(state, record.ContentRevision, _timeProvider.GetUtcNow(), record.LastSeenAt);
    }

    /// <summary>Forgets a ground stack that expired or was destroyed without a pickup.</summary>
    private void ForgetDropLocked(EntityKey groundItem)
    {
        if (
            !_droppedStacks.Remove(groundItem, out var stack)
            || !_roster.ByCharacter.TryGetValue(stack.OwnerCharacterId, out var owner)
        )
        {
            return;
        }

        owner.Raw = PendingReturns.Remove(owner.Raw, stack.Item, stack.Amount);
        _scheduler.Queue.Discard(owner.CharacterId);
        if (_scheduler.TryEnqueue(owner.Raw, CharacterSavePriority.Disconnect))
        {
            // The queued save carries the change. An owner who already left has nothing else to wait for,
            // so the entry is not held in memory until that character comes back.
            owner.ProjectionConsumed &= !owner.Bound;
        }
        else
        {
            owner.ProjectionConsumed = false;
            _logger.LogError(
                "The expired drop of character {CharacterId} could not be queued for saving; it may be returned to them.",
                owner.CharacterId
            );
        }

        _roster.PruneEntryLocked(owner);
    }

    /// <summary>Determines whether a stack this character dropped is still on the ground.</summary>
    internal bool OwnsAnyStackLocked(Guid characterId) =>
        _droppedStacks.Values.Any(stack => stack.OwnerCharacterId == characterId);

    bool IZoneStagedLedger.HasStaged => _stagedCustody.Count > 0;

    void IZoneStagedLedger.BeginZone(ZoneId zone)
    {
        lock (_roster.Gate)
        {
            _stagedCustody.Clear();
            _pinnedDropOwners.Clear();
        }

        _stagingZone = zone;
    }

    void IZoneStagedLedger.CloseZone() => _stagingZone = ZoneId.Empty;

    void IZoneStagedLedger.DiscardStaged()
    {
        _stagedCustody.Clear();
        lock (_roster.Gate)
        {
            _pinnedDropOwners.Clear();
        }

        _stagingZone = ZoneId.Empty;
    }

    void IZoneStagedLedger.AddStagedKeys(HashSet<EntityKey> saved)
    {
        foreach (var staged in _stagedCustody)
        {
            if (staged.Kind == CustodyKind.Drop)
            {
                saved.Add(staged.Drop.Owner);
            }
            else if (staged.Kind == CustodyKind.Pickup)
            {
                saved.Add(staged.Pickup.Actor);
                if (staged.Pickup.HasOwnerState)
                {
                    saved.Add(staged.Pickup.Owner);
                }
            }
        }
    }

    /// <summary>Checks that every staged drop and pickup can commit.</summary>
    /// <returns>How many of them write two characters.</returns>
    int IZoneStagedLedger.PrepareStaged(ZoneId zone)
    {
        lock (_roster.Gate)
        {
            // Ground key to the character who dropped it, as it will stand after each staged effect.
            var droppers = _droppedStacks.ToDictionary(stack => stack.Key, stack => stack.Value.OwnerCharacterId);
            var pairPickups = 0;

            foreach (var staged in _stagedCustody)
            {
                if (staged.Kind == CustodyKind.Drop)
                {
                    var drop = staged.Drop;
                    if (!_roster.ByKey.TryGetValue(drop.Owner, out var owner))
                    {
                        throw CommitRefusal(
                            $"The staged drop of ground item {drop.GroundItem} in zone {zone} names an owner without a durable binding and cannot be committed."
                        );
                    }

                    if (!droppers.TryAdd(drop.GroundItem, owner.CharacterId))
                    {
                        throw CommitRefusal(
                            $"The staged drop of ground item {drop.GroundItem} in zone {zone} is already on the ground and cannot be committed."
                        );
                    }
                }
                else if (staged.Kind == CustodyKind.Pickup)
                {
                    if (!_roster.ByKey.TryGetValue(staged.Pickup.Actor, out var actor))
                    {
                        throw CommitRefusal(
                            $"The staged pickup of ground item {staged.GroundItem} in zone {zone} names a picker without a durable binding and cannot be committed."
                        );
                    }

                    if (!droppers.Remove(staged.GroundItem, out var dropper) || dropper == actor.CharacterId)
                    {
                        continue;
                    }

                    if (!_roster.ByCharacter.ContainsKey(dropper))
                    {
                        throw CommitRefusal(
                            $"The staged pickup of ground item {staged.GroundItem} in zone {zone} names an owner without a custody entry and cannot be committed."
                        );
                    }

                    pairPickups++;
                }
                else
                {
                    droppers.Remove(staged.GroundItem);
                }
            }

            return pairPickups;
        }
    }

    void IZoneStagedLedger.CommitStaged(ZoneId zone)
    {
        // Ground items move before trades in the global-domain phase, so their custody effects commit
        // first; a refusal still aborts before any trade or snapshot is handed to the worker.
        for (var index = 0; index < _stagedCustody.Count; index++)
        {
            var staged = _stagedCustody[index];
            bool committed;
            lock (_scheduler.HandoverGate)
                lock (_roster.Gate)
                {
                    if (staged.Kind == CustodyKind.Drop)
                    {
                        var drop = staged.Drop;
                        committed = CommitDropLocked(in drop);
                    }
                    else if (staged.Kind == CustodyKind.Pickup)
                    {
                        var pickup = staged.Pickup;
                        committed = CommitPickupLocked(in pickup);
                    }
                    else
                    {
                        ForgetDropLocked(staged.GroundItem);
                        committed = true;
                    }
                }

            if (!committed)
            {
                _logger.LogError(
                    "A staged item custody effect for ground item {GroundItem} in zone {ZoneId} was refused when its zone committed; the tick is aborted.",
                    staged.GroundItem,
                    zone
                );
                throw CommitRefusal(
                    $"The staged item custody effect for ground item {staged.GroundItem} of zone {zone} was refused when its zone committed; the zone tick must not commit."
                );
            }
        }
    }

    /// <summary>Creates a commit refusal tagged with the owning boundary for the pipeline's fault report.</summary>
    internal static InvalidOperationException CommitRefusal(string message)
    {
        var exception = new InvalidOperationException(message);
        exception.Data[SystemGraph.FaultedSystemKey] = "PersistenceCommit";
        return exception;
    }

    /// <summary>Where a player-dropped stack lies and who dropped it.</summary>
    private readonly record struct DroppedStack(
        ZoneId Zone,
        EntityKey OwnerKey,
        Guid OwnerCharacterId,
        Guid Item,
        int Amount
    );

    /// <summary>The staged item custody operation kind.</summary>
    private enum CustodyKind
    {
        /// <summary>A drop that creates custody of the stack.</summary>
        Drop = 0,

        /// <summary>A pickup that moves custody to the picker.</summary>
        Pickup = 1,

        /// <summary>A ground removal that releases custody.</summary>
        Discard = 2,
    }

    /// <summary>One item custody effect waiting for its zone tick to commit.</summary>
    private readonly record struct StagedCustody(
        CustodyKind Kind,
        ItemDropCustody Drop,
        ItemPickupCustody Pickup,
        ZoneId Zone,
        EntityKey GroundItem
    )
    {
        /// <summary>Stages one drop.</summary>
        public static StagedCustody ForDrop(in ItemDropCustody drop) =>
            new(CustodyKind.Drop, drop, default, drop.Zone, drop.GroundItem);

        /// <summary>Stages one pickup.</summary>
        public static StagedCustody ForPickup(in ItemPickupCustody pickup) =>
            new(CustodyKind.Pickup, default, pickup, pickup.Zone, pickup.GroundItem);

        /// <summary>Stages one ground removal.</summary>
        public static StagedCustody ForDiscard(ZoneId zone, EntityKey groundItem) =>
            new(CustodyKind.Discard, default, default, zone, groundItem);
    }
}
