using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Commands;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Movement;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Statuses;

/// <summary>
/// Authoritative, deterministic status effect rules: application, stacking, resistance,
/// diminishing returns, shields, movement/stat modifiers, and removal.
/// </summary>
public static class StatusRules
{
    /// <summary>Duration in ticks of the diminishing-returns window (15s at 20Hz).</summary>
    public const int DiminishingReturnsWindowTicks = 300;

    /// <summary>Maximum resistance chance in per mille (75%).</summary>
    public const int MaxResistPerMille = 750;

    /// <summary>Finds a status definition by its stable lowercase key.</summary>
    public static StatusDefinition? FindByKey(ContentSnapshot content, string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        foreach (var status in content.Definitions.Statuses.All)
        {
            if (string.Equals(status.Key, key, StringComparison.Ordinal))
            {
                return status;
            }
        }

        return null;
    }

    /// <summary>Returns whether <paramref name="entity"/> has the <see cref="ActiveStatuses"/> component registered and attached.</summary>
    public static bool HasComponent(World world, EntityHandle entity) =>
        world.Components.TryGet<ActiveStatuses>(out _) && world.Has<ActiveStatuses>(entity);

    // Whoever watches a cutscene does nothing and nothing is done to them.
    private const StatusRestriction WhileWatching =
        StatusRestriction.CannotMove
        | StatusRestriction.CannotTurn
        | StatusRestriction.CannotAttack
        | StatusRestriction.CannotCast
        | StatusRestriction.CannotUseItems
        | StatusRestriction.CannotTalk
        | StatusRestriction.Untargetable
        | StatusRestriction.Invulnerable;

    // What a scene takes from its watcher; one that ends when they are hit leaves them open to blows.
    private static StatusRestriction Watching(World world, EntityHandle entity) =>
        world.Components.TryGet<CutsceneWatch>(out _)
        && world.Has<CutsceneWatch>(entity)
        && world.Read<CutsceneWatch>(entity) is { IsWatching: true } watch
            ? watch.Exposed
                ? WhileWatching & ~(StatusRestriction.Untargetable | StatusRestriction.Invulnerable)
                : WhileWatching
            : StatusRestriction.None;

