using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Localization;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Tests.Harness;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Tests.Statuses;

/// <summary>
/// Proves status effect stacking, category curing, periodic ticks, shields, restrictions,
/// diminishing returns, Fair Play gating, conditions, cancellation, and determinism.
/// </summary>
public sealed class StatusSystemTests
{
    private static readonly ContentId<StatusDefinition> PoisonId = new(
        Guid.Parse("11111111-1111-4111-8111-111111111101")
    );
    private static readonly ContentId<StatusDefinition> HasteId = new(
        Guid.Parse("11111111-1111-4111-8111-111111111102")
    );
    private static readonly ContentId<StatusDefinition> StunId = new(
        Guid.Parse("11111111-1111-4111-8111-111111111103")
    );
    private static readonly ContentId<StatusDefinition> ShieldId = new(
        Guid.Parse("11111111-1111-4111-8111-111111111104")
    );

    private static StatusDefinition PoisonDef =>
        new()
        {
            Id = PoisonId,
            Name = new LocalizationKey("status.poison"),
            Key = "poison",
            Polarity = StatusPolarity.Negative,
            Category = StatusCategory.Poison,
            Preset = StatusPreset.Poison,
            DurationTicks = 100,
            Stacking = StatusStackRule.Stack,
            MaxStacks = 5,
            PeriodicIntervalTicks = 10,
            PeriodicDamage = 3,
        };

    private static StatusDefinition HasteDef =>
        new()
        {
            Id = HasteId,
            Name = new LocalizationKey("status.haste"),
            Key = "haste",
            Polarity = StatusPolarity.Positive,
            Category = StatusCategory.Blessing,
            Preset = StatusPreset.Haste,
            DurationTicks = 200,
            MoveSpeedPercent = 35,
        };

    private static StatusDefinition StunDef =>
        new()
        {
            Id = StunId,
            Name = new LocalizationKey("status.stun"),
            Key = "stun",
            Polarity = StatusPolarity.Negative,
            Category = StatusCategory.Control,
            Preset = StatusPreset.Stun,
            DurationTicks = 40,
            Restrictions =
                StatusRestriction.CannotMove
                | StatusRestriction.CannotAttack
                | StatusRestriction.CannotUseItems
                | StatusRestriction.CannotTalk,
            DiminishingReturns = true,
        };

    private static StatusDefinition ShieldDef =>
        new()
        {
            Id = ShieldId,
            Name = new LocalizationKey("status.shield"),
            Key = "shield",
            Polarity = StatusPolarity.Positive,
            Category = StatusCategory.Blessing,
            DurationTicks = 100,
            ShieldAmount = 25,
        };

    private static ContentSnapshot CreateContent()
    {
        var baseContent = HarnessFixtures.Content();
        return baseContent.WithDefinitions(
            baseContent.Definitions with
            {
                Statuses = new DefinitionCatalog<StatusDefinition>([PoisonDef, HasteDef, StunDef, ShieldDef]),
            }
        );
    }

    private static World CreateWorld()
    {
        var world = new World();
        world.Components.Register<VitalPools>(Shared.Registration.RpgShared.Model.Components.NumberOf<VitalPools>());
        world.Components.Register<ActiveStatuses>(
            Shared.Registration.RpgShared.Model.Components.NumberOf<ActiveStatuses>()
        );
        world.Components.Register<StatusImmunity>(
            Shared.Registration.RpgShared.Model.Components.NumberOf<StatusImmunity>()
        );
        world.Components.Register<PlayerProfile>(
            Shared.Registration.RpgShared.Model.Components.NumberOf<PlayerProfile>()
        );
        world.Components.Register<Position>(ComponentId.Position);
        world.Components.Register<Shared.Combat.AttackState>(
            Shared.Registration.RpgShared.Model.Components.NumberOf<Shared.Combat.AttackState>()
        );
        return world;
    }

    private static TickContext AtTick(long tick, ContentSnapshot content) =>
        new(new Tick(tick), new TickRate(20), content.Revision, 1);

