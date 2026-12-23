using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Core.Math;
using CryBits.Simulation.Effects;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Tests.Systems.Core;
using Xunit;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Effects;

/// <summary>Verifies deterministic tick-based delayed and repeating effects.</summary>
public sealed class DelayedRepeatingEffectTests
{
    /// <summary>A delayed effect waits the exact number of ticks before applying.</summary>
    [Fact]
    public void Delayed_effect_waits_exact_ticks_before_applying()
    {
        var zone = CreateZone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        SetHp(zone, player, 40, 100);

        var effect = new HealEffect(15) { DelayTicks = 3 };
        zone.AddCommand(new EffectRequest(player, player, effect));

        // Tick 1 schedules for tick 1 + 3 = 4.
        zone.RunPhase(SystemPhase.Simulation, 1);
        Assert.Equal(40, zone.World.Read<VitalsComponent>(player).Hp);

        zone.RunPhase(SystemPhase.Simulation, 2);
        Assert.Equal(40, zone.World.Read<VitalsComponent>(player).Hp);

        zone.RunPhase(SystemPhase.Simulation, 3);
        Assert.Equal(40, zone.World.Read<VitalsComponent>(player).Hp);

        zone.RunPhase(SystemPhase.Simulation, 4);
        Assert.Equal(55, zone.World.Read<VitalsComponent>(player).Hp);

        // No extra pulses on subsequent ticks.
        zone.RunPhase(SystemPhase.Simulation, 5);
        Assert.Equal(55, zone.World.Read<VitalsComponent>(player).Hp);
    }

    /// <summary>A delayed + repeating effect fires on exact interval ticks and stops after RepeatCount extra pulses.</summary>
    [Fact]
    public void Repeating_effect_pulses_deterministically_and_stops()
    {
        var zone = CreateZone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        SetHp(zone, player, 20, 100);

        // First pulse at tick 1 + 2 = 3, then repeats at tick 6 and tick 9 (3 pulses total = +15 HP).
        var regen = new HealEffect(5)
        {
            DelayTicks = 2,
            RepeatCount = 2,
            RepeatIntervalTicks = 3,
        };
        zone.AddCommand(new EffectRequest(player, player, regen));

        for (var tick = 1; tick <= 12; tick++)
        {
            zone.RunPhase(SystemPhase.Simulation, tick);
            var expected = tick switch
            {
                < 3 => 20,
                < 6 => 25,
                < 9 => 30,
                _ => 35,
            };
            Assert.Equal(expected, zone.World.Read<VitalsComponent>(player).Hp);
        }
    }

    /// <summary>Pending delayed effects drop cleanly when the entity disconnects or leaves the zone.</summary>
    [Fact]
    public void Delayed_effect_drops_cleanly_when_entity_leaves()
    {
        var zone = CreateZone();
        var player = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        SetHp(zone, player, 40, 100);

        var effect = new HealEffect(20) { DelayTicks = 2 };
        zone.AddCommand(new EffectRequest(player, player, effect));
        zone.RunPhase(SystemPhase.Simulation, 1);

        // Player logs out / transfers zone before tick 3.
        zone.World.Destroy(player);

        // Tick 2 and 3 execute cleanly without throwing or reviving the destroyed entity.
        zone.RunPhase(SystemPhase.Simulation, 2);
        zone.RunPhase(SystemPhase.Simulation, 3);
        Assert.False(zone.World.Entities.IsAlive(player));
    }

    private static CoreZone CreateZone()
    {
        var content = CoreSystemTestKit.NewContent(CoreSystemTestKit.Rules(
            vitals: new CryBits.Content.Rules.VitalsRules(0, 0, 0)));
        return new CoreZone(
            content,
            withSystems: true,
            additional:
            [
                new CryBits.Simulation.Systems.Inventory.InventorySystem(),
                new CryBits.Simulation.Systems.Equipment.EquipmentSystem(),
                new CryBits.Simulation.Systems.Shops.ShopSystem(),
                new CryBits.Simulation.Systems.Dialogues.DialogueSystem(),
                new EffectSystem(),
                new CryBits.Simulation.Systems.Chat.ChatSystem(),
            ]);
    }

    private static void SetHp(CoreZone zone, CryBits.Core.Ids.EntityHandle entity, int hp, int maxHp)
    {
        using var write = zone.World.Write<VitalsComponent>(entity);
        write.Value = new VitalsComponent(hp, 50, maxHp, 50);
    }
}
