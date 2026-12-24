using CombatComponent = CryBits.Contracts.Components.Combat;
using Vitals = CryBits.Contracts.Components.Vitals;
using CryBits.Content.Definitions;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Systems.Ai;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Equipment;
using CryBits.Simulation.Systems.Statuses;
using CryBits.Simulation.Tests.Domain;
using CryBits.Simulation.Tests.Systems.Core;
using CryBits.Simulation.Tests.Systems.Inventory;
using System.Collections.Immutable;
using Xunit;

namespace CryBits.Simulation.Tests.Systems.Statuses;

/// <summary>Covers damage and healing over time against the fight rules.</summary>
public sealed class PeriodicFightRulesTests
{
    private static readonly StatusDefinition Poison = new()
    {
        Id = new ContentId<StatusDefinition>(Guid.Parse("11111111-1111-4111-8111-111111111201")),
        Key = "bleed",
        Name = new LocalizationKey("status.bleed"),
        Polarity = StatusPolarity.Negative,
        PeriodicIntervalTicks = 10,
        PeriodicDamage = 7,
    };

    private static readonly StatusDefinition Renew = Poison with
    {
        Id = new ContentId<StatusDefinition>(Guid.Parse("11111111-1111-4111-8111-111111111202")),
        Key = "renew",
        Polarity = StatusPolarity.Positive,
        PeriodicDamage = 0,
        PeriodicHeal = 7,
    };

    private static (CoreZone Zone, EntityHandle Target) Pulse(
        StatusDefinition status, bool safe = false, long protectedUntil = 0, int hp = 100)
    {
        var rules = GameRules.Default with
        {
            FairPlay = new FairPlayRules { PlayersCanFight = true, ProtectionSeconds = 0 },
        };
        var content = CoreSystemTestKit.NewContent(rules, fightRule: safe ? MapFightRule.Safe : MapFightRule.Game);
        content = content.WithDefinitions(content.Definitions with
        {
            Statuses = new DefinitionCatalog<StatusDefinition>([status]),
        });
        var zone = CoreSystemTestKit.NewZone(content, additional: [new StatusSystem(), new AggroSystem(), new NpcBrainSystem()]);
        var alice = CoreSystemTestKit.AddPlayer(zone, 1, new TilePosition(2, 2));
        var bruna = CoreSystemTestKit.AddPlayer(zone, 2, new TilePosition(2, 3));
        var statuses = ActiveStatuses.Empty.WithSlot(
            0, new StatusInstance(status.Id, zone.World.Entities.Key(alice), 0, 1000, 0, 1));
        if (zone.World.Has<ActiveStatuses>(bruna))
        {
            using var write = zone.World.Write<ActiveStatuses>(bruna);
            write.Value = statuses;
        }
        else
        {
            zone.World.Add(bruna, statuses);
        }

        using (var write = zone.World.Write<Vitals>(bruna))
        {
            write.Value = write.Value with { Hp = hp };
        }

        using (var write = zone.World.Write<CombatComponent>(bruna))
        {
            write.Value = write.Value with { ProtectedUntilTick = protectedUntil };
        }

        zone.RunPhase(SystemPhase.Simulation, 1000);
        return (zone, bruna);
    }

    [Fact]
    public void Damage_over_time_hurts_and_starts_a_fight()
    {
        var (zone, target) = Pulse(Poison);
        Assert.Equal(93, zone.World.Read<Vitals>(target).Hp);
        Assert.True(zone.World.Read<CombatComponent>(target).FightUntilTick > 1000);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 2000)]
    public void Safe_places_and_protection_stop_damage_over_time(bool safe, long protectedUntil)
    {
        var (zone, target) = Pulse(Poison, safe, protectedUntil);
        Assert.Equal(100, zone.World.Read<Vitals>(target).Hp);
        Assert.Empty(zone.Events<DamageDealtEvent>().ToArray());
    }

    [Fact]
    public void Healing_over_time_reports_what_it_restored()
    {
        var (zone, target) = Pulse(Renew, hp: 96);
        Assert.Equal(100, zone.World.Read<Vitals>(target).Hp);
        var heal = Assert.Single(zone.Events<DamageDealtEvent>().ToArray());
        Assert.Equal((HitOutcome.Heal, 4), (heal.Outcome, heal.Amount));
    }
}
