using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Tests.Systems.Core;
using CryBits.Gameplay.Server.Tests.Systems.GroundItems;
using CryBits.Gameplay.Server.Tests.Systems.Inventory;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Domain;

/// <summary>Verifies that staff characters with the restriction flag cannot trade or drop items.</summary>
public sealed class StaffCharacterRulesTests
{
    [Fact]
    public void A_staff_character_cannot_invite_a_trade()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var staff = zone.AddPlayer(1, DomainTestKit.Inventory((InventoryTestKit.Gold, 10)));
        var player = zone.AddPlayer(2, DomainTestKit.Inventory((InventoryTestKit.Sword, 1)));
        using (var write = zone.World.Write<PlayerProfile>(staff))
        {
            write.Value = write.Value with { StaffFlags = StaffCharacterFlags.CannotTradeOrDrop };
        }

        zone.AddCommand(new PlayerCommand<InviteToTrade>(staff, 1, new InviteToTrade(player)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        var rejection = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(CommandRejectionReason.Custom, rejection.Reason);
        Assert.Equal("ui.refusal.staff_no_trade", rejection.Text.ToString());
        Assert.False(zone.Trade.TryGetSession(zone.World.Entities.Key(staff), out _));
    }

    [Fact]
    public void A_staff_character_cannot_drop_an_item()
    {
        var zone = new GroundZone(GroundItemTestKit.NewContent());
        var staff = zone.AddPlayer(
            1,
            new TilePosition(2, 2),
            GroundItemTestKit.Inventory((GroundItemTestKit.Rock, 3)));
        using (var write = zone.World.Write<PlayerProfile>(staff))
        {
            write.Value = write.Value with { StaffFlags = StaffCharacterFlags.CannotTradeOrDrop };
        }

        zone.AddCommand(new PlayerCommand<DropItem>(staff, 1, new DropItem(0, 2)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        var rejection = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(CommandRejectionReason.Custom, rejection.Reason);
        Assert.Equal("ui.refusal.staff_no_drop", rejection.Text.ToString());
        Assert.Equal(3, zone.World.Read<InventoryState>(staff).GetSlot(0).Amount);
        var ground = 0;
        foreach (var _ in zone.World.Query<GroundItem>())
        {
            ground++;
        }

        Assert.Equal(0, ground);
    }
}
