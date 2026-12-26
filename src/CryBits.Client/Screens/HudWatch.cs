using System.Collections.Immutable;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Client.Combat;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client.Screens;

// Says whether a new snapshot changed anything the screen shows, so it is only redrawn then.
internal sealed class HudWatch(ScreenContext context, PlayerTarget target)
{
    private readonly PlayerTarget _target = target;
    private long _snapshots;
    private bool _captured;
    private HudStamp _last;

    public bool Changed(long snapshots, bool nearby)
    {
        if (snapshots == _snapshots)
        {
            return false;
        }

        _snapshots = snapshots;
        HudStamp stamp = Capture(nearby);
        if (_captured && stamp.Equals(_last))
        {
            return false;
        }

        _captured = true;
        _last = stamp;
        return true;
    }

    private HudStamp Capture(bool nearby)
    {
        ReplicaEntity? self = context.Self;
        ReplicaEntity? target = _target.Entity;
        int nearbyHash = 0;
        if (nearby)
        {
            foreach (ReplicaEntity entity in context.World.Entities)
            {
                if (entity.Kind == CryBits.Contracts.Common.EntityKind.Player && entity.Key != context.Player.Key)
                {
                    nearbyHash = HashCode.Combine(nearbyHash, entity.Key, entity.Profile, entity.Vitals);
                }
            }
        }

        return new HudStamp(
            context.World.CurrentMap,
            self is not null,
            self?.Vitals ?? default,
            self?.CustomVitals,
            self?.Progression,
            self?.Inventory,
            self?.Equipment,
            self?.Hotbar,
            self?.Profile,
            self?.QuestLog,
            self?.ActiveStatuses,
            target?.Key ?? EntityKey.Empty,
            target?.Vitals ?? default,
            target?.Progression,
            target?.Profile,
            target?.ActiveStatuses,
            (self is not null && !self.ActiveStatuses.IsEmpty) || (target is not null && !target.ActiveStatuses.IsEmpty)
                ? (long)(context.World.LastServerTick / 20)
                : 0L,
            nearbyHash);
    }

    private readonly record struct HudStamp(
        MapId Map,
        bool HasPlayer,
        VitalPools PlayerVitals,
        CustomVitals? PlayerCustomVitals,
        ProgressionView? PlayerProgression,
        InventoryView? PlayerInventory,
        InventoryView? PlayerEquipment,
        ImmutableArray<HotbarSlot>? PlayerHotbar,
        ProfileView? PlayerProfile,
        ImmutableArray<QuestEntry>? PlayerQuestLog,
        ImmutableArray<StatusInstance>? PlayerStatuses,
        EntityKey TargetKey,
        VitalPools TargetVitals,
        ProgressionView? TargetProgression,
        ProfileView? TargetProfile,
        ImmutableArray<StatusInstance>? TargetStatuses,
        long StatusSecondBucket,
        int NearbyHash);
}
