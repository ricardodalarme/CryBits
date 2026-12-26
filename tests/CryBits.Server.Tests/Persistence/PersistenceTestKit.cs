using CryBits.Contracts.Characters;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Hotbar;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Quests;
using CryBits.Simulation.Party;
using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using SimulationSnapshot = CryBits.Simulation.Snapshots.CharacterSnapshot;
using VitalPools = CryBits.Contracts.Vitals.VitalPools;

namespace CryBits.Server.Tests.Durability;

internal static class PersistenceTestKit
{
    public static readonly EntityKey Key = new(Guid.Parse("55555555-5555-5555-5555-555555555555"));
    public static readonly ContentRevision Revision = new(Guid.Parse("66666666-6666-6666-6666-666666666666"));

    public static CharacterRecord Record() => TestData.Character();

    public static SimulationSnapshot Snapshot(
        EntityKey? key = null,
        int hp = 90,
        int level = 8,
        long experience = 4321,
        int inventorySlot = 3,
        ContentId<ClassDefinition>? classId = null,
        QuestLog? quests = null,
        long tick = 12,
        InventoryState? inventoryOverride = null,
        ImmutableArray<CryBits.Contracts.Modules.ModuleSaveSection> sections = default,
        ImmutableArray<CryBits.Contracts.Modules.EquipmentSaveSlot> customEquipment = default,
        WorldPosition? at = null)
    {
        var record = Record();
        var inventory = inventoryOverride ?? InventoryState.Empty.WithSlot(
            inventorySlot,
            new ItemStack(new ContentId<ItemDefinition>(Guid.Parse("77777777-7777-7777-7777-777777777777")), 2));

        var equipment = EquipmentState.Empty.With(
            EquipmentSlot.Weapon,
            new ItemStack(new ContentId<ItemDefinition>(Guid.Parse("88888888-8888-8888-8888-888888888888")), 1));

        var hotbar = HotbarState.Empty.With(
            1,
            new HotbarSlot(new ContentId<ItemDefinition>(Guid.Parse("99999999-9999-9999-9999-999999999999")), SlotType.Inventory));

        return new SimulationSnapshot(
            key ?? Key,
            new EntityHandle(1, 1),
            record.State.Zone,
            new Tick(tick),
            Revision,
            ContentSchemaVersion.Current,
            SimulationSnapshot.CurrentSchemaVersion,
            new Position(record.State.Map, at ?? new WorldPosition((7 * 1024) + 700, (9 * 1024) + 900), Direction.Left),
            new PlayerProfile(FixedString64.From(record.State.DisplayName), classId ?? record.State.ClassId, 0),
            new Appearance(AssetId.Empty, 0, 0, 0, 0),
            new VitalPools(hp, 10, 100, 30),
            new ProgressionState(experience, level, 2, 1, 2, 3, 4, 5),
            inventory,
            equipment,
            hotbar,
            quests ?? default,
            PartyId.Empty,
            hasPendingTransfer: false,
            transfer: default,
            sections,
            customEquipment: customEquipment);
    }

    public static CharacterRecord WithRecordState(CharacterRecord record, CharacterState state) =>
        record.WithState(state, record.ContentRevision, record.UpdatedAt, record.LastSeenAt);

    public static ImmutableArray<InventorySlotState> NoInventory() => [];
}
