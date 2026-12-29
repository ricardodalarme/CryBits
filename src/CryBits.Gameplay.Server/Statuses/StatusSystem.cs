using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Statuses;

/// <summary>
/// Deterministic per-tick status effect system: processes <see cref="CancelStatus"/>,
/// expires timed statuses, fires periodic damage/healing pulses, and cleans up expired DR windows.
/// </summary>
[System(
    Name = "rpg.statuses",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(NpcMind),
        typeof(ActiveStatuses),
        typeof(StatusImmunity),
        typeof(VitalPools),
        typeof(PlayerProfile),
        typeof(Position),
        typeof(AttackState),
        typeof(DialogueSession),
    ],
    Writes = [typeof(ActiveStatuses), typeof(StatusImmunity), typeof(VitalPools), typeof(AttackState)],
    RunsBefore = ["rpg.movement", "rpg.aggro", "rpg.npc_brain"],
    Cadence = 1
)]
public sealed class StatusSystem : IDescribedSystem
{
    private readonly IPartyQuery? _parties;
    private readonly PlaceRegistry _places;

    /// <summary>Initializes the status system.</summary>
    /// <param name="parties">The parties, or <see langword="null"/> when the host has none.</param>
    /// <param name="places">Optional place registry for open-counter protection checks.</param>
    public StatusSystem(IPartyQuery? parties = null, PlaceRegistry? places = null)
    {
        _parties = parties;
        _places = places ?? PlaceRegistry.Empty;
    }