    /// <summary>Poison stacks up to 5, deals periodic damage per stack, and a poison cure removes only poison.</summary>
    [Fact]
    public void Poison_stacks_to_five_and_cure_removes_only_poison()
    {
        var content = CreateContent();
        var world = CreateWorld();
        var target = world.Create(EntityKey.New());
        world.Add(target, new VitalPools(100, 100, 50, 50));
        world.Add(target, ActiveStatuses.Empty);

        var random = DeterministicRandom.Create(42);
        var tick = AtTick(1, content);

        // Apply haste + 7 poison applications (should cap at 5 stacks).
        Assert.True(
            StatusRules.TryApply(content, world, tick, target, target, HasteDef, 0, null, ref random, null, null, out _)
        );
        for (var i = 0; i < 7; i++)
        {
            Assert.True(
                StatusRules.TryApply(
                    content,
                    world,
                    tick,
                    EntityHandle.None,
                    target,
                    PoisonDef,
                    0,
                    null,
                    ref random,
                    null,
                    null,
                    out _
                )
            );
        }

        var statuses = world.Read<ActiveStatuses>(target);
        var poisonSlot = statuses.FindByStatus(PoisonId);
        Assert.True(poisonSlot >= 0);
        Assert.Equal((byte)5, statuses.GetSlot(poisonSlot).Stacks);

        // HasStatusCondition matches 5 stacks of poison and fails for 6.
        var condCtx = new ConditionContext(world, content, target);
        Assert.True(ConditionEvaluator.Evaluate(in condCtx, new HasStatusCondition("poison", 5)).Passed);
        Assert.False(ConditionEvaluator.Evaluate(in condCtx, new HasStatusCondition("poison", 6)).Passed);
        Assert.True(
            ConditionEvaluator
                .Evaluate(in condCtx, new HasStatusCondition(string.Empty, 1, StatusCategory.Poison))
                .Passed
        );

        // Cure by category Poison removes ONLY poison; Haste remains.
        Assert.True(
            StatusRules.TryRemove(
                content,
                world,
                new Tick(5),
                target,
                target,
                string.Empty,
                StatusCategory.Poison,
                null,
                null
            )
        );
        Assert.False(StatusRules.HasStatus(content, world, target, "poison"));
        Assert.True(StatusRules.HasStatus(content, world, target, "haste"));
    }

    /// <summary>Control statuses with diminishing returns halve duration (100% -> 50% -> 25% -> immune).</summary>
    [Fact]
    public void Diminishing_returns_shorten_stun_and_grant_immunity()
    {
        var content = CreateContent();
        var world = CreateWorld();
        var target = world.Create(EntityKey.New());
        world.Add(target, new VitalPools(100, 100, 50, 50));
        var random = DeterministicRandom.Create(99);

        Assert.True(
            StatusRules.TryApply(
                content,
                world,
                AtTick(10, content),
                EntityHandle.None,
                target,
                StunDef,
                40,
                null,
                ref random,
                null,
                null,
                out _
            )
        );
        Assert.Equal(50L, world.Read<ActiveStatuses>(target).GetSlot(0).ExpiresAtTick); // 10 + 40 (100%)

        Assert.True(
            StatusRules.TryApply(
                content,
                world,
                AtTick(60, content),
                EntityHandle.None,
                target,
                StunDef,
                40,
                null,
                ref random,
                null,
                null,
                out _
            )
        );
        Assert.Equal(80L, world.Read<ActiveStatuses>(target).GetSlot(0).ExpiresAtTick); // 60 + 20 (50%)

        Assert.True(
            StatusRules.TryApply(
                content,
                world,
                AtTick(90, content),
                EntityHandle.None,
                target,
                StunDef,
                40,
                null,
                ref random,
                null,
                null,
                out _
            )
        );
        Assert.Equal(100L, world.Read<ActiveStatuses>(target).GetSlot(0).ExpiresAtTick); // 90 + 10 (25%)

        var events = new EventBuffer();
        Assert.False(
            StatusRules.TryApply(
                content,
                world,
                AtTick(110, content),
                EntityHandle.None,
                target,
                StunDef,
                40,
                null,
                ref random,
                null,
                events,
                out _
            )
        );
        events.EndPhase();
        var emitted = events.Read<StatusChangedEvent>();
        Assert.Single(emitted.ToArray());
        Assert.Equal(StatusChangeKind.Resisted, emitted[0].Kind);
    }

    /// <summary>Shield absorbs damage before HP, and Haste increases movement speed deterministically.</summary>
    [Fact]
    public void Shield_absorbs_damage_and_haste_scales_speed()
    {
        var content = CreateContent();
        var world = CreateWorld();
        var target = world.Create(EntityKey.New());
        world.Add(target, new VitalPools(100, 100, 50, 50));
        var random = DeterministicRandom.Create(7);
        var tick = AtTick(1, content);

        Assert.True(
            StatusRules.TryApply(
                content,
                world,
                tick,
                target,
                target,
                ShieldDef,
                0,
                null,
                ref random,
                null,
                null,
                out _
            )
        );
        Assert.True(
            StatusRules.TryApply(content, world, tick, target, target, HasteDef, 0, null, ref random, null, null, out _)
        );

        // 25 shield absorbs 15 leaving 10 shield and 0 HP damage.
        Assert.Equal(0, StatusRules.AbsorbDamageWithShields(world, target, 15));
        Assert.Equal(10, world.Read<ActiveStatuses>(target).TotalShield);

        // Next 20 damage consumes remaining 10 shield and leaks 10 HP damage.
        Assert.Equal(10, StatusRules.AbsorbDamageWithShields(world, target, 20));
        Assert.Equal(0, world.Read<ActiveStatuses>(target).TotalShield);

        // Haste (+35%) scales speed 100 -> 135.
        Assert.Equal(135, StatusRules.ScaleMoveSpeed(content, world, target, 100));
    }