    /// <summary>Returns whether <paramref name="entity"/> currently has <paramref name="restriction"/> active.</summary>
    public static bool HasRestriction(
        ContentSnapshot content,
        World world,
        EntityHandle entity,
        StatusRestriction restriction
    )
    {
        if (restriction == StatusRestriction.None)
        {
            return false;
        }

        if ((restriction & WhileWatching) != 0 && (restriction & Watching(world, entity)) != 0)
        {
            return true;
        }

        if (!HasComponent(world, entity))
        {
            return false;
        }

        var slots = world.Read<ActiveStatuses>(entity).Slots;
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i].IsEmpty)
            {
                continue;
            }

            if (
                content.Definitions.Statuses.TryGet(slots[i].StatusId, out var def)
                && (def.Restrictions & restriction) != 0
            )
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What the active statuses on <paramref name="entity"/> change about how it walks.</summary>
    public static WalkModifiers WalkModifiers(ContentSnapshot content, World world, EntityHandle entity) =>
        HasComponent(world, entity) ? WalkStep.Modifiers(content, world.Read<ActiveStatuses>(entity).Slots) : default;

    /// <summary>Applies movement speed modifiers from active statuses to a base speed in units per tick.</summary>
    public static int ScaleMoveSpeed(ContentSnapshot content, World world, EntityHandle entity, int baseSpeed) =>
        WalkStep.Speed(baseSpeed, WalkModifiers(content, world, entity));

    /// <summary>Returns whether <paramref name="entity"/> has an active status matching key or category and stack count.</summary>
    public static bool HasStatus(
        ContentSnapshot content,
        World world,
        EntityHandle entity,
        string? statusKey,
        int minStacks = 1,
        StatusCategory category = StatusCategory.None
    )
    {
        if (!HasComponent(world, entity))
        {
            return false;
        }

        var required = Math.Max(1, minStacks);
        var slots = world.Read<ActiveStatuses>(entity).Slots;
        for (var i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            if (slot.IsEmpty || slot.Stacks < required)
            {
                continue;
            }

            if (!content.Definitions.Statuses.TryGet(slot.StatusId, out var def))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(statusKey))
            {
                if (string.Equals(def.Key, statusKey, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            else if (category != StatusCategory.None && def.Category == category)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Collects all stat changes from active statuses into <paramref name="target"/>.</summary>
    public static void AddStatusChanges(
        ICollection<StatChange> target,
        ContentSnapshot content,
        in ActiveStatuses statuses
    )
    {
        var slots = statuses.Slots;
        for (var i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            if (slot.IsEmpty || !content.Definitions.Statuses.TryGet(slot.StatusId, out var def))
            {
                continue;
            }

            int stacks = slot.Stacks;
            foreach (var modifier in def.Modifiers)
            {
                var amount = DerivedVitals.SaturatingMultiply(modifier.Amount, stacks);
                target.Add(
                    new StatChange(
                        StatChangeSource.Status,
                        StatPipeline.AttributeKey(modifier.Kind),
                        amount,
                        modifier.Percent
                    )
                );
            }

            foreach (var modifier in def.StatModifiers)
            {
                var amount = DerivedVitals.SaturatingMultiply(modifier.Amount, stacks);
                target.Add(new StatChange(StatChangeSource.Status, modifier.StatKey, amount, modifier.Percent));
            }
        }
    }

    /// <summary>
    /// Absorbs incoming damage using active status shields on <paramref name="entity"/> in slot order.
    /// Returns the remaining unabsorbed damage.
    /// </summary>
    public static int AbsorbDamageWithShields(World world, EntityHandle entity, int incomingDamage)
    {
        if (incomingDamage <= 0 || !HasComponent(world, entity))
        {
            return incomingDamage;
        }

        var current = world.Read<ActiveStatuses>(entity);
        var remaining = incomingDamage;
        var changed = false;

        for (var i = 0; i < ActiveStatuses.Capacity && remaining > 0; i++)
        {
            var slot = current.GetSlot(i);
            if (slot.IsEmpty || slot.ShieldRemaining <= 0)
            {
                continue;
            }

            var absorbed = Math.Min(remaining, slot.ShieldRemaining);
            remaining -= absorbed;
            current = current.WithSlot(i, slot.WithShield(slot.ShieldRemaining - absorbed));
            changed = true;
        }

        if (changed)
        {
            using var write = world.Write<ActiveStatuses>(entity);
            write.Value = current;
        }

        return remaining;
    }

    /// <summary>
    /// Attempts to apply <paramref name="definition"/> to <paramref name="target"/>, enforcing Fair Play,
    /// stat resistance, diminishing returns, and stacking rules.
    /// </summary>
    public static bool TryApply(
        ContentSnapshot content,
        World world,
        TickContext tick,
        EntityHandle source,
        EntityHandle target,
        StatusDefinition definition,
        int durationOverrideTicks,
        IPartyQuery? parties,
        ref DeterministicRandom random,
        Action<EffectRequest>? enqueueEffect,
        EventBuffer? events,
        out CommandRejectionReason refusal,
        PlaceRegistry? places = null
    )
    {
        refusal = CommandRejectionReason.InvalidState;

        if (!world.Entities.IsAlive(target))
        {
            refusal = CommandRejectionReason.UnknownTarget;
            return false;
        }

        if (world.Has<VitalPools>(target) && world.Read<VitalPools>(target).IsDead)
        {
            return false;
        }

        if (definition.Polarity == StatusPolarity.Negative)
        {
            if (!FightRules.MayHurt(content, world, tick, source, target, parties, out refusal, places))
            {
                return false;
            }

            if (HasRestriction(content, world, target, StatusRestriction.Invulnerable))
            {
                events?.Emit(
                    new StatusChangedEvent(target, source, definition.Id, StatusChangeKind.Resisted, 0, tick.Tick)
                );
                return false;
            }

            if (!string.IsNullOrWhiteSpace(definition.ResistStatKey) && definition.ResistPerPointPerMille > 0)
            {
                var statValue = ResolveResistStat(content, world, target, definition.ResistStatKey);
                var chance = (int)
                    Math.Clamp((long)Math.Max(0, statValue) * definition.ResistPerPointPerMille, 0, MaxResistPerMille);
                if (chance > 0 && random.NextBool(chance, 1000))
                {
                    events?.Emit(
                        new StatusChangedEvent(target, source, definition.Id, StatusChangeKind.Resisted, 0, tick.Tick)
                    );
                    return false;
                }
            }
        }

        var duration = durationOverrideTicks > 0 ? durationOverrideTicks : definition.DurationTicks;
        var now = tick.Tick.Value;

        if (definition.DiminishingReturns && duration > 0)
        {
            var drCategory = definition.Category != StatusCategory.None ? definition.Category : StatusCategory.Control;
            var drFactor = ConsumeDiminishingReturns(world, target, drCategory, now);
            if (drFactor <= 0)
            {
                events?.Emit(
                    new StatusChangedEvent(target, source, definition.Id, StatusChangeKind.Resisted, 0, tick.Tick)
                );
                return false;
            }

            duration = Math.Max(1, duration * drFactor / 100);
        }

        if (!world.Has<ActiveStatuses>(target))
        {
            world.Add(target, ActiveStatuses.Empty);
        }

        var statuses = world.Read<ActiveStatuses>(target);
        var casterKey = !source.IsNone && world.Entities.IsAlive(source) ? world.Entities.Key(source) : EntityKey.Empty;
        var existingSlot =
            definition.Stacking == StatusStackRule.PerCaster
                ? statuses.FindByStatusAndCaster(definition.Id, casterKey)
                : statuses.FindByStatus(definition.Id);

        var expiresAt = duration > 0 ? now + duration : 0L;
        var nextPulse = definition.PeriodicIntervalTicks > 0 ? now + definition.PeriodicIntervalTicks : 0L;
        var isNew = existingSlot < 0;
        var hitMaxStacks = false;
        byte finalStacks;

        if (existingSlot >= 0)
        {
            var existing = statuses.GetSlot(existingSlot);
            switch (definition.Stacking)
            {
                case StatusStackRule.Refuse:
                    return false;

                case StatusStackRule.Strongest:
                    if (
                        existing.ExpiresAtTick == 0
                        || (
                            expiresAt > 0
                            && existing.ExpiresAtTick >= expiresAt
                            && existing.ShieldRemaining >= definition.ShieldAmount
                        )
                    )
                    {
                        return false;
                    }

                    finalStacks = existing.Stacks;
                    statuses = statuses.WithSlot(
                        existingSlot,
                        new StatusInstance(
                            definition.Id,
                            casterKey,
                            expiresAt,
                            existing.NextPulseTick > 0 ? existing.NextPulseTick : nextPulse,
                            Math.Max(existing.ShieldRemaining, definition.ShieldAmount * finalStacks),
                            finalStacks
                        )
                    );
                    break;

                case StatusStackRule.Extend:
                {
                    var extended =
                        existing.ExpiresAtTick == 0 || duration == 0 ? 0L : existing.ExpiresAtTick + duration;
                    if (extended > 0 && definition.MaxDurationTicks > 0)
                    {
                        extended = Math.Min(extended, now + definition.MaxDurationTicks);
                    }

                    finalStacks = existing.Stacks;
                    statuses = statuses.WithSlot(existingSlot, existing.WithExpiresAt(extended));
                    break;
                }

                case StatusStackRule.Stack:
                {
                    var maxStacks = Math.Clamp(definition.MaxStacks, 1, StatusDefinition.MaxAllowedStacks);
                    var nextStacks = (byte)Math.Min(maxStacks, existing.Stacks + 1);
                    hitMaxStacks = nextStacks == maxStacks && existing.Stacks < maxStacks;
                    finalStacks = nextStacks;
                    var shield = DerivedVitals.SaturatingMultiply(definition.ShieldAmount, nextStacks);
                    statuses = statuses.WithSlot(
                        existingSlot,
                        existing.WithStacks(nextStacks, expiresAt, Math.Max(existing.ShieldRemaining, shield))
                    );
                    break;
                }

                case StatusStackRule.Refresh:
                case StatusStackRule.PerCaster:
                default:
                    finalStacks = existing.Stacks;
                    statuses = statuses.WithSlot(
                        existingSlot,
                        new StatusInstance(
                            definition.Id,
                            casterKey,
                            expiresAt,
                            existing.NextPulseTick > 0 ? existing.NextPulseTick : nextPulse,
                            Math.Max(existing.ShieldRemaining, definition.ShieldAmount * finalStacks),
                            finalStacks
                        )
                    );
                    break;
            }
        }
        else
        {
            var freeSlot = statuses.FindFirstEmpty();
            if (freeSlot < 0)
            {
                return false;
            }

            finalStacks = 1;
            hitMaxStacks = definition.Stacking == StatusStackRule.Stack && definition.MaxStacks <= 1;
            statuses = statuses.WithSlot(
                freeSlot,
                new StatusInstance(definition.Id, casterKey, expiresAt, nextPulse, definition.ShieldAmount, finalStacks)
            );
        }

        using (var write = world.Write<ActiveStatuses>(target))
        {
            write.Value = statuses;
        }

        if (definition.Polarity == StatusPolarity.Negative && source != target)
        {
            FightRules.RecordHit(content, world, tick, source, target);
        }
        else if (definition.Polarity == StatusPolarity.Positive)
        {
            FightRules.RecordAid(world, tick, source, target);
        }

        events?.Emit(
            new StatusChangedEvent(
                target,
                source,
                definition.Id,
                isNew ? StatusChangeKind.Applied : StatusChangeKind.Updated,
                finalStacks,
                tick.Tick
            )
        );

        if (enqueueEffect is not null)
        {
            if (isNew)
            {
                EnqueueFollowUps(enqueueEffect, source, target, definition.OnStartEffects);
            }

            if (hitMaxStacks)
            {
                EnqueueFollowUps(enqueueEffect, source, target, definition.OnMaxStackEffects);
            }
        }

        return true;
    }

    /// <summary>
    /// Removes all active statuses on <paramref name="target"/> matching <paramref name="statusKey"/>
    /// or <paramref name="category"/>. Returns <see langword="true"/> when at least one status was removed.
    /// </summary>
    public static bool TryRemove(
        ContentSnapshot content,
        World world,
        Tick tick,
        EntityHandle target,
        EntityHandle source,
        string? statusKey,
        StatusCategory category,
        Action<EffectRequest>? enqueueEffect,
        EventBuffer? events
    )
    {
        if (!HasComponent(world, target))
        {
            return false;
        }

        var statuses = world.Read<ActiveStatuses>(target);
        var removedAny = false;

        for (var i = 0; i < ActiveStatuses.Capacity; i++)
        {
            var slot = statuses.GetSlot(i);
            if (slot.IsEmpty || !content.Definitions.Statuses.TryGet(slot.StatusId, out var def))
            {
                continue;
            }

            var matches =
                (!string.IsNullOrWhiteSpace(statusKey) && string.Equals(def.Key, statusKey, StringComparison.Ordinal))
                || (category != StatusCategory.None && def.Category == category);

            if (!matches)
            {
                continue;
            }

            statuses = statuses.ClearSlot(i);
            removedAny = true;
            events?.Emit(new StatusChangedEvent(target, source, def.Id, StatusChangeKind.Removed, 0, tick));
            if (enqueueEffect is not null)
            {
                EnqueueFollowUps(enqueueEffect, source, target, def.OnEndEffects);
            }
        }

        if (removedAny)
        {
            using var write = world.Write<ActiveStatuses>(target);
            write.Value = statuses;
        }

        return removedAny;
    }

    /// <summary>Clears any active status on <paramref name="entity"/> whose <see cref="StatusDefinition.EndTriggers"/> includes <paramref name="trigger"/>.</summary>
    public static void ClearByTrigger(
        ContentSnapshot content,
        World world,
        Tick tick,
        EntityHandle entity,
        StatusEndTrigger trigger,
        Action<EffectRequest>? enqueueEffect,
        EventBuffer? events
    )
    {
        if (trigger == StatusEndTrigger.None || !HasComponent(world, entity))
        {
            return;
        }

        var statuses = world.Read<ActiveStatuses>(entity);
        var removedAny = false;

        for (var i = 0; i < ActiveStatuses.Capacity; i++)
        {
            var slot = statuses.GetSlot(i);
            if (slot.IsEmpty || !content.Definitions.Statuses.TryGet(slot.StatusId, out var def))
            {
                continue;
            }

            if ((def.EndTriggers & trigger) == 0)
            {
                continue;
            }

            statuses = statuses.ClearSlot(i);
            removedAny = true;
            events?.Emit(new StatusChangedEvent(entity, EntityHandle.None, def.Id, StatusChangeKind.Removed, 0, tick));
            if (enqueueEffect is not null)
            {
                EnqueueFollowUps(enqueueEffect, EntityHandle.None, entity, def.OnEndEffects);
            }
        }

        if (removedAny)
        {
            using var write = world.Write<ActiveStatuses>(entity);
            write.Value = statuses;
        }
    }

    /// <summary>Enqueues OnHit or WhenHit effects from active statuses on <paramref name="owner"/>.</summary>
    public static void EnqueueCombatHookEffects(
        ContentSnapshot content,
        World world,
        EntityHandle owner,
        EntityHandle other,
        bool onHit,
        CommandBuffer? commands
    )
    {
        if (commands is null || !HasComponent(world, owner))
        {
            return;
        }

        var slots = world.Read<ActiveStatuses>(owner).Slots;
        for (var i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            if (slot.IsEmpty || !content.Definitions.Statuses.TryGet(slot.StatusId, out var def))
            {
                continue;
            }

            var list = onHit ? def.OnHitEffects : def.WhenHitEffects;
            for (var e = 0; e < list.Length; e++)
            {
                commands.Add(new EffectRequest(owner, other, list[e]));
            }
        }
    }

    private static void EnqueueFollowUps(
        Action<EffectRequest> enqueue,
        EntityHandle source,
        EntityHandle target,
        System.Collections.Immutable.ImmutableArray<Effect> effects
    )
    {
        if (effects.IsDefaultOrEmpty)
        {
            return;
        }

        for (var i = 0; i < effects.Length; i++)
        {
            enqueue(new EffectRequest(source, target, effects[i]));
        }
    }

    /// <summary>
    /// Consumes one diminishing-returns step for <paramref name="category"/> and returns the duration
    /// percentage (100, 50, 25, or 0 for immune).
    /// </summary>
    private static int ConsumeDiminishingReturns(World world, EntityHandle target, StatusCategory category, long now)
    {
        if (!world.Has<StatusImmunity>(target))
        {
            world.Add(target, StatusImmunity.Empty);
        }

        var immunity = world.Read<StatusImmunity>(target);
        var matchIndex = -1;
        var freeIndex = -1;

        for (var i = 0; i < StatusImmunity.Capacity; i++)
        {
            var entry = immunity.GetEntry(i);
            if (!entry.IsEmpty && entry.WindowEndsAtTick <= now)
            {
                immunity = immunity.WithEntry(i, StatusDrEntry.Empty);
                entry = StatusDrEntry.Empty;
            }

            if (entry.IsEmpty)
            {
                if (freeIndex < 0)
                {
                    freeIndex = i;
                }

                continue;
            }

            if (entry.Category == category)
            {
                matchIndex = i;
            }
        }

        byte nextCount;
        var slot = matchIndex >= 0 ? matchIndex : (freeIndex >= 0 ? freeIndex : 0);
        if (matchIndex >= 0)
        {
            var current = immunity.GetEntry(matchIndex);
            if (current.Applications >= 3)
            {
                using var w = world.Write<StatusImmunity>(target);
                w.Value = immunity;
                return 0;
            }

            nextCount = (byte)(current.Applications + 1);
        }
        else
        {
            nextCount = 1;
        }

        immunity = immunity.WithEntry(
            slot,
            new StatusDrEntry(category, nextCount, now + DiminishingReturnsWindowTicks)
        );
        using (var write = world.Write<StatusImmunity>(target))
        {
            write.Value = immunity;
        }

        return nextCount switch
        {
            1 => 100,
            2 => 50,
            3 => 25,
            _ => 0,
        };
    }

    private static int ResolveResistStat(ContentSnapshot content, World world, EntityHandle entity, string statKey)
    {
        if (
            world.Has<PlayerProfile>(entity)
            && world.Has<ProgressionState>(entity)
            && world.Has<EquipmentState>(entity)
            && DerivedVitals.TryResolveAttributes(
                content,
                world.Read<PlayerProfile>(entity),
                world.Read<ProgressionState>(entity),
                world.Read<EquipmentState>(entity),
                out var attrs
            )
        )
        {
            return statKey switch
            {
                "strength" => attrs.Strength,
                "endurance" => attrs.Endurance,
                "intelligence" => attrs.Intelligence,
                "agility" => attrs.Agility,
                "will" => attrs.Will,
                _ => 0,
            };
        }

        if (
            world.Has<NpcState>(entity)
            && content.Definitions.Npcs.TryGet(world.Read<NpcState>(entity).Definition, out var npc)
        )
        {
            return statKey switch
            {
                "strength" => npc.Stats.Strength,
                "endurance" => npc.Stats.Endurance,
                "intelligence" => npc.Stats.Intelligence,
                "agility" => npc.Stats.Agility,
                "will" => npc.Stats.Will,
                _ => 0,
            };
        }

        return 0;
    }
}
