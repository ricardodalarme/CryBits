using System.Collections.Immutable;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Combat;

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
        Action<CoreZone, EntityHandle, EntityHandle>? arrange = null,
        MapFightRule fightRule = MapFightRule.Game
    )
    {
        var content = CoreSystemTestKit.NewContent(rules, areas: areas, fightRule: fightRule);
        var zone = CoreSystemTestKit.NewZone(content);
        var alice = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        var bruna = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(2, 3));
        arrange?.Invoke(zone, alice, bruna);
        zone.AddCommand(new PlayerCommand<Attack>(alice, 1, new Attack(bruna)));

        zone.RunPhase(SystemPhase.Simulation, 1000);

        var refused = zone.Events<CommandRejectedEvent>().ToArray();
        if (zone.Events<DamageDealtEvent>().Length == 0 && zone.Events<SwungEvent>().Length > 0)
        {
            // A sheltered player is swung past, not refused.
            Assert.Empty(refused);
            Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
            Assert.Equal(0L, zone.World.Read<AttackState>(alice).FightUntilTick);
            return CommandRejectionReason.SafeArea;
        }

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
        var area = new MapArea(
            1,
            MapAreaKind.Safe,
            new WorldRect(0, 0, 4 * WorldUnits.PerTile, 4 * WorldUnits.PerTile)
        );
        Assert.Equal(CommandRejectionReason.SafeArea, Attack(Fighting, [area]));
    }

    [Fact]
    public void Someone_who_attacked_a_player_cannot_hide_in_a_safe_area()
    {
        var area = new MapArea(
            1,
            MapAreaKind.Safe,
            new WorldRect(0, 0, 4 * WorldUnits.PerTile, 4 * WorldUnits.PerTile)
        );
        Assert.Null(Attack(Fighting, [area], (zone, _, bruna) =>
            {
                using var write = zone.World.Write<AttackState>(bruna);
                write.Value = write.Value with { AggressionTick = 990 };
            }));
    }

    [Fact]
    public void A_protected_player_is_not_hit() =>
        Assert.Equal(CommandRejectionReason.TargetProtected, Attack(Fighting, arrange: (zone, _, bruna) =>
            {
                using var write = zone.World.Write<AttackState>(bruna);
                write.Value = write.Value with { ProtectedUntilTick = 1001 };
            }));

    [Fact]
    public void Players_under_the_protected_level_are_not_hit() =>
        Assert.Equal(
            CommandRejectionReason.TargetProtected,
            Attack(Fighting with { FairPlay = Fighting.FairPlay with { ProtectedBelowLevel = 50 } })
        );

    [Fact]
    public void A_hit_puts_both_sides_in_combat_and_marks_the_attacker()
    {
        CoreZone? world = null;
        EntityHandle alice = default,
            bruna = default;
        Attack(Fighting, arrange: (zone, a, b) => (world, alice, bruna) = (zone, a, b));

        var attacker = world!.World.Read<AttackState>(alice);
        var victim = world.World.Read<AttackState>(bruna);
        Assert.Equal((1300L, 1000L), (attacker.FightUntilTick, attacker.AggressionTick));
        Assert.Equal((1300L, 0L), (victim.FightUntilTick, victim.AggressionTick));
    }

    [Theory]
    [InlineData(false, MapFightRule.Game, false)]
    [InlineData(true, MapFightRule.Game, true)]
    [InlineData(false, MapFightRule.Safe, false)]
    [InlineData(true, MapFightRule.Safe, false)]
    [InlineData(false, MapFightRule.Free, true)]
    [InlineData(true, MapFightRule.Free, true)]
    public void Each_map_rule_decides_whether_players_fight(bool gameAllows, MapFightRule rule, bool hits) =>
        Assert.Equal(
            hits ? null : CommandRejectionReason.SafeArea,
            Attack(
                Fighting with
                {
                    FairPlay = Fighting.FairPlay with { PlayersCanFight = gameAllows },
                },
                fightRule: rule
            )
        );

    [Fact]
    public void Someone_who_attacked_a_player_can_be_hit_back_on_a_safe_map() =>
        Assert.Null(
            Attack(Fighting, fightRule: MapFightRule.Safe, arrange: (zone, _, bruna) => Aggressor(zone, bruna))
        );

    [Fact]
    public void Hitting_from_safety_marks_the_hitter_so_it_can_be_answered()
    {
        // Rows up to the second are safe, so Alice stands inside and Bruna outside.
        var area = new MapArea(
            1,
            MapAreaKind.Safe,
            new WorldRect(0, 0, 4 * WorldUnits.PerTile, 3 * WorldUnits.PerTile)
        );
        CoreZone? world = null;
        EntityHandle alice = default;
        Assert.Null(Attack(Fighting, [area], (zone, a, bruna) =>
            {
                (world, alice) = (zone, a);
                Aggressor(zone, bruna);
            }));

        Assert.Equal(1000L, world!.World.Read<AttackState>(alice).AggressionTick);
    }

    [Fact]
    public void Arrival_protection_does_not_cover_someone_who_just_attacked() =>
        Assert.Null(Attack(Fighting, arrange: (zone, _, bruna) =>
            {
                Aggressor(zone, bruna);
                using var write = zone.World.Write<AttackState>(bruna);
                write.Value = write.Value with { ProtectedUntilTick = 2000 };
            }));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Shopping_does_not_protect_a_player_who_is_fighting(bool attackedSomeone) =>
        Assert.Null(Attack(Fighting, arrange: (zone, _, bruna) =>
            {
                zone.World.Add(bruna, new ShopSession(new(Guid.Parse("00000000-0000-0000-0000-000000000009")), true));
                using var write = zone.World.Write<AttackState>(bruna);
                write.Value = attackedSomeone
                    ? write.Value with
                    {
                        AggressionTick = 990,
                    }
                    : write.Value with
                    {
                        FightUntilTick = 1100,
                    };
            }));

    private static void Aggressor(CoreZone zone, EntityHandle player)
    {
        using var write = zone.World.Write<AttackState>(player);
        write.Value = write.Value with { AggressionTick = 990 };
    }

    [Fact]
    public void A_large_level_gap_protects_both_players() =>
        Assert.Equal(
            CommandRejectionReason.TargetProtected,
            Attack(
                Fighting with
                {
                    FairPlay = Fighting.FairPlay with { MaxLevelDifference = 5 },
                },
                arrange: (zone, _, bruna) =>
                {
                    using var write = zone.World.Write<ProgressionState>(bruna);
                    write.Value = write.Value with { Level = 20 };
                }
            )
        );

    [Fact]
    public void A_player_who_is_shopping_is_not_hit() =>
        Assert.Equal(CommandRejectionReason.TargetProtected, Attack(Fighting, arrange: (zone, _, bruna) =>
            {
                zone.World.Add(bruna, new ShopSession(new(Guid.Parse("00000000-0000-0000-0000-000000000009")), true));
            }));

    [Fact]
    public void Damage_between_players_takes_the_games_share()
    {
        var content = CoreSystemTestKit.NewContent(
            Fighting with
            {
                FairPlay = Fighting.FairPlay with { PlayerDamagePercent = 0 },
            }
        );
        var zone = CoreSystemTestKit.NewZone(content);
        var alice = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        var bruna = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(2, 3));
        var before = zone.World.Read<Shared.Vitals.VitalPools>(bruna).Hp;

        zone.AddCommand(new PlayerCommand<Attack>(alice, 1, new Attack(bruna)));
        zone.RunPhase(SystemPhase.Simulation, 1000);

        Assert.Equal(before, zone.World.Read<Shared.Vitals.VitalPools>(bruna).Hp);
    }

    [Fact]
    public void Equip_and_unequip_are_refused_while_in_combat()
    {
        var content = InventoryTestKit.NewContent();
        var zone = new InventoryZone(content, reservations: null);
        var player = zone.AddPlayer(
            1,
            new TilePosition(2, 2),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Sword, 1))
        );

        using (var write = zone.World.Write<AttackState>(player))
        {
            write.Value = write.Value with { FightUntilTick = 400 };
        }

        // Still in the fight.
        zone.AddCommand(new PlayerCommand<EquipItem>(player, 1, new EquipItem(0)));
        zone.RunPhase(SystemPhase.Simulation, 200);
        var refused = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(CommandRejectionReason.InCombat, refused.Reason);
        Assert.True(zone.World.Read<EquipmentState>(player).Get(EquipmentSlot.Weapon).IsEmpty);

        // The fight ends on tick 400.
        zone.AddCommand(new PlayerCommand<EquipItem>(player, 2, new EquipItem(0)));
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

        using (var write = zone.World.Write<AttackState>(alice))
        {
            write.Value = write.Value with { FightUntilTick = 350 };
        }

        zone.AddCommand(new PlayerCommand<InviteToTrade>(alice, 1, new InviteToTrade(bruna)));
        zone.RunPhase(SystemPhase.GlobalDomain, 100);

        var refused = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(CommandRejectionReason.InCombat, refused.Reason);
    }

    [Fact]
    public void Trade_confirm_is_refused_while_the_other_side_is_fighting()
    {
        var zone = new DomainZone(InventoryTestKit.NewContent());
        var alice = zone.AddPlayer(1);
        var bruna = zone.AddPlayer(2);
        zone.AddCommand(new PlayerCommand<InviteToTrade>(alice, 1, new InviteToTrade(bruna)));
        zone.AddCommand(new PlayerCommand<AcceptTrade>(bruna, 1, new AcceptTrade(alice)));
        zone.AddCommand(new PlayerCommand<ConfirmTrade>(bruna, 2, new ConfirmTrade(alice, -1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 100);
        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());

        using (var write = zone.World.Write<AttackState>(bruna))
        {
            write.Value = write.Value with { FightUntilTick = 350 };
        }

        zone.AddCommand(new PlayerCommand<ConfirmTrade>(alice, 3, new ConfirmTrade(bruna, -1)));
        zone.RunPhase(SystemPhase.GlobalDomain, 101);

        var refused = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(CommandRejectionReason.InCombat, refused.Reason);
        Assert.Empty(zone.Events<TradeCommittedEvent>().ToArray());
    }
}
