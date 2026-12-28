using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Areas;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Summons;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Spells;

/// <summary>
/// Casting for players and monsters: it checks a request, waits out the cast time, takes the cost and hands
/// the spell's effects to the effect system. It also teaches the spells that come with a level and moves
/// projectiles.
/// </summary>
/// <remarks>
/// A cost is taken when the spell goes off, so an interrupted cast costs nothing. Projectiles move in steps
/// of at most a quarter tile, so none passes through a wall or a character.
/// </remarks>
[System(
    Name = "rpg.spells",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(NpcMind),
        typeof(Position),
        typeof(VitalPools),
        typeof(PlayerProfile),
        typeof(NpcState),
        typeof(ProgressionState),
        typeof(ActiveStatuses),
        typeof(AttackState),
        typeof(DialogueSession),
        typeof(ShopSession),
        typeof(Spellbook),
        typeof(Casting),
        typeof(HotbarState),
        typeof(InventoryState),
    ],
    Writes = [
        typeof(NpcMind),
        typeof(Position),
        typeof(VitalPools),
        typeof(Spellbook),
        typeof(Casting),
        typeof(HotbarState),
        typeof(InventoryState),
    ],
    RunsAfter = ["rpg.movement", "rpg.combat", "rpg.statuses"],
    RunsBefore = ["rpg.vitals_regen", "rpg.custom_vitals", "rpg.effects"],
    Cadence = 1
)]
[Handles(typeof(CastSpell))]
[Handles(typeof(BindSpell))]
public sealed class SpellSystem : ISystem
{
    private const int LevelCheckTicks = 10;
    private const int Step = WorldUnits.PerTile / 4;
    private const int HitRadius = WorldUnits.PerTile / 2;

    private readonly IGameDay? _day;
    private readonly IPartyQuery? _parties;
    private readonly VariableStore? _variables;
    private readonly TradeRegistry? _trades;
    private readonly List<EntityHandle> _found = [];
    private MapCatalogCollision? _collision;
    private object? _content;

    /// <summary>Initializes the spell system.</summary>
    /// <param name="parties">The parties, or <see langword="null"/> when the host has none.</param>
    /// <param name="variables">The variables conditions read.</param>
    /// <param name="trades">The trades whose offered items cannot be spent.</param>
    /// <param name="day">The game day, for conditions that read it.</param>
    public SpellSystem(
        IPartyQuery? parties = null,
        VariableStore? variables = null,
        TradeRegistry? trades = null,
        IGameDay? day = null
    )
    {
        _day = day;
        _parties = parties;
        _variables = variables;
        _trades = trades;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (context.Content.Definitions.Spells.Count == 0)
        {
            return;
        }

        var world = context.World;
        if (!ReferenceEquals(_content, context.Content))
        {
            _content = context.Content;
            _collision = new MapCatalogCollision(context.Content.Maps);
        }

        if (context.Tick.Tick.Value % LevelCheckTicks == 0)
        {
            TeachByLevel(context, world);
        }

        // Casts already being prepared are settled first, so a new request never races its own predecessor.
        ContinueCasts(context, world);
        MoveProjectiles(context, world);

        if (context.Commands is { } commands)
        {
            var binds = commands.Get<PlayerCommand<BindSpell>>();
            for (var i = 0; i < binds.Length; i++)
            {
                Bind(context, world, binds[i]);
            }

            var casts = commands.Get<PlayerCommand<CastSpell>>();
            for (var i = 0; i < casts.Length; i++)
            {
                var command = casts[i];
                if (!context.Content.Definitions.Spells.TryGet(command.Command.Spell, out var spell))
                {
                    Reject(context, command.Actor, command.Sequence, CommandRejectionReason.UnknownSpell);
                    continue;
                }

                if (
                    !TryStart(
                        context,
                        world,
                        command.Actor,
                        spell,
                        command.Command.Target,
                        command.Sequence,
                        out var reason
                    )
                )
                {
                    Reject(context, command.Actor, command.Sequence, reason);
                }
            }
        }

        NpcCasts(context, world);
    }

    private static void TeachByLevel(in SystemContext context, World world)
    {
        foreach (var player in world.Query<Spellbook, ProgressionState>())
        {
            var level = world.Read<ProgressionState>(player).Level;
            foreach (var spell in context.Content.Definitions.Spells.Items)
            {
                if (spell.LearnAtLevel > 0 && spell.LearnAtLevel <= level && SpellRules.TryTeach(world, player, spell))
                {
                    context.Events?.Emit(
                        new ToZone<SpellEvent>(
                            new SpellEvent(
                                player,
                                EntityHandle.None,
                                spell.Id,
                                SpellEventKind.Learned,
                                context.Tick.Tick
                            )
                        )
                    );
                }
            }
        }
    }