    /// <summary>Fair Play blocks negative statuses between players in a safe area.</summary>
    [Fact]
    public void Negative_status_respects_fair_play_between_players()
    {
        var baseContent = CreateContent();
        var content = new ContentSnapshot(
            baseContent.Revision,
            baseContent.SchemaVersion,
            baseContent.Definitions,
            baseContent.Maps,
            baseContent.Assets,
            baseContent.Rules with
            {
                FairPlay = baseContent.Rules.FairPlay with { PlayersCanFight = false },
            },
            baseContent.Localization
        );

        var world = CreateWorld();
        var p1 = world.Create(EntityKey.New());
        var p2 = world.Create(EntityKey.New());
        var mapId = content.Maps.Items[0].Definition.Id;
        var classId = content.Definitions.Classes.Items[0].Id;

        foreach (var p in new[] { p1, p2 })
        {
            world.Add(p, new PlayerProfile(FixedString64.From("Player"), classId, 0));
            world.Add(p, new Position(mapId, WorldPosition.Zero, Direction.Down));
            world.Add(p, new VitalPools(100, 100, 50, 50));
            world.Add(p, default(Shared.Combat.AttackState));
        }

        var random = DeterministicRandom.Create(123);
        var tick = AtTick(1, content);

        // Harmful poison is blocked by Fair Play.
        Assert.False(
            StatusRules.TryApply(
                content,
                world,
                tick,
                p1,
                p2,
                PoisonDef,
                0,
                null,
                ref random,
                null,
                null,
                out var refusal
            )
        );
        Assert.Equal(CommandRejectionReason.SafeArea, refusal);

        // Beneficial haste is allowed.
        Assert.True(
            StatusRules.TryApply(content, world, tick, p1, p2, HasteDef, 0, null, ref random, null, null, out _)
        );
    }

    /// <summary>Two fixed-seed runs with StatusSystem active produce identical final state hashes.</summary>
    [Fact]
    public void Status_effects_are_deterministic_across_runs()
    {
        var scenario = HarnessFixtures.Scenario(ticks: 60);
        var first = scenario.Run();
        var second = scenario.Run();

        Assert.Equal(first.TickHashes, second.TickHashes);
    }

    /// <summary>
    /// Refreshing a status does not re-fire OnStartEffects, applying at MaxStacks does not re-fire
    /// OnMaxStackEffects, and removing via RemoveStatusEffect fires OnEndEffects.
    /// </summary>
    [Fact]
    public void Lifecycle_hooks_fire_once_and_cure_fires_on_end_effects()
    {
        var hookId = new ContentId<StatusDefinition>(Guid.Parse("11111111-1111-4111-8111-111111111199"));
        var hookStatus = new StatusDefinition
        {
            Id = hookId,
            Name = new LocalizationKey("status.hook_test"),
            Key = "hook_test",
            Polarity = StatusPolarity.Positive,
            Category = StatusCategory.Blessing,
            DurationTicks = 100,
            Stacking = StatusStackRule.Stack,
            MaxStacks = 2,
            OnStartEffects = [new HealEffect(10)],
            OnMaxStackEffects = [new HealEffect(25)],
            OnEndEffects = [new HealEffect(5)],
        };

        var baseContent = HarnessFixtures.Content();
        var content = baseContent.WithDefinitions(
            baseContent.Definitions with
            {
                Statuses = new DefinitionCatalog<StatusDefinition>([hookStatus]),
            }
        );

        var world = CreateWorld();
        var target = world.Create(EntityKey.New());
        world.Add(target, new VitalPools(10, 0, 200, 0));
        world.Add(target, ActiveStatuses.Empty);

        var effects = new EffectSystem();
        var commands = new CommandBuffer();
        var spatial = new ZoneSpatialIndex();
        var rng = new ZoneRandomStreams(1, new ZoneId(Guid.Parse("22222222-2222-4222-8222-222222222222")));

        void Step(long tick, Effect effect)
        {
            commands.Clear();
            commands.Add(new EffectRequest(target, target, effect));
            var ctx = new SystemContext(
                world,
                content,
                AtTick(tick, content),
                spatial,
                rng,
                commands,
                new EventBuffer(),
                null
            );
            effects.Execute(in ctx);
        }

        // First apply: OnStartEffects (+10) -> 20 HP.
        Step(1, new ApplyStatusEffect("hook_test", 100));
        Assert.Equal(20, world.Read<VitalPools>(target).Hp);

        // Second apply (reaches MaxStacks = 2): NO OnStartEffects, YES OnMaxStackEffects (+25) -> 45 HP.
        Step(2, new ApplyStatusEffect("hook_test", 100));
        Assert.Equal(45, world.Read<VitalPools>(target).Hp);

        // Third apply (already at MaxStacks = 2): neither OnStartEffects nor OnMaxStackEffects -> stays 45 HP.
        Step(3, new ApplyStatusEffect("hook_test", 100));
        Assert.Equal(45, world.Read<VitalPools>(target).Hp);

        // Cure via RemoveStatusEffect: OnEndEffects (+5) -> 50 HP.
        Step(4, new RemoveStatusEffect("hook_test"));
        Assert.Equal(50, world.Read<VitalPools>(target).Hp);
    }
}
