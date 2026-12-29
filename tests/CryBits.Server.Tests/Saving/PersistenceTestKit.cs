using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Persistence.Records;

namespace CryBits.Server.Tests.Saving;

internal static class PersistenceTestKit
{
    public static readonly EntityKey Key = new(Guid.Parse("55555555-5555-5555-5555-555555555555"));
    public static readonly ContentRevision Revision = new(Guid.Parse("66666666-6666-6666-6666-666666666666"));

    public static CharacterRecord Record() => TestData.Character();

    public static CharacterSave Snapshot(
        EntityKey? key = null,
        int hp = 90,
        int level = 8,
        long experience = 4321,
        int inventorySlot = 3,
        ContentId<ClassDefinition>? classId = null,
        long tick = 12,
        InventoryState? inventoryOverride = null,
        ImmutableArray<Contracts.Modules.ModuleSaveSection> sections = default,
        ImmutableArray<EquipmentSaveSlot> customEquipment = default,
        WorldPosition? at = null
    )
    {
        var record = Record();
        var inventory = inventoryOverride
            ?? InventoryState.Empty.WithSlot(
                inventorySlot,
                new ItemStack(new ContentId<ItemDefinition>(Guid.Parse("77777777-7777-7777-7777-777777777777")), 2)
            );

        var equipment = EquipmentState.Empty.With(
            EquipmentSlot.Weapon,
            new ItemStack(new ContentId<ItemDefinition>(Guid.Parse("88888888-8888-8888-8888-888888888888")), 1)
        );

        var custom = sections.IsDefault ? [] : sections;
        var vitals = new VitalPools(hp, 10, 100, 30);
        var progression = new ProgressionState(experience, level, 2, 1, 2, 3, 4, 5);
        return new CharacterSave(
            key ?? Key,
            new EntityHandle(1, 1),
            record.State.Zone,
            new Tick(tick),
            Revision,
            new Position(record.State.Map, at ?? new WorldPosition((7 * 1024) + 700, (9 * 1024) + 900), Direction.Left),
            new PlayerProfile(FixedString64.From(record.State.DisplayName), classId ?? record.State.ClassId, 0),
            level,
            inventory,
            equipment,
            [
                Captured(TestSections.VitalsSection(vitals)),
                Captured(TestSections.ProgressionSection(progression)),
                .. custom,
            ],
            customEquipment
        );
    }

    private static Contracts.Modules.ModuleSaveSection Captured(StoredModuleSection section) =>
        new(section.Name, section.Version, section.Data);

    public static CharacterRecord WithRecordState(CharacterRecord record, CharacterState state) =>
        record.WithState(state, record.ContentRevision, record.UpdatedAt, record.LastSeenAt);

    public static ImmutableArray<InventorySlotState> NoInventory() => [];
}