    /// <inheritdoc />
    public SystemDescriptor CreateDescriptor(
        bool enforceWrites = false,
        string? name = null,
        string? stage = null,
        IReadOnlyList<string>? afterNames = null
    ) =>
        SystemDescriptor
            .FromInstance(this, name, stage, enforceWrites, afterNames)
            .WithAdditionalAccess(alsoReads: _places.SessionComponents);

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        ProcessCancelCommands(context, world);
        TickActiveStatuses(context, world);
        CleanExpiredImmunities(context, world);
    }

    private static void ProcessCancelCommands(in SystemContext context, World world)
    {
        if (context.Commands is null)
        {
            return;
        }

        var commands = context.Commands.Get<PlayerCommand<CancelStatus>>();
        for (var i = 0; i < commands.Length; i++)
        {
            var cmd = commands[i];
            if (!world.Entities.IsAlive(cmd.Actor) || !world.Has<ActiveStatuses>(cmd.Actor))
            {
                context.Events?.Emit(
                    new CommandRejectedEvent(
                        cmd.Actor,
                        cmd.Sequence,
                        CommandRejectionReason.InvalidState,
                        context.Tick.Tick
                    )
                );
                continue;
            }

            if (
                !context.Content.Definitions.Statuses.TryGet(cmd.Command.Status, out var def)
                || def.Polarity != StatusPolarity.Positive
            )
            {
                context.Events?.Emit(
                    new CommandRejectedEvent(
                        cmd.Actor,
                        cmd.Sequence,
                        CommandRejectionReason.InvalidState,
                        context.Tick.Tick
                    )
                );
                continue;
            }

            var statuses = world.Read<ActiveStatuses>(cmd.Actor);
            var slotIndex = statuses.FindByStatus(cmd.Command.Status);
            if (slotIndex < 0)
            {
                context.Events?.Emit(
                    new CommandRejectedEvent(
                        cmd.Actor,
                        cmd.Sequence,
                        CommandRejectionReason.InvalidState,
                        context.Tick.Tick
                    )
                );
                continue;
            }

            using (var write = world.Write<ActiveStatuses>(cmd.Actor))
            {
                write.Value = statuses.ClearSlot(slotIndex);
            }

            context.Events?.Emit(
                new StatusChangedEvent(cmd.Actor, cmd.Actor, def.Id, StatusChangeKind.Removed, 0, context.Tick.Tick)
            );
            for (var e = 0; e < def.OnEndEffects.Length; e++)
            {
                context.Commands.Add(new EffectRequest(cmd.Actor, cmd.Actor, def.OnEndEffects[e]));
            }
        }
    }

    private void TickActiveStatuses(in SystemContext context, World world)
    {
        var now = context.Tick.Tick.Value;
        var content = context.Content;

        foreach (var entity in world.Query<ActiveStatuses>())
        {
            var statuses = world.Read<ActiveStatuses>(entity);
            if (statuses.IsEmpty)
            {
                continue;
            }

            var isDead = world.Has<VitalPools>(entity) && world.Read<VitalPools>(entity).IsDead;
            var changed = false;

            for (var i = 0; i < ActiveStatuses.Capacity; i++)
            {
                var slot = statuses.GetSlot(i);
                if (slot.IsEmpty)
                {
                    continue;
                }

                if (!content.Definitions.Statuses.TryGet(slot.StatusId, out var def))
                {
                    statuses = statuses.ClearSlot(i);
                    changed = true;
                    continue;
                }

                if (
                    (isDead && (def.EndTriggers & StatusEndTrigger.Death) != 0)
                    || (slot.ExpiresAtTick > 0 && slot.ExpiresAtTick <= now)
                )
                {
                    statuses = statuses.ClearSlot(i);
                    changed = true;
                    context.Events?.Emit(
                        new StatusChangedEvent(
                            entity,
                            EntityHandle.None,
                            def.Id,
                            StatusChangeKind.Removed,
                            0,
                            context.Tick.Tick
                        )
                    );
                    if (context.Commands is not null)
                    {
                        for (var e = 0; e < def.OnEndEffects.Length; e++)
                        {
                            context.Commands.Add(new EffectRequest(EntityHandle.None, entity, def.OnEndEffects[e]));
                        }
                    }

                    continue;
                }

                if (!isDead && def.PeriodicIntervalTicks > 0 && slot.NextPulseTick > 0 && slot.NextPulseTick <= now)
                {
                    ApplyPeriodicPulse(context, world, entity, slot, def, ref statuses, ref changed);
                    slot = statuses.GetSlot(i);
                    if (!slot.IsEmpty)
                    {
                        statuses = statuses.WithSlot(i, slot.WithNextPulse(now + def.PeriodicIntervalTicks));
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                using var write = world.Write<ActiveStatuses>(entity);
                write.Value = statuses;
            }
        }
    }

    private void ApplyPeriodicPulse(
        in SystemContext context,
        World world,
        EntityHandle target,
        StatusInstance slot,
        StatusDefinition def,
        ref ActiveStatuses statuses,
        ref bool statusesChanged
    )
    {
        if (!world.Has<VitalPools>(target))
        {
            return;
        }

        var vitals = world.Read<VitalPools>(target);
        if (vitals.IsDead)
        {
            return;
        }

        var casterHandle = ResolveCaster(world, slot.Caster);

        // Damage over time obeys the fight rules on every pulse: safety and protection stop it. A caster
        // who is gone cannot be judged, so shelter alone decides.
        if (
            def.PeriodicDamage > 0
            && !StatusRules.HasRestriction(context.Content, world, target, StatusRestriction.Invulnerable)
            && (slot.Caster.IsEmpty || MayPulse(context, world, casterHandle, target))
        )
        {
            var rawDamage = DerivedVitals.SaturatingMultiply(def.PeriodicDamage, slot.Stacks);

            // Periodic damage goes through the shared pipeline (resistance, shields, fair play) with no
            // avoidance rolls. Shields are drained on the local statuses copy so writes do not clash.
            var input = DamageResolver.CreateInput(
                context.Content,
                world,
                casterHandle,
                target,
                rawDamage,
                def.PeriodicDamageType,
                periodic: true,
                shieldAvailable: statuses.TotalShield
            );
            var result = DamageResolver.ResolveFixed(in input, context.Content.Rules.Combat);

            var remaining = result.ShieldAbsorbed;
            for (var s = 0; s < ActiveStatuses.Capacity && remaining > 0; s++)
            {
                var sh = statuses.GetSlot(s);
                if (sh.IsEmpty || sh.ShieldRemaining <= 0)
                {
                    continue;
                }

                var absorbed = Math.Min(remaining, sh.ShieldRemaining);
                remaining -= absorbed;
                statuses = statuses.WithSlot(s, sh.WithShield(sh.ShieldRemaining - absorbed));
                statusesChanged = true;
            }

            DamageResolver.ApplyToTarget(world, target, in result, drainShields: false);
            vitals = world.Read<VitalPools>(target);
            FightRules.RecordHit(context.Content, world, context.Tick, casterHandle, target);
            var credit = FightRules.Credit(context.World, casterHandle);
            DamageResolver.Emit(
                context.Events,
                casterHandle,
                target,
                context.Tick.Tick,
                in result,
                DamageSource.Effect,
                credit == casterHandle ? null : credit
            );
        }

        if (def.PeriodicHeal > 0 && !vitals.IsDead)
        {
            var heal = DerivedVitals.SaturatingMultiply(def.PeriodicHeal, slot.Stacks);
            var nextHp = (int)Math.Min(vitals.MaxHp, (long)vitals.Hp + heal);
            if (nextHp != vitals.Hp)
            {
                using (var write = world.Write<VitalPools>(target))
                {
                    write.Value = vitals with { Hp = nextHp };
                }

                var healCredit = FightRules.Credit(context.World, casterHandle);
                DamageResolver.EmitHeal(
                    context.Events,
                    casterHandle,
                    target,
                    context.Tick.Tick,
                    nextHp - vitals.Hp,
                    healCredit == casterHandle ? null : healCredit
                );
            }
        }
    }

    private bool MayPulse(in SystemContext context, World world, EntityHandle caster, EntityHandle target) =>
        caster.IsNone
            ? !FightRules.IsInShelter(context.Content, world, context.Tick, target)
            : FightRules.MayHurt(context.Content, world, context.Tick, caster, target, _parties, out _, _places);

    private static EntityHandle ResolveCaster(World world, EntityKey key)
    {
        if (key.IsEmpty)
        {
            return EntityHandle.None;
        }

        foreach (var handle in world.Query<VitalPools>())
        {
            if (world.Entities.Key(handle) == key)
            {
                return handle;
            }
        }

        return EntityHandle.None;
    }

    private static void CleanExpiredImmunities(in SystemContext context, World world)
    {
        var now = context.Tick.Tick.Value;
        foreach (var entity in world.Query<StatusImmunity>())
        {
            var immunity = world.Read<StatusImmunity>(entity);
            var changed = false;
            for (var i = 0; i < StatusImmunity.Capacity; i++)
            {
                var entry = immunity.GetEntry(i);
                if (!entry.IsEmpty && entry.WindowEndsAtTick <= now)
                {
                    immunity = immunity.WithEntry(i, StatusDrEntry.Empty);
                    changed = true;
                }
            }

            if (changed)
            {
                using var write = world.Write<StatusImmunity>(entity);
                write.Value = immunity;
            }
        }
    }
}
