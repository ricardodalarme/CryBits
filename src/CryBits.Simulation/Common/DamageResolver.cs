using CryBits.Contracts.Ai;
using CryBits.Contracts.Characters;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Statuses;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using ProgressionComponent = CryBits.Contracts.Progression.ProgressionState;
using VitalsComponent = CryBits.Contracts.Vitals.VitalPools;

namespace CryBits.Simulation.Common;

/// <summary>
/// The one place where a world entity pair becomes a <see cref="DamageInput"/> and a
/// <see cref="DamageResult"/> becomes hit points, shields and a <see cref="DamageDealtEvent"/>.
/// Melee, effects, periodic statuses and spells all call it, so they share one set of rules
/// (<see cref="DamagePipeline"/>).
/// </summary>
public static class DamageResolver
{
    private const int PerMille = 1000;

    /// <summary>Builds the pipeline input for one attacker and target in a world.</summary>
    /// <param name="content">The content that carries the rules, classes, NPCs and items.</param>
    /// <param name="world">The world of both entities.</param>
    /// <param name="attacker">The entity doing harm.</param>
    /// <param name="target">The entity taking it.</param>
    /// <param name="amount">The damage before resistance, shields and limits.</param>
    /// <param name="damageType">The damage type, or <see langword="null"/> for none.</param>
    /// <param name="periodic">
    /// <see langword="true"/> for damage over time and reflected damage: no hit roll, no dodge, no block, no
    /// critical hit and no random spread, so they never start chains.
    /// </param>
    /// <param name="shieldAvailable">Shield points of the target, or a negative number to read them from the world.</param>
    /// <returns>The input.</returns>
    public static DamageInput CreateInput(
        ContentSnapshot content,
        World world,
        EntityHandle attacker,
        EntityHandle target,
        int amount,
        ContentId<DamageTypeDefinition>? damageType,
        bool periodic,
        int shieldAvailable = -1)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(world);

        var shield = shieldAvailable >= 0
            ? shieldAvailable
            : StatusRules.HasComponent(world, target) ? world.Read<ActiveStatuses>(target).TotalShield : 0;
        var fairPlay = attacker != target && world.Has<PlayerProfile>(attacker) && world.Has<PlayerProfile>(target)
            ? content.Rules.FairPlay.PlayerDamagePercent
            : 100;