    private static void Bind(in SystemContext context, World world, in PlayerCommand<BindSpell> command)
    {
        var (slot, spellId) = command.Command;
        if ((uint)slot >= HotbarState.Capacity)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (
            !world.Entities.IsAlive(command.Actor)
            || !world.Has<HotbarState>(command.Actor)
            || !world.Has<Spellbook>(command.Actor)
            || world.Read<Spellbook>(command.Actor).IndexOf(spellId) < 0
        )
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.UnknownSpell);
            return;
        }

        var binding = new HotbarSlot(new ContentId<ItemDefinition>(spellId.Value), SlotType.Spell);
        if (world.Read<HotbarState>(command.Actor).Get(slot).Equals(binding))
        {
            return;
        }

        using var write = world.Write<HotbarState>(command.Actor);
        write.Value = write.Value.With(slot, binding);
    }

    /// <summary>Checks a request and either starts the cast time or casts at once.</summary>
    private bool TryStart(
        in SystemContext context,
        World world,
        EntityHandle caster,
        SpellDefinition spell,
        EntityHandle target,
        uint sequence,
        out CommandRejectionReason reason
    )
    {
        if (!Check(context, world, caster, spell, ref target, sequence, out reason))
        {
            return false;
        }

        if (spell.CastTicks <= 0)
        {
            Finish(context, world, caster, spell, target);
            return true;
        }

        var tick = context.Tick.Tick.Value;
        var position = Face(world, caster, target);
        using (var write = world.Write<Casting>(caster))
        {
            write.Value = write.Value.Begin(
                spell.Id,
                target,
                tick,
                tick + spell.CastTicks,
                position.World.X,
                position.World.Y
            );
        }

        context.Events?.Emit(
            new ToZone<SpellEvent>(new SpellEvent(caster, target, spell.Id, SpellEventKind.Started, context.Tick.Tick))
        );
        return true;
    }

    /// <summary>Known, able, conditions, cooldown, cost, range and sight, in that order.</summary>
    private bool Check(
        in SystemContext context,
        World world,
        EntityHandle caster,
        SpellDefinition spell,
        ref EntityHandle target,
        uint sequence,
        out CommandRejectionReason reason
    )
    {
        reason = CommandRejectionReason.UnknownSpell;
        if (
            !world.Entities.IsAlive(caster)
            || !world.Has<Position>(caster)
            || !world.Has<VitalPools>(caster)
            || !world.Has<Casting>(caster)
            || !world.Has<Spellbook>(caster)
        )
        {
            return false;
        }

        var book = world.Read<Spellbook>(caster);
        var slot = book.IndexOf(spell.Id);
        if (slot < 0)
        {
            return false;
        }

        var vitals = world.Read<VitalPools>(caster);
        reason = CommandRejectionReason.InvalidState;
        if (vitals.IsDead)
        {
            return false;
        }

        if (StatusRules.HasRestriction(context.Content, world, caster, StatusRestriction.CannotCast))
        {
            reason = CommandRejectionReason.StatusPrevented;
            return false;
        }

        if (
            spell.CasterEffects.Any(static effect => effect is DashEffect)
            && StatusRules.HasRestriction(context.Content, world, caster, StatusRestriction.CannotMove)
        )
        {
            reason = CommandRejectionReason.StatusPrevented;
            return false;
        }

        if (world.Read<Casting>(caster).IsCasting)
        {
            reason = CommandRejectionReason.AlreadyCasting;
            return false;
        }

        if (!spell.Conditions.IsDefaultOrEmpty)
        {
            var conditions = new ConditionContext(
                world,
                context.Content,
                caster,
                variables: _variables,
                parties: _parties,
                random: ConditionRandom.For(context, caster, sequence),
                tick: context.Tick,
                day: _day
            );
            var allowed = ConditionEvaluator.EvaluateAll(in conditions, spell.Conditions);
            if (!allowed.Passed)
            {
                ConditionRandom.Explain(context, caster, allowed.FailureReason);
                reason = CommandRejectionReason.RequirementNotMet;
                return false;
            }
        }

        if (book.Slots[slot].ReadyAtTick.Value > context.Tick.Tick.Value)
        {
            reason = CommandRejectionReason.OnCooldown;
            return false;
        }

        if (
            spell.Area is { } areaId
            && context.Content.Definitions.Areas.TryGet(areaId, out var areaDefinition)
            && areaDefinition.IsTrap
        )
        {
            var pending = context.Commands is { } commands ? commands.Get<AreaSpawnRequest>() : [];
            if (TrapRules.AtLimit(world, areaId, caster, areaDefinition.MaxPerOwner, pending))
            {
                reason = CommandRejectionReason.TrapLimit;
                return false;
            }
        }

        if (CheckSummonLimit(context, world, caster, spell, out reason))
        {
            return false;
        }

        if (!CanPay(context, world, caster, spell, out reason))
        {
            return false;
        }

        return CheckTarget(context, world, caster, spell, ref target, out reason);
    }

    private static bool CheckSummonLimit(
        in SystemContext context,
        World world,
        EntityHandle caster,
        SpellDefinition spell,
        out CommandRejectionReason reason
    )
    {
        reason = CommandRejectionReason.SummonLimit;
        if (spell.Effects.IsDefaultOrEmpty && spell.CasterEffects.IsDefaultOrEmpty)
        {
            return false;
        }

        var pendingRequests = context.Commands is { } commands ? commands.Get<SummonRequest>() : [];
        var pendingEffects = context.Commands is { } queued ? queued.Get<EffectRequest>() : [];
        var tick = context.Tick.Tick.Value;

        return CheckSummonEffects(context, world, caster, spell.Effects, tick, pendingEffects, pendingRequests)
            || CheckSummonEffects(context, world, caster, spell.CasterEffects, tick, pendingEffects, pendingRequests);
    }

    private static bool CheckSummonEffects(
        in SystemContext context,
        World world,
        EntityHandle caster,
        System.Collections.Immutable.ImmutableArray<Effect> effects,
        long tick,
        ReadOnlySpan<EffectRequest> pendingEffects,
        ReadOnlySpan<SummonRequest> pendingRequests
    )
    {
        if (effects.IsDefaultOrEmpty)
        {
            return false;
        }

        for (var index = 0; index < effects.Length; index++)
        {
            if (
                effects[index] is not SummonEffect summon
                || !context.Content.Definitions.Summons.TryGet(summon.Summon, out var definition)
            )
            {
                continue;
            }

            var queued = 0;
            for (var effect = 0; effect < pendingEffects.Length; effect++)
            {
                if (
                    pendingEffects[effect].Source == caster
                    && pendingEffects[effect].Effect is SummonEffect queuedSummon
                    && queuedSummon.Summon == summon.Summon
                )
                {
                    queued++;
                }
            }

            if (
                SummonRules.AtLimit(
                    world,
                    summon.Summon,
                    caster,
                    definition.MaxPerOwner,
                    tick,
                    pendingEffects: queued,
                    pendingRequests: pendingRequests
                )
            )
            {
                return true;
            }
        }

        return false;
    }

    private bool CanPay(
        in SystemContext context,
        World world,
        EntityHandle caster,
        SpellDefinition spell,
        out CommandRejectionReason reason
    )
    {
        var vitals = world.Read<VitalPools>(caster);
        reason = CommandRejectionReason.NotEnoughMana;
        if (vitals.Mp < spell.ManaCost || (spell.HealthCost > 0 && vitals.Hp <= spell.HealthCost))
        {
            return false;
        }

        reason = CommandRejectionReason.MissingCostItem;
        if (spell.CostItem is { } item && world.Has<InventoryState>(caster))
        {
            return InventoryOperations.TryRemove(
                    context.Content,
                    world.Read<InventoryState>(caster),
                    item,
                    spell.CostItemCount,
                    _trades,
                    world.Entities.Key(caster),
                    out _
                ) == InventoryFailure.None;
        }

        return true;
    }

    private bool CheckTarget(
        in SystemContext context,
        World world,
        EntityHandle caster,
        SpellDefinition spell,
        ref EntityHandle target,
        out CommandRejectionReason reason
    )
    {
        reason = CommandRejectionReason.InvalidState;
        switch (spell.Target)
        {
            case SpellTarget.Self:
            case SpellTarget.Direction:
                target = EntityHandle.None;
                return true;

            // A spell with no range is centred on the caster and needs nobody chosen.
            case SpellTarget.Ally
            or SpellTarget.Enemy when spell.RangeTiles == 0:
                target = EntityHandle.None;
                return true;

            // A helping spell aimed at nobody, or at someone it cannot help, lands on the caster.
            case SpellTarget.Ally
                when target.IsNone
                    || !world.Entities.IsAlive(target)
                    || !IsAlly(world, caster, target, wholeParty: false)
                    || target == caster:
                target = caster;
                return true;
        }

        reason = CommandRejectionReason.UnknownTarget;
        if (
            target.IsNone
            || !world.Entities.IsAlive(target)
            || !world.Has<Position>(target)
            || !world.Has<VitalPools>(target)
        )
        {
            return false;
        }

        if (world.Read<VitalPools>(target).IsDead && !(spell.Target == SpellTarget.Ally && Revives(spell)))
        {
            return false;
        }

        var from = world.Read<Position>(caster);
        var to = world.Read<Position>(target);
        reason = CommandRejectionReason.NotVisible;
        if (
            from.Map != to.Map
            || StatusRules.HasRestriction(context.Content, world, target, StatusRestriction.Untargetable)
        )
        {
            return false;
        }

        if (spell.Target == SpellTarget.Enemy)
        {
            var attacksPlayer = world.Has<PlayerProfile>(target);
            if (world.Has<NpcState>(caster))
            {
                reason = CommandRejectionReason.InvalidState;
                if (!Factions.MayStrike(context.Content, world, caster, target))
                {
                    return false;
                }
            }
            else if (
                !FightRules.MayHurt(context.Content, world, context.Tick, caster, target, _parties, out var refusal)
            )
            {
                reason = refusal;
                return false;
            }
            else if (!attacksPlayer && !world.Has<NpcState>(target))
            {
                reason = CommandRejectionReason.InvalidState;
                return false;
            }
        }
        else if (!IsAlly(world, caster, target, wholeParty: false))
        {
            reason = CommandRejectionReason.InvalidState;
            return false;
        }

        reason = CommandRejectionReason.OutOfRangeTarget;
        if (!Within(from.World, to.World, spell.RangeTiles))
        {
            return false;
        }

        reason = CommandRejectionReason.NotVisible;
        return AttackGeometry.HasLineOfSight(_collision!, from, to);
    }

    private static bool Revives(SpellDefinition spell)
    {
        foreach (var effect in spell.Effects)
        {
            if (effect is ReviveEffect)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a cast aimed at someone would be accepted for distance and sight.</summary>
    internal static bool CanReach(
        MapCatalogCollision collision,
        in Position from,
        in Position to,
        SpellDefinition spell
    ) =>
        from.Map == to.Map
        && (
            spell.Target == SpellTarget.Direction
                ? Floors.Meet(collision.Maps, from, to)
                : Within(from.World, to.World, spell.RangeTiles > 0 ? spell.RangeTiles : Math.Max(spell.RadiusTiles, 1))
                    && AttackGeometry.HasLineOfSight(collision, from, to)
        );

    private static bool Within(WorldPosition from, WorldPosition to, int tiles)
    {
        long dx = to.X - from.X;
        long dy = to.Y - from.Y;
        var reach = ((long)tiles * WorldUnits.PerTile) + HitRadius;
        return (dx * dx) + (dy * dy) <= reach * reach;
    }

    private static Position Face(World world, EntityHandle caster, EntityHandle target)
    {
        var position = world.Read<Position>(caster);
        if (target.IsNone || target == caster)
        {
            return position;
        }

        var aim = world.Read<Position>(target).World;
        var facing = Heading.FromVector(aim.X - position.World.X, aim.Y - position.World.Y).Facing;
        if (facing != Direction.None && facing != position.Facing)
        {
            position = position with { Facing = facing };
            using var write = world.Write<Position>(caster);
            write.Value = position;
        }

        return position;
    }

    private void ContinueCasts(in SystemContext context, World world)
    {
        foreach (var caster in world.Query<Casting>())
        {
            var casting = world.Read<Casting>(caster);
            if (!casting.IsCasting)
            {
                continue;
            }

            if (
                !context.Content.Definitions.Spells.TryGet(casting.Spell, out var spell)
                || Broken(context, world, caster, casting, spell)
            )
            {
                Stop(world, caster);
                context.Events?.Emit(
                    new ToZone<SpellEvent>(
                        new SpellEvent(
                            caster,
                            casting.Target,
                            casting.Spell,
                            SpellEventKind.Interrupted,
                            context.Tick.Tick
                        )
                    )
                );
                continue;
            }

            if (context.Tick.Tick.Value < casting.FinishTick)
            {
                continue;
            }

            Stop(world, caster);
            var target = casting.Target;

            // The target may have left and the mana may be gone: the same checks as at the start.
            if (Check(context, world, caster, spell, ref target, 0, out var reason))
            {
                Finish(context, world, caster, spell, target);
            }
            else
            {
                context.Events?.Emit(new CommandRejectedEvent(caster, 0, reason, context.Tick.Tick));
                context.Events?.Emit(
                    new ToZone<SpellEvent>(
                        new SpellEvent(
                            caster,
                            casting.Target,
                            casting.Spell,
                            SpellEventKind.Interrupted,
                            context.Tick.Tick
                        )
                    )
                );
            }
        }
    }

    private static bool Broken(
        in SystemContext context,
        World world,
        EntityHandle caster,
        in Casting casting,
        SpellDefinition spell
    )
    {
        if (!world.Has<VitalPools>(caster) || world.Read<VitalPools>(caster).IsDead || !world.Has<Position>(caster))
        {
            return true;
        }

        if (StatusRules.HasRestriction(context.Content, world, caster, StatusRestriction.CannotCast))
        {
            return true;
        }

        var position = world.Read<Position>(caster).World;
        // A monster may still be finishing a step; its brain holds it still afterwards.
        if (
            !spell.MoveWhileCasting
            && !world.Has<NpcState>(caster)
            && (position.X != casting.StartX || position.Y != casting.StartY)
        )
        {
            return true;
        }

        return spell.InterruptedByDamage
            && world.Has<AttackState>(caster)
            && world.Read<AttackState>(caster).LastHitTick > casting.StartTick;
    }

    private static void Stop(World world, EntityHandle caster)
    {
        using var write = world.Write<Casting>(caster);
        write.Value = write.Value.Stop();
    }

    /// <summary>Takes the cost, starts the cooldown and sends the spell out.</summary>
    private void Finish(
        in SystemContext context,
        World world,
        EntityHandle caster,
        SpellDefinition spell,
        EntityHandle target
    )
    {
        var tick = context.Tick.Tick.Value;
        Pay(context, world, caster, spell);
        StartCooldown(context, world, caster, spell, tick + spell.CooldownTicks);
        var position = Face(world, caster, target);
        context.Events?.Emit(
            new ToZone<SpellEvent>(new SpellEvent(caster, target, spell.Id, SpellEventKind.Cast, context.Tick.Tick))
        );
        Enqueue(context, caster, caster, spell.CasterEffects);

        if (spell.Area is { } areaId)
        {
            var anchor = target.IsNone ? position : world.Read<Position>(target);
            var at = new Position(anchor.Map, anchor.World, position.Facing, anchor.Floor);
            context.Commands?.Add(new AreaSpawnRequest(areaId, caster, at.Map, at.World, at.Facing, at.Floor));
            ImpactCues.At(context, spell.ImpactVisual, at.Map, at.World, caster);
            return;
        }

        if (spell.ProjectileSpeed > 0)
        {
            Launch(world, caster, spell, target, position, context.Content.Maps);
            return;
        }

        CollectTargets(context, world, caster, spell, target, position);
        // An area shows once, in its middle; a spell without one shows on each it reaches.
        var area = spell.RadiusTiles > 0 && spell.Target != SpellTarget.Direction;
        if (area)
        {
            var center = target.IsNone ? position.World : world.Read<Position>(target).World;
            ImpactCues.At(context, spell.ImpactVisual, position.Map, center, caster);
        }

        foreach (var hit in _found)
        {
            Enqueue(context, caster, hit, spell.Effects);
            if (!area)
            {
                ImpactCues.On(context, world, spell.ImpactVisual, hit, caster);
            }
        }
    }

    private void Pay(in SystemContext context, World world, EntityHandle caster, SpellDefinition spell)
    {
        if (spell.ManaCost > 0 || spell.HealthCost > 0)
        {
            using var write = world.Write<VitalPools>(caster);
            write.Value = write.Value with
            {
                Mp = write.Value.Mp - spell.ManaCost,
                Hp = write.Value.Hp - spell.HealthCost,
            };
        }

        if (
            spell.CostItem is { } item
            && world.Has<InventoryState>(caster)
            && InventoryOperations.TryRemove(
                context.Content,
                world.Read<InventoryState>(caster),
                item,
                spell.CostItemCount,
                _trades,
                world.Entities.Key(caster),
                out var updated
            ) == InventoryFailure.None
        )
        {
            using var write = world.Write<InventoryState>(caster);
            write.Value = updated;
        }
    }

    private static void StartCooldown(
        in SystemContext context,
        World world,
        EntityHandle caster,
        SpellDefinition spell,
        long readyAt
    )
    {
        var book = world.Read<Spellbook>(caster);
        var changed = book;
        var slots = book.Slots;
        for (var index = 0; index < slots.Length; index++)
        {
            var slot = slots[index];
            if (slot.IsEmpty)
            {
                continue;
            }

            var shares =
                slot.Spell == spell.Id
                || (
                    spell.CooldownGroup.Length > 0
                    && context.Content.Definitions.Spells.TryGet(slot.Spell, out var other)
                    && other.CooldownGroup == spell.CooldownGroup
                );
            if (shares && slot.ReadyAtTick.Value < readyAt)
            {
                changed = changed.WithSlot(index, slot with { ReadyAtTick = new Core.Time.Tick(readyAt) });
            }
        }

        if (!changed.Equals(book))
        {
            using var write = world.Write<Spellbook>(caster);
            write.Value = changed;
        }
    }

    private static void Enqueue(
        in SystemContext context,
        EntityHandle caster,
        EntityHandle target,
        System.Collections.Immutable.ImmutableArray<Effect> effects
    )
    {
        if (context.Commands is not { } commands || effects.IsDefaultOrEmpty)
        {
            return;
        }

        foreach (var effect in effects)
        {
            commands.Add(new EffectRequest(caster, target, effect));
        }
    }

    /// <summary>Fills <see cref="_found"/> with everyone an instant spell affects, nearest first.</summary>
    private void CollectTargets(
        in SystemContext context,
        World world,
        EntityHandle caster,
        SpellDefinition spell,
        EntityHandle target,
        in Position position
    )
    {
        _found.Clear();
        switch (spell.Target)
        {
            case SpellTarget.Direction:
                var (stepX, stepY) = Vector(position.Facing);
                for (var tiles = 1; tiles <= spell.RangeTiles; tiles++)
                {
                    var point = new WorldPosition(
                        position.World.X + (stepX * tiles * WorldUnits.PerTile),
                        position.World.Y + (stepY * tiles * WorldUnits.PerTile)
                    );
                    if (position.Floor == Floors.Ground && _collision!.IsBlocked(position.Map, point.ToTile()))
                    {
                        break;
                    }

                    Gather(
                        context,
                        world,
                        caster,
                        new Position(position.Map, point, Direction.None, position.Floor),
                        HitRadius,
                        hostile: true
                    );
                }

                break;

            case SpellTarget.Self when spell.RadiusTiles == 0:
                _found.Add(caster);
                break;

            case SpellTarget.Enemy when spell.RadiusTiles == 0:
                if (!target.IsNone)
                {
                    _found.Add(target);
                }

                break;

            case SpellTarget.Ally when spell.RadiusTiles == 0:
                _found.Add(target.IsNone ? caster : target);
                break;

            default:
                var center = target.IsNone ? position : world.Read<Position>(target);
                Gather(
                    context,
                    world,
                    caster,
                    center,
                    (spell.RadiusTiles * WorldUnits.PerTile) + HitRadius,
                    hostile: spell.Target == SpellTarget.Enemy
                );
                break;
        }

        if (spell.MaxTargets > 0 && _found.Count > spell.MaxTargets)
        {
            _found.RemoveRange(spell.MaxTargets, _found.Count - spell.MaxTargets);
        }
    }

    /// <summary>Appends the opponents or allies around a point to <see cref="_found"/>, nearest first.</summary>
    private void Gather(
        in SystemContext context,
        World world,
        EntityHandle caster,
        Position at,
        int radius,
        bool hostile
    )
    {
        var map = at.Map;
        var center = at.World;
        var first = _found.Count;
        var distances = new List<(long Distance, EntityHandle Handle)>();
        foreach (var other in world.Query<Position, VitalPools>())
        {
            var position = world.Read<Position>(other);
            if (position.Map != map || world.Read<VitalPools>(other).IsDead || _found.Contains(other))
            {
                continue;
            }

            long dx = position.World.X - center.X;
            long dy = position.World.Y - center.Y;
            var distance = (dx * dx) + (dy * dy);
            if (
                distance > (long)radius * radius
                || !(
                    hostile ? IsOpponent(context, world, caster, other) : IsAlly(world, caster, other, wholeParty: true)
                )
                || !AttackGeometry.HasLineOfSight(_collision!, at, position)
            )
            {
                continue;
            }

            distances.Add((distance, other));
        }

        distances.Sort(
            static (a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Handle.CompareTo(b.Handle)
        );
        foreach (var (_, handle) in distances)
        {
            _found.Insert(first++, handle);
        }
    }

    private bool IsOpponent(in SystemContext context, World world, EntityHandle caster, EntityHandle other)
    {
        if (
            other == caster
            || StatusRules.HasRestriction(context.Content, world, other, StatusRestriction.Untargetable)
        )
        {
            return false;
        }

        if (world.Has<NpcState>(caster))
        {
            return world.Has<PlayerProfile>(other);
        }

        return world.Has<NpcState>(other)
            || (
                world.Has<PlayerProfile>(other)
                && FightRules.MayHurt(context.Content, world, context.Tick, caster, other, _parties, out _)
            );
    }

    /// <summary>Monsters help monsters; players help any player they choose, and their party in an area.</summary>
    private bool IsAlly(World world, EntityHandle caster, EntityHandle other, bool wholeParty)
    {
        if (other == caster)
        {
            return true;
        }

        if (world.Has<NpcState>(caster))
        {
            return world.Has<NpcState>(other);
        }

        return world.Has<PlayerProfile>(other) && (!wholeParty || InParty(world, caster, other));
    }

    private bool InParty(World world, EntityHandle left, EntityHandle right)
    {
        if (_parties is null || !_parties.TryGetParty(world.Entities.Key(left), out var party))
        {
            return false;
        }

        var other = world.Entities.Key(right);
        for (var index = 0; index < party.MemberCount; index++)
        {
            if (party.MemberAt(index).Equals(other))
            {
                return true;
            }
        }

        return false;
    }

    private static (int X, int Y) Vector(Direction facing) =>
        facing switch
        {
            Direction.Up => (0, -1),
            Direction.Left => (-1, 0),
            Direction.Right => (1, 0),
            _ => (0, 1),
        };

    private static void Launch(
        World world,
        EntityHandle caster,
        SpellDefinition spell,
        EntityHandle target,
        in Position position,
        MapCatalog maps
    )
    {
        var casting = world.Read<Casting>(caster);
        var free = casting.FreeProjectile();
        if (free < 0)
        {
            return;
        }

        var (x, y) = target.IsNone
            ? Vector(position.Facing)
            : (
                world.Read<Position>(target).World.X - position.World.X,
                world.Read<Position>(target).World.Y - position.World.Y
            );
        var (velocityX, velocityY) = Velocity(x, y, spell.ProjectileSpeed);
        using var write = world.Write<Casting>(caster);
        write.Value = casting.WithProjectile(
            free,
            new Projectile(
                spell.Id.Value,
                spell.ProjectileHoming ? target : EntityHandle.None,
                position.World.X,
                position.World.Y,
                velocityX,
                velocityY,
                spell.RangeTiles * WorldUnits.PerTile,
                (short)Math.Min(1 + spell.ProjectilePierce, short.MaxValue),
                (short)
                    Floors.OfShot(
                        maps,
                        position,
                        target.IsNone ? null : world.Read<Position>(target),
                        velocityX,
                        velocityY
                    ),
                EntityHandle.None,
                position.Map
            )
        );
    }

    private static (int X, int Y) Velocity(long x, long y, int speed)
    {
        var length = IntegerMath.Sqrt((x * x) + (y * y));
        return length == 0 ? (0, speed) : ((int)(x * speed / length), (int)(y * speed / length));
    }

    private void MoveProjectiles(in SystemContext context, World world)
    {
        foreach (var caster in world.Query<Casting, Position>())
        {
            var casting = world.Read<Casting>(caster);
            var changed = false;
            for (var index = 0; index < Casting.ProjectileCapacity; index++)
            {
                var shot = casting.Projectiles[index];
                // Weapon and NPC shots belong to the combat system.
                if (
                    shot.IsEmpty
                    || context.Content.Definitions.Items.TryGet(new ContentId<ItemDefinition>(shot.Source), out _)
                    || context.Content.Definitions.Npcs.TryGet(new ContentId<NpcDefinition>(shot.Source), out _)
                )
                {
                    continue;
                }

                casting = casting.WithProjectile(index, Fly(context, world, caster, shot));
                changed = true;
            }

            if (changed)
            {
                using var write = world.Write<Casting>(caster);
                write.Value = casting;
            }
        }
    }

    /// <summary>Moves one projectile for one tick; returns an empty one when it is spent.</summary>
    private Projectile Fly(in SystemContext context, World world, EntityHandle caster, Projectile shot)
    {
        if (!context.Content.Definitions.Spells.TryGet(new ContentId<SpellDefinition>(shot.Source), out var spell))
        {
            return default;
        }

        // Fight rules compare the two characters, so a shot ends when its caster leaves the map.
        var map = shot.Map;
        if (world.Read<Position>(caster).Map != map)
        {
            return default;
        }

        if (
            !shot.Target.IsNone
            && world.Entities.IsAlive(shot.Target)
            && world.Has<Position>(shot.Target)
            && world.Read<Position>(shot.Target) is var chased
            && chased.Map == map
        )
        {
            var (x, y) = Velocity(chased.World.X - shot.X, chased.World.Y - shot.Y, spell.ProjectileSpeed);
            shot = shot with { VelocityX = x, VelocityY = y };
        }

        var speed = spell.ProjectileSpeed;
        for (var travelled = 0; travelled < speed && shot.Remaining > 0; )
        {
            var length = Math.Min(Step, Math.Min(speed - travelled, shot.Remaining));
            travelled += length;
            var next = new WorldPosition(
                shot.X + (shot.VelocityX * length / speed),
                shot.Y + (shot.VelocityY * length / speed)
            );
            if (
                shot.Floor == Floors.Ground
                    ? _collision!.IsBlocked(map, next.ToTile())
                    : !_collision!.IsInBounds(map, next.ToTile())
            )
            {
                Burst(
                    context,
                    world,
                    caster,
                    spell,
                    new Position(map, new WorldPosition(shot.X, shot.Y), Direction.None, shot.Floor)
                );
                return default;
            }

            shot = shot with { X = next.X, Y = next.Y, Remaining = shot.Remaining - length };
            _found.Clear();
            Gather(
                context,
                world,
                caster,
                new Position(map, next, Direction.None, shot.Floor),
                HitRadius,
                hostile: true
            );
            _found.Remove(shot.LastHit);
            if (_found.Count == 0)
            {
                continue;
            }

            var struck = _found[0];
            if (spell.RadiusTiles > 0)
            {
                Burst(context, world, caster, spell, new Position(map, next, Direction.None, shot.Floor));
                return default;
            }

            Enqueue(context, caster, struck, spell.Effects);
            ImpactCues.On(context, world, spell.ImpactVisual, struck, caster);
            shot = shot with { Hits = (short)(shot.Hits - 1), LastHit = struck };
            if (shot.Hits <= 0)
            {
                return default;
            }
        }

        if (shot.Remaining > 0)
        {
            return shot;
        }

        Burst(
            context,
            world,
            caster,
            spell,
            new Position(map, new WorldPosition(shot.X, shot.Y), Direction.None, shot.Floor)
        );
        return default;
    }

    /// <summary>Where a shot ends: shows it, and explodes when the spell has a radius.</summary>
    private void Burst(
        in SystemContext context,
        World world,
        EntityHandle caster,
        SpellDefinition spell,
        in Position at
    )
    {
        ImpactCues.At(context, spell.ImpactVisual, at.Map, at.World, caster);
        if (spell.RadiusTiles <= 0)
        {
            return;
        }

        _found.Clear();
        Gather(context, world, caster, at, (spell.RadiusTiles * WorldUnits.PerTile) + HitRadius, hostile: true);
        var count = spell.MaxTargets > 0 ? Math.Min(spell.MaxTargets, _found.Count) : _found.Count;
        for (var index = 0; index < count; index++)
        {
            Enqueue(context, caster, _found[index], spell.Effects);
        }
    }

    /// <summary>A monster casts the first of its spells that is ready and can reach what it is chasing.</summary>
    private void NpcCasts(in SystemContext context, World world)
    {
        foreach (var npc in world.Query<NpcState, Casting>())
        {
            var state = world.Read<NpcState>(npc);
            if (
                world.Read<Casting>(npc).IsCasting
                || !context.Content.Definitions.Npcs.TryGet(state.Definition, out var definition)
                || (state.Target.IsNone && definition.Rules.IsEmpty)
            )
            {
                continue;
            }

            // An NPC with its own rules casts only what the rule being followed asks for.
            if (!definition.Rules.IsEmpty)
            {
                CastAsRuled(context, world, npc, definition);
                continue;
            }

            foreach (var id in definition.Spells)
            {
                // A self or ally spell is used to recover, not the moment a fight starts.
                if (
                    !context.Content.Definitions.Spells.TryGet(id, out var spell)
                    || (spell.Target == SpellTarget.Ally && !IsHurt(world, npc))
                    || (
                        spell.Target is SpellTarget.Enemy or SpellTarget.Direction
                        && !Reaches(world, npc, state.Target, spell)
                    )
                )
                {
                    continue;
                }

                var target = spell.Target == SpellTarget.Ally ? npc : state.Target;
                if (TryStart(context, world, npc, spell, target, 0, out _))
                {
                    break;
                }
            }
        }
    }

    private void CastAsRuled(in SystemContext context, World world, EntityHandle npc, NpcDefinition definition)
    {
        if (!world.Has<NpcMind>(npc))
        {
            return;
        }

        var mind = world.Read<NpcMind>(npc);
        if (
            mind.Spell.IsEmpty
            || mind.Rule < 0
            || mind.Rule >= definition.Rules.Length
            || !world.Entities.IsAlive(mind.SpellTarget)
            || !context.Content.Definitions.Spells.TryGet(mind.Spell, out var spell)
        )
        {
            return;
        }

        if (!TryStart(context, world, npc, spell, mind.SpellTarget, 0, out _))
        {
            // Whatever stands in the way, the rules below get their turn for a while.
            if (!world.Read<Casting>(npc).IsCasting)
            {
                using var failed = world.Write<NpcMind>(npc);
                failed.Value = mind.Following(mind.Rule, default, EntityHandle.None)
                    .Resting(mind.Rule, context.Tick.Tick.Value + context.Tick.Rate.Hertz);
            }

            return;
        }

        NpcSpeech.Say(context, npc, definition.Rules[mind.Rule].Text);
        var rest = (long)definition.Rules[mind.Rule].CooldownSeconds * context.Tick.Rate.Hertz;
        using var write = world.Write<NpcMind>(npc);
        write.Value = mind.Following(mind.Rule, default, EntityHandle.None)
            .Resting(mind.Rule, context.Tick.Tick.Value + rest);
    }

    private static bool IsHurt(World world, EntityHandle entity) =>
        world.Has<VitalPools>(entity) && world.Read<VitalPools>(entity) is var vitals && vitals.Hp * 2 <= vitals.MaxHp;

    private bool Reaches(World world, EntityHandle caster, EntityHandle target, SpellDefinition spell)
    {
        if (!world.Entities.IsAlive(target) || !world.Has<Position>(target))
        {
            return false;
        }

        var from = world.Read<Position>(caster);
        var to = world.Read<Position>(target);
        if (from.Map != to.Map || !Floors.Meet(_collision!.Maps, from, to))
        {
            return false;
        }

        if (spell.Target == SpellTarget.Direction)
        {
            // Only straight down a row or column is worth firing.
            var (dx, dy) = (to.World.X - from.World.X, to.World.Y - from.World.Y);
            var (x, y) = Vector(Heading.FromVector(dx, dy).Facing);
            return Math.Abs((x * dy) - (y * dx)) <= HitRadius && Within(from.World, to.World, spell.RangeTiles);
        }

        return Within(from.World, to.World, spell.RangeTiles > 0 ? spell.RangeTiles : spell.RadiusTiles);
    }

    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
