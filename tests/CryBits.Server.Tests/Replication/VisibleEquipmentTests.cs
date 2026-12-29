using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Server.Replication.Snapshots;

namespace CryBits.Server.Tests.Replication;

/// <summary>Other players learn only about the equipment that changes how someone looks.</summary>
public sealed class VisibleEquipmentTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Only_the_owner_is_sent_items_without_an_appearance(bool isOwner)
    {
        var basic = ReplicationTestKit.NewContent();
        var plain = basic.Definitions.Items.Get(ReplicationTestKit.ItemId);
        var shown = plain with
        {
            Id = new ContentId<ItemDefinition>(Guid.CreateVersion7()),
            Appearance = new ItemAppearance(),
        };
        var content = new ContentSnapshot(
            basic.Revision,
            basic.SchemaVersion,
            new DefinitionSet(
                basic.Definitions.Classes,
                new DefinitionCatalog<ItemDefinition>([plain, shown]),
                basic.Definitions.Npcs,
                basic.Definitions.Shops,
                basic.Definitions.Tilesets
            ),
            basic.Maps,
            basic.Assets,
            basic.Rules,
            basic.Localization
        );
        var zone = ReplicationTestKit.NewZone(content);
        var player = ReplicationTestKit.NewPlayer(zone, 1, 1);
        var worn = EquipmentState
            .Empty.With(EquipmentSlot.Weapon, new ItemStack(shown.Id, 1))
            .With(EquipmentSlot.Accessory, new ItemStack(plain.Id, 1));
        using (var equipment = zone.World.Write<EquipmentState>(player))
        {
            equipment.Value = worn;
        }

        var changed = default(BitSet256);
        changed.Set(RpgShared.Model.Components.NumberOf<EquipmentState>());
        var result = ReplicationTestKit.Projection().ProjectUpdate(zone, player, EntityKind.Player, changed, isOwner);

        var writer = new SnapshotComponentSetWriter();
        if (isOwner)
        {
            // The owner also gets new progression, so look for the equipment entry inside the set.
            writer.Write(worn);
        }
        else
        {
            writer.Write(worn.With(EquipmentSlot.Accessory, default));
        }

        Assert.True(result.Components.Span.IndexOf(writer.ToMemory().Span) >= 0);
    }
}
