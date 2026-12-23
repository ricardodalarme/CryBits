using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Equipment;
using CryBits.Simulation.Tests.Domain;
using CryBits.Simulation.Tests.Systems.Core;
using CryBits.Simulation.Tests.Systems.Inventory;
using Xunit;
using CombatComponent = CryBits.Contracts.Components.Combat;

namespace CryBits.Simulation.Tests.Systems.Fighting;

/// <summary>Covers where and when players may hurt each other.</summary>
public sealed class FightRulesTests
{
    private static readonly GameRules Fighting = GameRules.Default with
    {
        FairPlay = new FairPlayRules { PlayersCanFight = true, ProtectionSeconds = 0 },
    };

    private static CommandRejectionReason? Attack(
        GameRules rules,
        ImmutableArray<MapArea> areas = default,
        Action<CoreZone, EntityHandle, EntityHandle>? arrange = null)
    {
        var content = CoreSystemTestKit.NewContent(rules, areas: areas);
        var zone = CoreSystemTestKit.NewZone(content);
        var alice = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        var bruna = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(2, 3));
        arrange?.Invoke(zone, alice, bruna);
        zone.AddCommand(new AttackCommand(alice, 1, bruna));

        zone.RunPhase(SystemPhase.Simulation, 1000);

        var refused = zone.Events<CommandRejectedEvent>().ToArray();
        Assert.Equal(refused.Length == 0 ? 1 : 0, zone.Events<DamageDealtEvent>().Length);
        return refused.Length == 0 ? null : refused[0].Reason;
    }

    [Fact]
    public void A_game_that_chooses_nothing_refuses_player_combat() =>
        Assert.Equal(CommandRejectionReason.SafeArea, Attack(GameRules.Default));

    [Fact]
    public void A_game_that_allows_it_lets_players_fight() => Assert.Null(Attack(Fighting));

    [Fact]
    public void Nobody_is_hit_inside_a_safe_area()
    {
        var area = new MapArea(1, MapAreaKind.Safe, new WorldRect(0, 0, 4 * WorldUnits.PerTile, 4 * WorldUnits.PerTile));
        Assert.Equal(CommandRejectionReason.SafeArea, Attack(Fighting, [area]));
    }

    [Fact]
    public void Someone_who_attacked_a_player_cannot_hide_in_a_safe_area()
    {
        var area = new MapArea(1, MapAreaKind.Safe, new WorldRect(0, 0, 4 * WorldUnits.PerTile, 4 * WorldUnits.PerTile));
        Assert.Null(Attack(Fighting, [area], (zone, _, bruna) =>
        {
            using var write = zone.World.Write<CombatComponent>(bruna);
            write.Value = write.Value with { AggressionTick = 990 };
        }));
    }

    [Fact]
    public void A_protected_player_is_not_hit() =>
        Assert.Equal(CommandRejectionReason.TargetProtected, Attack(Fighting, arrange: (zone, _, bruna) =>
        {
            using var write = zone.World.Write<CombatComponent>(bruna);
            write.Value = write.Value with { ProtectedUntilTick = 1001 };
        }));

    [Fact]
    public void Players_under_the_protected_level_are_not_hit() =>
        Assert.Equal(
            CommandRejectionReason.TargetProtected,
            Attack(Fighting with { FairPlay = Fighting.FairPlay with { ProtectedBelowLevel = 50 } }));

    [Fact]
    public void A_hit_puts_both_sides_in_combat_and_marks_the_attacker()
    {
        CoreZone? world = null;
        EntityHandle alice = default, bruna = default;
        Attack(Fighting, arrange: (zone, a, b) => (world, alice, bruna) = (zone, a, b));

        var attacker = world!.World.Read<CombatComponent>(alice);
        var victim = world.World.Read<CombatComponent>(bruna);
        Assert.Equal((1000L, 1000L), (attacker.FightTick, attacker.AggressionTick));
        Assert.Equal((1000L, 0L), (victim.FightTick, victim.AggressionTick));
    }

    [Fact]
    public void Equip_and_unequip_are_refused_while_in_combat()
    {
        var content = InventoryTestKit.NewContent();
        var zone = new InventoryZone(content, reservations: null);
        var player = zone.AddPlayer(
            1,
            new TilePosition(2, 2),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 1)));

        using (var write = zone.World.Write<CombatComponent>(player))
        {
            write.Value = write.Value with { FightTick = 100 };
        }

        // Still within CombatSeconds (10s = 300 ticks at 30 Hz).
        zone.AddCommand(new EquipCommand(player, 1, 0));
        zone.RunPhase(SystemPhase.Simulation, 200);
        var refused = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(CommandRejectionReason.InCombat, refused.Reason);
        Assert.True(zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon).IsEmpty);

        // Once 300 ticks have elapsed since FightTick (tick 400), equip succeeds.
        zone.AddCommand(new EquipCommand(player, 2, 0));
        zone.RunPhase(SystemPhase.Simulation, 400);
        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(InventoryTestKit.Sword, zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon).Item);
    }

    [Fact]
    public void Trade_invite_is_refused_while_either_player_is_in_combat()
    {
        var zone = new DomainZone(InventoryTestKit.NewContent());
        var alice = zone.AddPlayer(1);
        var bruna = zone.AddPlayer(2);

        using (var write = zone.World.Write<CombatComponent>(alice))
        {
            write.Value = write.Value with { FightTick = 50 };
        }

        zone.AddCommand(new TradeInviteCommand(alice, 1, bruna));
        zone.RunPhase(SystemPhase.GlobalDomain, 100);

        var refused = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(CommandRejectionReason.InCombat, refused.Reason);
    }
}