        return new DamageInput
        {
            BaseAmount = amount,
            UsePrecomputedBase = true,
            BypassAvoidance = periodic,
            TargetAgility = AgilityOf(content, world, target),
            AttackerLevel = LevelOf(world, attacker),
            TargetLevel = LevelOf(world, target),
            IsBackAttack = !periodic && IsBackAttack(world, attacker, target),
            TargetInvulnerable = StatusRules.HasRestriction(content, world, target, StatusRestriction.Invulnerable)
                || FightRules.IsUntouchable(content, world, target)
                || NpcSight.Apart(world, attacker, target),
            Category = CategoryOf(content, damageType),
            ResistancePerMille = ResistanceOf(content, world, target, damageType),
            ShieldAvailable = shield,
            FairPlayPercent = fairPlay,
        };
    }

    /// <summary>Resolves a hit with the seeded random stream of the system that owns it.</summary>
    /// <param name="input">The pipeline input.</param>
    /// <param name="rules">The game's combat rules.</param>
    /// <param name="random">The deterministic stream, advanced by every roll.</param>
    /// <returns>The result.</returns>
    public static DamageResult Resolve(in DamageInput input, in CombatRules rules, ref DeterministicRandom random)
    {
        var local = random;
        var result = DamagePipeline.Resolve(
            in input,
            in rules,
            chance => local.NextBool(chance, PerMille),
            spread => (int)local.NextInt64(-spread, spread + 1L));
        random = local;
        return result;
    }

    /// <summary>Resolves damage that makes no rolls (periodic or fixed), so it needs no random stream.</summary>
    /// <param name="input">The pipeline input; <see cref="DamageInput.BypassAvoidance"/> should be set.</param>
    /// <param name="rules">The game's combat rules.</param>
    /// <returns>The result.</returns>
    public static DamageResult ResolveFixed(in DamageInput input, in CombatRules rules) =>
        DamagePipeline.Resolve(in input, in rules, static _ => false, static _ => 0);

    /// <summary>
    /// Drains status shields and changes the target's hit points by a result, without emitting an event.
    /// </summary>
    /// <param name="world">The world of the target.</param>
    /// <param name="target">The entity that takes the result.</param>
    /// <param name="result">What the pipeline decided.</param>
    /// <param name="drainShields">
    /// <see langword="false"/> when the caller drains the shields itself on a copy it writes later.
    /// </param>
    /// <returns>The hit points actually removed, which is less than the damage when it overkills.</returns>
    public static int ApplyToTarget(World world, EntityHandle target, in DamageResult result, bool drainShields = true)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (drainShields && result.ShieldAbsorbed > 0)
        {
            _ = StatusRules.AbsorbDamageWithShields(world, target, result.ShieldAbsorbed);
        }

        if (result.FinalDamage == 0 && result.Healing == 0)
        {
            return 0;
        }

        var vitals = world.Read<VitalsComponent>(target);
        var removed = Math.Clamp(result.FinalDamage, 0, Math.Max(0, vitals.Hp));
        // Only healing is capped by the maximum: a hit never lowers hit points beyond its own damage.
        var hitPoints = result.Healing > 0
            ? (int)Math.Min((long)vitals.Hp + result.Healing, Math.Max(vitals.Hp, vitals.MaxHp))
            : vitals.Hp - removed;
        if (hitPoints != vitals.Hp)
        {
            using var write = world.Write<VitalsComponent>(target);
            write.Value = vitals with { Hp = hitPoints };
        }

        return removed;
    }

    /// <summary>Reports a result as a <see cref="DamageDealtEvent"/>.</summary>
    /// <param name="events">The event buffer, or <see langword="null"/> when the host has none.</param>
    /// <param name="attacker">The entity that did harm.</param>
    /// <param name="target">The entity that took it.</param>
    /// <param name="tick">The running tick.</param>
    /// <param name="result">What the pipeline decided.</param>
    /// <param name="source">What did it.</param>
    public static void Emit(
        EventBuffer? events,
        EntityHandle attacker,
        EntityHandle target,
        Tick tick,
        in DamageResult result,
        DamageSource source)
    {
        if (events is null)
        {
            return;
        }

        var amount = result.Outcome == HitOutcome.Heal ? result.Healing : result.FinalDamage;
        events.Emit(new DamageDealtEvent(attacker, target, amount, result.IsCritical, tick, result.Outcome, result.ShieldAbsorbed, source));
    }

    private static DamageCategory CategoryOf(ContentSnapshot content, ContentId<DamageTypeDefinition>? type) =>
        type is { } id && content.Definitions.DamageTypes.TryGet(id, out var definition)
            ? definition.Category
            : DamageCategory.Physical;

    /// <summary>Does nothing when nothing was restored.</summary>
    internal static void EmitHeal(EventBuffer? events, EntityHandle healer, EntityHandle target, Tick tick, int restored)
    {
        if (restored > 0)
        {
            // A healer who is gone still leaves a number over the one healed.
            events?.Emit(new DamageDealtEvent(
                healer.IsNone ? target : healer, target, restored, false, tick, HitOutcome.Heal, 0, DamageSource.Effect));
        }
    }

    internal static int AgilityOf(ContentSnapshot content, World world, EntityHandle handle)
    {
        if (TryEffectiveAttributes(content, world, handle, out var attributes))
        {
            return attributes.Agility;
        }

        if (world.Has<ProgressionComponent>(handle))
        {
            return world.Read<ProgressionComponent>(handle).Agility;
        }

        if (world.Has<NpcState>(handle)
            && content.Definitions.Npcs.TryGet(world.Read<NpcState>(handle).Definition, out var npc))
        {
            return npc.Stats.Agility;
        }

        return 0;
    }

    internal static int LevelOf(World world, EntityHandle handle) =>
        world.Has<ProgressionComponent>(handle) ? Math.Max(1, world.Read<ProgressionComponent>(handle).Level) : 0;

    internal static bool IsBackAttack(World world, EntityHandle attacker, EntityHandle target)
    {
        if (attacker == target || !world.Has<Position>(attacker) || !world.Has<Position>(target))
        {
            return false;
        }

        var from = world.Read<Position>(attacker).World;
        var there = world.Read<Position>(target);
        var dx = from.X - there.World.X;
        var dy = from.Y - there.World.Y;
        return there.Facing switch
        {
            Direction.Up => dy > 0,
            Direction.Down => dy < 0,
            Direction.Left => dx > 0,
            Direction.Right => dx < 0,
            _ => false,
        };
    }

    internal static int ResistanceOf(
        ContentSnapshot content,
        World world,
        EntityHandle target,
        ContentId<DamageTypeDefinition>? type)
    {
        if (type is null)
        {
            return DamageMath.NeutralPerMille;
        }

        if (world.Has<NpcState>(target)
            && content.Definitions.Npcs.TryGet(world.Read<NpcState>(target).Definition, out var npc))
        {
            return DamageMath.ResistanceOf(npc.Resistances, type);
        }

        if (world.Has<PlayerProfile>(target)
            && content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(target).Class, out var playerClass))
        {
            var resistance = DamageMath.ResistanceOf(playerClass.Resistances, type);
            if (world.Has<EquipmentState>(target))
            {
                var equipment = world.Read<EquipmentState>(target);
                for (var index = 0; index < EquipmentState.Capacity; index++)
                {
                    var stack = equipment.Get(index);
                    if (stack.IsEmpty || !content.Definitions.Items.TryGet(stack.Item, out var item))
                    {
                        continue;
                    }

                    var itemResistance = DamageMath.ResistanceOf(item.Resistances, type);
                    if (itemResistance != DamageMath.NeutralPerMille)
                    {
                        resistance = Math.Clamp(
                            resistance + itemResistance,
                            DamageResistance.MinPerMille,
                            DamageResistance.MaxPerMille);
                    }
                }
            }

            return resistance;
        }

        return DamageMath.NeutralPerMille;
    }

    /// <summary>
    /// Resolves the single class-plus-allocated-plus-equipment-plus-status derivation for a player entity.
    /// </summary>
    internal static bool TryEffectiveAttributes(
        ContentSnapshot content,
        World world,
        EntityHandle handle,
        out StatBlock attributes)
    {
        attributes = default;

        if (!world.Has<PlayerProfile>(handle) || !world.Has<ProgressionComponent>(handle))
        {
            return false;
        }

        var progression = world.Read<ProgressionComponent>(handle);
        var profile = world.Read<PlayerProfile>(handle);
        var equipment = world.Has<EquipmentState>(handle)
            ? world.Read<EquipmentState>(handle)
            : EquipmentState.Empty;

        List<StatChange>? statusChanges = null;
        if (StatusRules.HasComponent(world, handle))
        {
            var statuses = world.Read<ActiveStatuses>(handle);
            if (!statuses.IsEmpty)
            {
                statusChanges = [];
                StatusRules.AddStatusChanges(statusChanges, content, in statuses);
            }
        }

        return DerivedVitals.TryResolveAttributes(content, profile, progression, equipment, out attributes, statusChanges);
    }
}
