using CryBits.Gameplay.Shared.Combat;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Scheduling;
using CryBits.Gameplay.Server.Tests.Systems.Inventory;
using CryBits.Gameplay.Server.Vitals;

namespace CryBits.Gameplay.Server.Tests.Systems.Pools;

/// <summary>Covers content-defined vital pools, regeneration, decay and clamps.</summary>
public sealed class CustomVitalsSystemTests
{
    private static readonly ContentId<VitalDefinition> Stamina =
        new(Guid.Parse("93000000-0000-4000-8000-000000000001"));

    private static ContentSnapshot Content(
        VitalRegenRules? resting = null,
        VitalRegenRules? moving = null,
        VitalRegenRules? combat = null,
        int decayAmount = 0,
        int decayIntervalTicks = 0,
        VitalZeroBehaviour atZero = VitalZeroBehaviour.Nothing,
        int maximum = 100,
        int startingAmount = 100)
    {
        var baseContent = InventoryTestKit.NewContent();
        var vital = new VitalDefinition
        {
            Id = Stamina,
            Key = "stamina",
            Name = new LocalizationKey("vital.stamina.name"),
            Maximum = maximum,
            StartingAmount = startingAmount,
            RestingRegen = resting ?? VitalRegenRules.None,
            MovingRegen = moving ?? VitalRegenRules.None,
            CombatRegen = combat ?? VitalRegenRules.None,
            DecayAmount = decayAmount,
            DecayIntervalTicks = decayIntervalTicks,
            AtZero = atZero,
        };
        var definitions = new DefinitionSet(
            baseContent.Definitions.Classes,
            baseContent.Definitions.Items,
            baseContent.Definitions.Npcs,
            baseContent.Definitions.Shops,
            baseContent.Definitions.Tilesets)
            with
            {
                Vitals = new DefinitionCatalog<VitalDefinition>([vital]),
            };
        return new ContentSnapshot(
            baseContent.Revision,
            baseContent.SchemaVersion,
            definitions,
            baseContent.Maps,
            baseContent.Assets,
            baseContent.Rules,
            baseContent.Localization);
    }

    private static EntityHandle AddPlayer(InventoryZone zone, int key, int current = 50, int maximum = 100)
    {
        var player = zone.AddPlayer(key, new TilePosition(key, 1));
        zone.World.Add(player, new CryBits.Gameplay.Shared.Vitals.CustomVitals().With(0, current, maximum));
        return player;
    }

    [Fact]
    public void Resting_regeneration_uses_the_amount_and_interval()
    {
        var zone = InventoryTestKit.NewZone(Content(resting: new VitalRegenRules(5, 0, 10)));
        var player = AddPlayer(zone, 1, current: 40);
        using (var write = zone.World.Write<MovementState>(player))
        {
            write.Value = write.Value with { Moving = false };
        }

        zone.RunPhase(SystemPhase.Simulation, 10);

        Assert.Equal(45, zone.World.Read<CryBits.Gameplay.Shared.Vitals.CustomVitals>(player).Current(0));
        zone.RunPhase(SystemPhase.Simulation, 11);
        Assert.Equal(45, zone.World.Read<CryBits.Gameplay.Shared.Vitals.CustomVitals>(player).Current(0));
    }

    [Fact]
    public void Moving_and_combat_choose_their_own_rules_and_percent_is_per_mille()
    {
        var rules = new VitalRegenRules(0, 100, 10);
        var zone = InventoryTestKit.NewZone(Content(
            resting: new VitalRegenRules(2, 0, 10),
            moving: new VitalRegenRules(1, 0, 10),
            combat: rules));
        var mover = AddPlayer(zone, 1, current: 10);
        zone.AddCommand(new CryBits.Contracts.Movement.MoveCommand(mover, 1, 16, MovementMode.Run));

        var fighter = AddPlayer(zone, 2, current: 10);
        using (var write = zone.World.Write<AttackState>(fighter))
        {
            write.Value = write.Value with { LastHitTick = 9 };
        }

        zone.RunPhase(SystemPhase.Simulation, 10);

        Assert.Equal(11, zone.World.Read<CustomVitals>(mover).Current(0));
        Assert.Equal(20, zone.World.Read<CustomVitals>(fighter).Current(0));
    }

    [Fact]
    public void A_player_killed_by_an_empty_pool_respawns_with_it_full()
    {
        var zone = InventoryTestKit.NewZone(Content(decayAmount: 10, decayIntervalTicks: 1000, atZero: VitalZeroBehaviour.Die));
        var player = AddPlayer(zone, 1, current: 10);

        // The pool empties on tick 1000; the respawn follows the authored delay.
        for (var tick = 1000; tick < 1010 + (CryBits.Content.Rules.DeathRules.DefaultRespawnSeconds * 30); tick++)
        {
            zone.RunGameplay(tick);
        }

        Assert.False(zone.World.Read<VitalPools>(player).IsDead);
        Assert.Equal(100, zone.World.Read<CustomVitals>(player).Current(0));
    }

