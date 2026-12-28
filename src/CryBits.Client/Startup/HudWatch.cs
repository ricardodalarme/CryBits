using System.Collections.Immutable;
using CryBits.Client.Combat;
using CryBits.Client.Screens;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Rendering.Views;

namespace CryBits.Client.Startup;

// Says whether a new snapshot changed anything the screen shows, so it is only redrawn then.
internal sealed class HudWatch(ScreenContext context)
{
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
        var stamp = Capture(nearby);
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
        var self = context.Self;
        var target = context.State<PlayerTarget>().Entity;
        var nearbyHash = 0;
        if (nearby)
        {
            foreach (var entity in context.World.Entities)
            {
                if (entity.Kind == EntityKind.Player && entity.Key != context.Player.Key)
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
                ? (long)(context.World.LastServerTick / (ulong)context.Session.Link.TickRate)
                : 0L,
            nearbyHash
        );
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
        int NearbyHash
    );
}