    [Fact]
    public void Combat_starts_with_a_swing_or_a_hit_and_ends_five_seconds_later()
    {
        var zone = InventoryTestKit.NewZone(Content(
            resting: new VitalRegenRules(1, 0, 1),
            combat: VitalRegenRules.None));
        var attacker = AddPlayer(zone, 1, current: 10);
        var target = zone.AddPlayer(2, new TilePosition(1, 2));
        zone.World.Add(target, new CustomVitals().With(0, 10, 100));
        var linger = CryBits.Gameplay.Server.Vitals.CustomVitalsSystem.CombatLingerSeconds * 30L;
        zone.AddCommand(new CryBits.Contracts.Modules.PlayerCommand<CryBits.Gameplay.Shared.Combat.Attack>(attacker, 1, new CryBits.Gameplay.Shared.Combat.Attack(target)));

        zone.RunPhase(SystemPhase.Simulation, 100);

        Assert.Equal(10, zone.World.Read<CustomVitals>(attacker).Current(0));
        Assert.Equal(10, zone.World.Read<CustomVitals>(target).Current(0));

        zone.RunPhase(SystemPhase.Simulation, 100 + linger - 1);
        Assert.Equal(10, zone.World.Read<CustomVitals>(attacker).Current(0));
        Assert.Equal(10, zone.World.Read<CustomVitals>(target).Current(0));

        zone.RunPhase(SystemPhase.Simulation, 100 + linger);
        Assert.Equal(11, zone.World.Read<CustomVitals>(attacker).Current(0));
        Assert.Equal(11, zone.World.Read<CustomVitals>(target).Current(0));
    }

    [Fact]
    public void A_swing_at_nobody_is_not_combat()
    {
        var zone = InventoryTestKit.NewZone(Content(
            resting: new VitalRegenRules(1, 0, 1),
            combat: VitalRegenRules.None));
        var attacker = AddPlayer(zone, 1, current: 10);
        zone.AddCommand(new CryBits.Contracts.Modules.PlayerCommand<Attack>(attacker, 1, new Attack(EntityHandle.None)));

        zone.RunPhase(SystemPhase.Simulation, 100);
        zone.RunPhase(SystemPhase.Simulation, 101);

        Assert.Equal(100, zone.World.Read<AttackState>(attacker).LastSwingTick);
        Assert.Equal(12, zone.World.Read<CustomVitals>(attacker).Current(0));
    }

    [Fact]
    public void Decay_lowers_the_pool_and_zero_can_kill()
    {
        var zone = InventoryTestKit.NewZone(Content(decayAmount: 10, decayIntervalTicks: 5, atZero: VitalZeroBehaviour.Die));
        var player = AddPlayer(zone, 1, current: 10);

        zone.RunPhase(SystemPhase.Simulation, 5);

        Assert.Equal(0, zone.World.Read<CryBits.Gameplay.Shared.Vitals.CustomVitals>(player).Current(0));
        Assert.Equal(0, zone.World.Read<VitalPools>(player).Hp);
    }

    [Fact]
    public void Reaching_zero_emits_a_vital_zero_event()
    {
        var zone = InventoryTestKit.NewZone(Content(decayAmount: 10, decayIntervalTicks: 5, atZero: VitalZeroBehaviour.Event));
        var player = AddPlayer(zone, 1, current: 10);

        zone.RunPhase(SystemPhase.Simulation, 5);

        var zero = Assert.Single(zone.Events<CryBits.Gameplay.Server.Vitals.VitalZeroEvent>().ToArray());
        Assert.Equal(player, zero.Entity);
        Assert.Equal("stamina", zero.Vital.ToString());
    }

    [Fact]
    public void A_smaller_maximum_clamps_current_and_a_larger_maximum_does_not_heal()
    {
        var pools = new CryBits.Gameplay.Shared.Vitals.CustomVitals().With(0, 80, 100);

        var shrunk = CustomVitalsRules.ClampToContent(Content(maximum: 50), pools);
        var grown = CustomVitalsRules.ClampToContent(Content(maximum: 200), pools);

        Assert.Equal(50, shrunk.Current(0));
        Assert.Equal(50, shrunk.Maximum(0));
        Assert.Equal(80, grown.Current(0));
        Assert.Equal(200, grown.Maximum(0));
    }

    [Fact]
    public void Starting_pools_use_content_starting_amounts_and_saved_values()
    {
        var content = Content(startingAmount: 30);
        var fresh = CustomVitalsRules.CreateFromContent(content, null);
        var restored = CustomVitalsRules.CreateFromContent(
            content,
            new Dictionary<string, int>(StringComparer.Ordinal) { ["stamina"] = 12 });

        Assert.Equal(30, fresh.Current(0));
        Assert.Equal(100, fresh.Maximum(0));
        Assert.Equal(12, restored.Current(0));
    }
}
