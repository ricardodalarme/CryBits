using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Summons;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Ai;

/// <summary>
/// Chooses where each NPC walks: toward its target, away from it, or around at random.
/// </summary>
/// <remarks>
/// An NPC that can walk straight to its goal does. Otherwise it searches the tile grid and walks to the
/// farthest point of that path it can reach in a straight line. Searches are limited per tick and
/// spread over <see cref="ReplanInterval"/> ticks. Chasers head for different points around their
/// target, chosen by handle index, so they do not stand on one spot.
/// </remarks>
[System(
    Name = "rpg.npc_brain",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(Position),
        typeof(MovementState),
        typeof(VitalPools),
        typeof(NpcState),
        typeof(Aggro),
        typeof(PathFollow),
        typeof(ZoneTransfer),
        typeof(Casting),
        typeof(NpcMind),
        typeof(Spawn),
        typeof(Spellbook),
        typeof(ActiveStatuses),
        typeof(SummonState),
        typeof(AttackState),
    ],
    Writes = [typeof(NpcState), typeof(PathFollow), typeof(NpcMind), typeof(VitalPools)],
    RunsAfter = ["rpg.aggro"],
    RunsBefore = ["rpg.movement"],
    Cadence = 1
)]
public sealed class NpcBrainSystem : IDescribedSystem
{
    /// <summary>The farthest tile offset a wander goal is chosen at.</summary>
    public const int WanderRadiusTiles = 3;

    /// <summary>How far a fleeing NPC tries to get, in tiles.</summary>
    public const int FleeDistanceTiles = 4;

    /// <summary>The largest number of path searches one tick may run.</summary>
    public const int MaxSearchesPerTick = 8;

    /// <summary>How often a walking NPC searches again, in ticks.</summary>
    public const int ReplanInterval = 6;

    /// <summary>How often an NPC whose last search failed tries again, in ticks.</summary>
    public const int FailedPlanRetryInterval = 30;

    /// <summary>How far a hurt ally is noticed, in tiles.</summary>
    public const int AllyRadiusTiles = 8;

    /// <summary>How far from its target's centre a chaser stands, in world units.</summary>
    public const int ChaseSpacing = 800;

    // Keep fallback chase slots well apart from slots already taken this tick, so blocked spots
    // do not collapse several chasers onto one boundary angle.
    private const int ChaseSlotSeparation = 4;

    private readonly List<SlotMask> _slotMasks = [];

    private MapCatalogCollision? _collision;
    private MapCatalogCollision? _sight;
    private ContentSnapshot? _collisionContent;
    private readonly IPartyQuery? _parties;
    private readonly PlaceRegistry _places;
    private long _tick;

    /// <summary>Initializes the brain system.</summary>
    /// <param name="parties">The parties used by the PvP rules of summoned creatures, or <see langword="null"/>.</param>
    /// <param name="places">The registered places used to check whether a target is protected while busy.</param>
    public NpcBrainSystem(IPartyQuery? parties = null, PlaceRegistry? places = null)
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
            .WithAdditionalAccess(_places.SessionComponents, []);

    /// <summary>Rejects a heading count the 64-bit chase slot mask cannot represent.</summary>
    static NpcBrainSystem()
    {
        if (Heading.Count > System.Numerics.BitOperations.Log2(ulong.MaxValue) + 1)
        {
            throw new InvalidOperationException(
                "The chase slot mask stores one bit per heading and requires Heading.Count <= 64."
            );
        }
    }

    /// <summary>Gets the number of path searches the last tick ran.</summary>
    public int LastSearchCount { get; private set; }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var random = context.Random.For(context.Tick.Tick, RandomStream.Ai);
        if (!ReferenceEquals(_collisionContent, context.Content))
        {
            _collisionContent = context.Content;
            // NPCs walk the ground only, so their paths go around stairs.
            _collision = new MapCatalogCollision(context.Content.Maps, groundOnly: true);
            _sight = new MapCatalogCollision(context.Content.Maps);
        }

        LastSearchCount = 0;
        _tick = context.Tick.Tick.Value;
        _slotMasks.Clear();

        foreach (var handle in world.Query<NpcState, Position>())
        {
            if (
                !world.Has<MovementState>(handle)
                || !world.Has<PathFollow>(handle)
                || (world.Has<VitalPools>(handle) && world.Read<VitalPools>(handle).IsDead)
            )
            {
                continue;
            }

            var npc = world.Read<NpcState>(handle);
            if (npc.RespawnTick != 0 || !context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition))
            {
                continue;
            }

            var casting =
                world.Components.TryGet<Casting>(out _)
                && world.Has<Casting>(handle)
                && world.Read<Casting>(handle).IsCasting;
            var position = world.Read<Position>(handle);
            if (world.Components.TryGet<SummonState>(out _) && world.Has<SummonState>(handle))
            {
                StepSummon(context, world, handle, npc, definition, position);
                continue;
            }

            var mind = world.Has<NpcMind>(handle) ? world.Read<NpcMind>(handle) : NpcMind.Empty;

            if (mind.Returning)
            {
                Aim(world, handle, npc, EntityHandle.None);
                GoHome(
                    context,
                    world,
                    handle,
                    position,
                    definition,
                    (context.Tick.Tick.Value + handle.Index) % ReplanInterval == 0
                );
                continue;
            }

            var focus = ResolveFocus(world, handle);
            var rules = BehaviorRules.Of(definition);
            var chosen = Choose(context, world, handle, rules, mind, focus, position, ref random);
            if (
                definition.Rules.IsEmpty
                && chosen.Rule >= 0
                && rules[chosen.Rule].Do is BehaviorDo.Attack or BehaviorDo.KeepDistance or BehaviorDo.CastSpell
            )
            {
                chosen = ChooseFreeSpell(context, world, handle, definition, focus, chosen);
            }

            Remember(world, handle, chosen);

            var does = chosen.Rule < 0 ? (BehaviorDo?)null : rules[chosen.Rule].Do;
            var fights = does is BehaviorDo.Attack or BehaviorDo.KeepDistance or BehaviorDo.CastSpell;
            Aim(world, handle, npc, fights ? focus : EntityHandle.None);

            // A monster stands still while it prepares a spell.
            if (casting)
            {
                ClearPath(world, handle);
                continue;
            }

            if (definition.MovementSpeed <= 0)
            {
                continue;
            }

            var due = (context.Tick.Tick.Value + handle.Index) % ReplanInterval == 0;
            if (focus.IsNone && Travels(context, world, handle, position, does))
            {
                GoHome(context, world, handle, position, definition, due);
                continue;
            }

            switch (does)
            {
                case BehaviorDo.Attack:
                    Chase(world, handle, position, focus, definition, due);
                    break;

                case BehaviorDo.KeepDistance:
                    KeepAway(world, handle, position, focus, definition, rules[chosen.Rule].Amount, due);
                    break;

                case BehaviorDo.Flee:
                    Flee(world, handle, position, focus, definition, due);
                    break;

                case BehaviorDo.CastSpell:
                    // Walks into range while the spell cannot reach yet.
                    if (chosen.Spell.IsEmpty)
                    {
                        Chase(world, handle, position, focus, definition, due);
                    }
                    else
                    {
                        ClearPath(world, handle);
                    }

                    break;

                case BehaviorDo.Wander:
                    if (!world.Read<PathFollow>(handle).Active && random.NextInt32(60) == 0)
                    {
                        var goal = new TilePosition(
                            position.Tile.X + random.NextInt32((2 * WanderRadiusTiles) + 1) - WanderRadiusTiles,
                            position.Tile.Y + random.NextInt32((2 * WanderRadiusTiles) + 1) - WanderRadiusTiles
                        );
                        Steer(world, handle, position, goal.ToWorldCenter(), definition, due: true);
                    }

                    break;

                case BehaviorDo.GoHome:
                    GoHome(context, world, handle, position, definition, due);
                    break;

                case BehaviorDo.StandStill:
                case BehaviorDo.HealAlly:
                    ClearPath(world, handle);
                    break;

                default:
                    // No rule fits: whoever was walking finishes its step and stops.
                    break;
            }
        }
    }

    private void StepSummon(
        in SystemContext context,
        World world,
        EntityHandle handle,
        in NpcState npc,
        NpcDefinition template,
        in Position position
    )
    {
        var state = world.Read<SummonState>(handle);
        if (
            !SummonRules.IsActive(world, handle, state, context.Tick.Tick.Value)
            || !context.Content.Definitions.Summons.TryGet(state.Definition, out var definition)
        )
        {
            Aim(world, handle, npc, EntityHandle.None);
            ClearPath(world, handle);
            return;
        }

        var target = SummonTarget(context, world, handle, state, definition, template, position);
        Aim(world, handle, npc, target);
        if (definition.Order == SummonOrder.Stay || template.MovementSpeed <= 0)
        {
            ClearPath(world, handle);
            return;
        }

        var due = (context.Tick.Tick.Value + handle.Index) % ReplanInterval == 0;
        if (!target.IsNone)
        {
            Chase(world, handle, position, target, template, due);
            return;
        }

        var owner = state.Owner;
        if (!world.Has<Position>(owner) || world.Read<Position>(owner).Map != position.Map)
        {
            ClearPath(world, handle);
            return;
        }

        const long FollowDistance = 2 * WorldUnits.PerTile;
        if (position.World.DistanceSquared(world.Read<Position>(owner).World) <= FollowDistance * FollowDistance)
        {
            ClearPath(world, handle);
            return;
        }

        Chase(world, handle, position, owner, template, due);
    }

    private EntityHandle SummonTarget(
        in SystemContext context,
        World world,
        EntityHandle handle,
        in SummonState state,
        SummonDefinition definition,
        NpcDefinition template,
        in Position position
    )
    {
        var owner = state.Owner;
        if (definition.AttacksOwnerTarget)
        {
            var ownerTarget = EntityHandle.None;
            if (world.Has<AttackState>(owner))
            {
                ownerTarget = world.Read<AttackState>(owner).Target;
            }

            if (ownerTarget.IsNone && world.Has<NpcState>(owner))
            {
                ownerTarget = world.Read<NpcState>(owner).Target;
            }

            if (SummonCanAttack(context, world, handle, owner, ownerTarget, position))
            {
                return ownerTarget;
            }
        }

        if (world.Has<NpcMind>(handle))
        {
            var found = EntityHandle.None;
            var most = 0;
            foreach (var entry in world.Read<NpcMind>(handle).Threat)
            {
                if (
                    entry.Foe.IsNone
                    || !SummonCanAttack(context, world, handle, owner, entry.Foe, position)
                    || (entry.Amount < most)
                    || (entry.Amount == most && !found.IsNone && entry.Foe.Index >= found.Index)
                )
                {
                    continue;
                }

                (found, most) = (entry.Foe, entry.Amount);
            }

            if (!found.IsNone)
            {
                return found;
            }
        }

        if (template.Enemies.IsDefaultOrEmpty && template.Faction.Length == 0)
        {
            return EntityHandle.None;
        }

        var reach = template.AggroRangeTiles > 0 ? template.AggroRangeTiles : 4;
        var best = EntityHandle.None;
        var bestDistance = long.MaxValue;
        foreach (var other in world.Query<NpcState, Position>())
        {
            if (
                other == handle
                || world.Read<NpcState>(other).RespawnTick != 0
                || !Factions.Hostile(context.Content, world, handle, other)
            )
            {
                continue;
            }

            var at = world.Read<Position>(other);
            if (
                at.Map != position.Map
                || !Floors.Meet(context.Content.Maps, position, at)
                || !SummonCanAttack(context, world, handle, owner, other, position)
            )
            {
                continue;
            }

            var distance = Math.Max(
                Math.Abs((long)position.Tile.X - at.Tile.X),
                Math.Abs((long)position.Tile.Y - at.Tile.Y)
            );
            if (
                distance <= reach
                && (distance < bestDistance || (distance == bestDistance && other.Index < best.Index))
            )
            {
                (best, bestDistance) = (other, distance);
            }
        }

        return best;
    }

    private bool SummonCanAttack(
        in SystemContext context,
        World world,
        EntityHandle handle,
        EntityHandle owner,
        EntityHandle target,
        in Position position
    )
    {
        if (
            target.IsNone
            || target == handle
            || target == owner
            || !world.Entities.IsAlive(target)
            || !world.Has<Position>(target)
            || !world.Has<VitalPools>(target)
            || world.Read<VitalPools>(target).IsDead
        )
        {
            return false;
        }

        var at = world.Read<Position>(target);
        return at.Map == position.Map
            && Floors.Meet(context.Content.Maps, position, at)
            && Targeting.MayHarm(
                context.Content,
                world,
                context.Tick,
                owner,
                target,
                _parties,
                HarmRule.FightRulesOnly,
                out _,
                _places
            );
    }

    /// <summary>The rule an NPC follows this tick and the spell it asks for.</summary>
    private readonly record struct Choice(int Rule, ContentId<SpellDefinition> Spell, EntityHandle SpellTarget)
    {
        public static Choice None => new(-1, default, EntityHandle.None);
    }

    /// <summary>Reads the rules in order; the first that fits and can be done wins.</summary>
    private Choice Choose(
        in SystemContext context,
        World world,
        EntityHandle handle,
        ImmutableArray<BehaviorRule> rules,
        in NpcMind mind,
        EntityHandle focus,
        in Position position,
        ref DeterministicRandom random
    )
    {
        var tick = context.Tick.Tick.Value;
        var far =
            !focus.IsNone && world.Has<Position>(focus) && world.Read<Position>(focus).Map == position.Map
                ? TileDistance(position.Tile, world.Read<Position>(focus).Tile)
                : -1;

        for (var index = 0; index < rules.Length && index < BehaviorRule.MaxRules; index++)
        {
            var rule = rules[index];
            if (mind.ReadyAt(index) > tick)
            {
                continue;
            }

            var ally = EntityHandle.None;
            var fits = rule.When switch
            {
                BehaviorWhen.Always => true,
                BehaviorWhen.Fighting => !focus.IsNone,
                BehaviorWhen.Calm => focus.IsNone,
                BehaviorWhen.HealthBelow => IsBelow(world, handle, rule.Value),
                BehaviorWhen.TargetWithin => far >= 0 && far <= rule.Value,
                BehaviorWhen.TargetBeyond => far > rule.Value,
                BehaviorWhen.AllyHurt => !(
                    ally = HurtAlly(context.Content, world, handle, position, rule.Value)
                ).IsNone,
                // Rolled once a second, so the value reads as a chance per second.
                BehaviorWhen.Chance => (tick + handle.Index) % context.Tick.Rate.Hertz == 0
                    && random.NextInt32(100) < rule.Value,
                BehaviorWhen.ByDay => context.Content.Rules.Clock.Runs && !IsNight(context),
                BehaviorWhen.ByNight => context.Content.Rules.Clock.Runs && IsNight(context),
                _ => false,
            };
            if (!fits)
            {
                continue;
            }

            switch (rule.Do)
            {
                case BehaviorDo.Attack or BehaviorDo.KeepDistance or BehaviorDo.Flee when focus.IsNone:
                    continue;

                case BehaviorDo.CallForHelp:
                    if (!focus.IsNone)
                    {
                        CallForHelp(context, world, handle, position, focus, rule, index);
                    }

                    continue;

                case BehaviorDo.Summon:
                    if (
                        !focus.IsNone
                        && rule.Npc is { } helper
                        && Spawning.NpcKit.Helpers(world, helper, position.Map) < rule.Amount
                    )
                    {
                        // The spawn system sees the wait that started this tick and brings the helpers.
                        Rest(context, world, handle, rule, index);
                    }

                    continue;

                case BehaviorDo.Say:
                    NpcSpeech.Say(context, handle, rule.Text);
                    Rest(context, world, handle, rule, index);
                    continue;

                case BehaviorDo.Recover:
                    Recover(world, handle);
                    continue;

                case BehaviorDo.CastSpell:
                case BehaviorDo.HealAlly:
                {
                    var target = rule.Do == BehaviorDo.HealAlly ? ally : focus;
                    if (rule.Spell is not { } id || !context.Content.Definitions.Spells.TryGet(id, out var spell))
                    {
                        continue;
                    }

                    if (
                        spell.Target == SpellTarget.Self
                        || (rule.Do == BehaviorDo.CastSpell && spell.Target == SpellTarget.Ally)
                    )
                    {
                        target = handle;
                    }

                    if (
                        target.IsNone
                        || !IsReady(world, handle, spell, tick)
                        || StatusRules.HasRestriction(context.Content, world, handle, StatusRestriction.CannotCast)
                    )
                    {
                        continue;
                    }

                    var reaches =
                        target == handle || Targeting.CanReach(_sight!, position, world.Read<Position>(target), spell);
                    if (reaches)
                    {
                        return new Choice(index, id, target);
                    }

                    if (rule.Do == BehaviorDo.HealAlly)
                    {
                        continue;
                    }

                    return new Choice(index, default, EntityHandle.None);
                }

                default:
                    return new Choice(index, default, EntityHandle.None);
            }
        }

        return Choice.None;
    }

    // A monster without authored rules casts the first of its own spells that is ready and reaches.
    private Choice ChooseFreeSpell(
        in SystemContext context,
        World world,
        EntityHandle handle,
        NpcDefinition definition,
        EntityHandle focus,
        in Choice chosen
    )
    {
        var none = chosen with { Spell = default, SpellTarget = EntityHandle.None };
        if (
            definition.Spells.IsDefaultOrEmpty
            || focus.IsNone
            || !world.Has<Casting>(handle)
            || !world.Has<NpcMind>(handle)
            || StatusRules.HasRestriction(context.Content, world, handle, StatusRestriction.CannotCast)
        )
        {
            return none;
        }

        var tick = context.Tick.Tick.Value;
        foreach (var id in definition.Spells)
        {
            if (
                !context.Content.Definitions.Spells.TryGet(id, out var spell)
                || (spell.Target == SpellTarget.Ally && !IsHurt(world, handle))
                || (spell.Target is SpellTarget.Enemy or SpellTarget.Direction && !Reaches(world, handle, focus, spell))
                || !IsReady(world, handle, spell, tick)
            )
            {
                continue;
            }

            return chosen with
            {
                Spell = id,
                SpellTarget = spell.Target == SpellTarget.Ally ? handle : focus,
            };
        }

        return none;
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
        if (from.Map != to.Map || !Floors.Meet(_sight!.Maps, from, to))
        {
            return false;
        }

        if (spell.Target == SpellTarget.Direction)
        {
            // Only straight down a row or column is worth firing.
            var (dx, dy) = (to.World.X - from.World.X, to.World.Y - from.World.Y);
            var (x, y) = Targeting.Vector(Heading.FromVector(dx, dy).Facing);
            return Math.Abs((x * dy) - (y * dx)) <= Targeting.HitRadius
                && Targeting.Within(from.World, to.World, spell.RangeTiles);
        }

        return Targeting.Within(from.World, to.World, spell.RangeTiles > 0 ? spell.RangeTiles : spell.RadiusTiles);
    }

    private static bool IsNight(in SystemContext context) =>
        context.Content.Rules.Clock.IsNight(WorldTime.Minute(context));

    private static void Remember(World world, EntityHandle handle, in Choice chosen)
    {
        if (!world.Has<NpcMind>(handle))
        {
            return;
        }

        // Read again: calling for help may have written to it.
        var mind = world.Read<NpcMind>(handle);
        var next = mind.Following(chosen.Rule, chosen.Spell, chosen.SpellTarget);
        if (next != mind)
        {
            using var write = world.Write<NpcMind>(handle);
            write.Value = next;
        }
    }

    private static void Aim(World world, EntityHandle handle, in NpcState npc, EntityHandle target)
    {
        if (npc.Target == target)
        {
            return;
        }

        using var write = world.Write<NpcState>(handle);
        write.Value = npc with { Target = target };
    }

    private static bool IsBelow(World world, EntityHandle handle, int percent)
    {
        if (!world.Has<VitalPools>(handle))
        {
            return false;
        }

        var vitals = world.Read<VitalPools>(handle);
        return !vitals.IsDead && (long)vitals.Hp * 100 < (long)vitals.MaxHp * percent;
    }

    /// <summary>The most hurt NPC near, itself included, whose health is below the percent.</summary>
    private static EntityHandle HurtAlly(
        ContentSnapshot content,
        World world,
        EntityHandle handle,
        in Position position,
        int percent
    )
    {
        var found = EntityHandle.None;
        var lowest = long.MaxValue;
        foreach (var other in world.Query<NpcState, Position>())
        {
            var at = world.Read<Position>(other);
            if (
                at.Map != position.Map
                || TileDistance(position.Tile, at.Tile) > AllyRadiusTiles
                || !IsBelow(world, other, percent)
                || Factions.Hostile(content, world, handle, other)
            )
            {
                continue;
            }

            var vitals = world.Read<VitalPools>(other);
            var share = (long)vitals.Hp * 1000 / Math.Max(1, vitals.MaxHp);
            if (share < lowest)
            {
                (found, lowest) = (other, share);
            }
        }

        return found;
    }

    private static bool IsReady(World world, EntityHandle handle, SpellDefinition spell, long tick)
    {
        if (!world.Has<Spellbook>(handle) || !world.Has<VitalPools>(handle))
        {
            return false;
        }

        var book = world.Read<Spellbook>(handle);
        var slot = book.IndexOf(spell.Id);
        return slot >= 0
            && book.Slots[slot].ReadyAtTick.Value <= tick
            && world.Read<VitalPools>(handle).Mp >= spell.ManaCost
            && (spell.HealthCost <= 0 || world.Read<VitalPools>(handle).Hp > spell.HealthCost);
    }

    /// <summary>Makes idle NPCs of the same kind or faction near angry at the foe.</summary>
    private static void CallForHelp(
        in SystemContext context,
        World world,
        EntityHandle caller,
        in Position position,
        EntityHandle focus,
        BehaviorRule rule,
        int index
    )
    {
        if (!world.Has<NpcMind>(caller))
        {
            return;
        }

        var kind = KindOf(world, caller);
        var faction = Factions.Of(context.Content, world, caller)?.Faction ?? string.Empty;
        foreach (var other in world.Query<NpcState, Position>())
        {
            var at = world.Read<Position>(other);
            if (
                other == caller
                || (
                    KindOf(world, other) != kind
                    && (faction.Length == 0 || Factions.Of(context.Content, world, other)?.Faction != faction)
                )
                || at.Map != position.Map
                || TileDistance(position.Tile, at.Tile) > rule.Amount
                || !world.Has<NpcMind>(other)
            )
            {
                continue;
            }

            var theirs = world.Read<NpcMind>(other);
            if (!theirs.Returning && !HasFoe(theirs))
            {
                using var write = world.Write<NpcMind>(other);
                write.Value = theirs.Angered(focus, 0);
            }
        }

        Rest(context, world, caller, rule, index);
    }

    private static void Rest(in SystemContext context, World world, EntityHandle handle, BehaviorRule rule, int index)
    {
        if (!world.Has<NpcMind>(handle))
        {
            return;
        }

        using var write = world.Write<NpcMind>(handle);
        write.Value = write.Value.Resting(index, Spawning.NpcKit.RestUntil(context, rule));
    }

    private static void Recover(World world, EntityHandle handle)
    {
        if (world.Has<VitalPools>(handle))
        {
            var vitals = world.Read<VitalPools>(handle);
            if (vitals.Hp != vitals.MaxHp || vitals.Mp != vitals.MaxMp)
            {
                using var write = world.Write<VitalPools>(handle);
                write.Value = vitals with { Hp = vitals.MaxHp, Mp = vitals.MaxMp };
            }
        }

        if (world.Has<NpcMind>(handle))
        {
            var mind = world.Read<NpcMind>(handle);
            // Healed with nobody left to fight, the fight is over and so is its list of who took part.
            var rested = HasFoe(mind) ? mind.Rested() : mind.Rested().ForgettingHarmers();
            if (rested != mind)
            {
                using var write = world.Write<NpcMind>(handle);
                write.Value = rested;
            }
        }
    }

    private static bool HasFoe(in NpcMind mind)
    {
        foreach (var entry in mind.Threat)
        {
            if (!entry.Foe.IsNone)
            {
                return true;
            }
        }

        return false;
    }

    // A rare version belongs to the kind it appears in place of.
    private static ContentId<NpcDefinition> KindOf(World world, EntityHandle handle) =>
        world.Has<Spawn>(handle) ? world.Read<Spawn>(handle).Definition : world.Read<NpcState>(handle).Definition;

    private static long TileDistance(TilePosition left, TilePosition right) =>
        Math.Max(Math.Abs((long)left.X - right.X), Math.Abs((long)left.Y - right.Y));

    private void KeepAway(
        World world,
        EntityHandle handle,
        in Position position,
        EntityHandle focus,
        NpcDefinition definition,
        int tiles,
        bool due
    )
    {
        if (!world.Has<Position>(focus) || world.Read<Position>(focus).Map != position.Map)
        {
            ClearPath(world, handle);
            return;
        }

        var target = world.Read<Position>(focus);
        var far = TileDistance(position.Tile, target.Tile);
        if (far < tiles)
        {
            Flee(world, handle, position, focus, definition, due);
        }
        else if (
            far > tiles + 1
            || !IsStraightClear(new MapWalls(_collision!, position.Map), position.World, target.World)
        )
        {
            Chase(world, handle, position, focus, definition, due);
        }
        else
        {
            ClearPath(world, handle);
        }
    }

    // With a night tile, someone calm and idle walks to wherever the hour puts them.
    private static bool Travels(
        in SystemContext context,
        World world,
        EntityHandle handle,
        in Position position,
        BehaviorDo? does
    ) =>
        does is null or BehaviorDo.StandStill or BehaviorDo.Wander
        && NpcHome.Placement(context, world, handle)?.NightPosition is not null
        && (
            does != BehaviorDo.Wander
            || TileDistance(position.Tile, NpcHome.Tile(context, world, handle)) > WanderRadiusTiles
        );

    private void GoHome(
        in SystemContext context,
        World world,
        EntityHandle handle,
        in Position position,
        NpcDefinition definition,
        bool due
    )
    {
        if (definition.MovementSpeed <= 0 || !world.Has<Spawn>(handle))
        {
            ClearPath(world, handle);
            return;
        }

        var spawn = world.Read<Spawn>(handle);
        var home = NpcHome.Tile(context, world, handle).ToWorldCenter();
        if (
            (!spawn.SpawnMap.IsEmpty && spawn.SpawnMap != position.Map)
            || position.World.DistanceSquared(home) <= (long)definition.MovementSpeed * definition.MovementSpeed
        )
        {
            ClearPath(world, handle);
            return;
        }

        Steer(world, handle, position, home, definition, due);
    }

    private static EntityHandle ResolveFocus(World world, EntityHandle handle)
    {
        if (!world.Has<Aggro>(handle))
        {
            return EntityHandle.None;
        }

        var aggro = world.Read<Aggro>(handle);
        if (
            !aggro.HasTarget
            || !world.Entities.IsAlive(aggro.Target)
            || (world.Has<VitalPools>(aggro.Target) && world.Read<VitalPools>(aggro.Target).IsDead)
            || (world.Has<ZoneTransfer>(aggro.Target) && world.Read<ZoneTransfer>(aggro.Target).HasTarget)
        )
        {
            return EntityHandle.None;
        }

        return aggro.Target;
    }

    private void Chase(
        World world,
        EntityHandle handle,
        in Position position,
        EntityHandle focus,
        NpcDefinition definition,
        bool due
    )
    {
        if (focus.IsNone || !world.Has<Position>(focus) || world.Read<Position>(focus).Map != position.Map)
        {
            ClearPath(world, handle);
            return;
        }

        var target = world.Read<Position>(focus).World;
        var goal = ChooseChaseGoal(handle, focus, position.Map, target);

        var near = (long)definition.MovementSpeed * definition.MovementSpeed;
        if (position.World.DistanceSquared(goal) <= near)
        {
            ClearPath(world, handle);
            return;
        }

        Steer(world, handle, position, goal, definition, due);
    }

    /// <summary>
    /// Picks a free, distinct spot around the chase target for this NPC, keeping the order stable by
    /// handle index and avoiding slots already reserved by earlier chasers of the same target.
    /// </summary>
    private WorldPosition ChooseChaseGoal(EntityHandle handle, EntityHandle focus, MapId map, WorldPosition target)
    {
        var slotIndex = SlotMaskIndex(focus);
        var used = _slotMasks[slotIndex].Used;
        var baseSlot = (int)(handle.Index % Heading.Count) * 11 % Heading.Count;
        var walls = new MapWalls(_collision!, map);

        int chosen;
        if (
            !IsSlotUsed(used, baseSlot)
            && MinUsedSlotDistance(used, baseSlot) >= ChaseSlotSeparation
            && FitsSlot(walls, target, baseSlot, out _)
        )
        {
            chosen = baseSlot;
        }
        else
        {
            chosen = FindFallbackSlot(walls, target, baseSlot, used);
        }

        if (chosen < 0)
        {
            return target;
        }

        _ = FitsSlot(walls, target, chosen, out var goal);
        _slotMasks[slotIndex] = new SlotMask(focus, used | (1UL << chosen));
        return goal;
    }

    /// <summary>Finds the closest free and fitting slot, preferring separation from already used slots.</summary>
    private static int FindFallbackSlot(IWallGrid walls, WorldPosition target, int baseSlot, ulong used)
    {
        var chosen = -1;
        var chosenDistance = int.MaxValue;
        var fallback = -1;
        var fallbackSeparation = -1;
        var fallbackDistance = int.MaxValue;

        for (var slot = 0; slot < Heading.Count; slot++)
        {
            if (IsSlotUsed(used, slot) || !FitsSlot(walls, target, slot, out _))
            {
                continue;
            }

            var distance = CircularDistance(slot, baseSlot);
            var separation = MinUsedSlotDistance(used, slot);
            if (separation >= ChaseSlotSeparation)
            {
                if (distance < chosenDistance)
                {
                    chosen = slot;
                    chosenDistance = distance;
                }
            }
            else if (
                separation > fallbackSeparation
                || (separation == fallbackSeparation && distance < fallbackDistance)
            )
            {
                fallback = slot;
                fallbackSeparation = separation;
                fallbackDistance = distance;
            }
        }

        return chosen >= 0 ? chosen : fallback;
    }

    /// <summary>Determines whether a chase slot places a body on open floor around the target.</summary>
    private static bool FitsSlot(IWallGrid walls, WorldPosition target, int slot, out WorldPosition goal)
    {
        var (x, y) = new Heading((byte)(slot + 1)).Vector;
        goal = new WorldPosition(
            target.X + (x * ChaseSpacing / Heading.Scale),
            target.Y + (y * ChaseSpacing / Heading.Scale)
        );
        return FreeMovementKernel.Fits(walls, goal, CharacterBody.Box);
    }

    // The mask has one bit per heading slot; Heading.Count is 64, matching the ulong width.
    private static bool IsSlotUsed(ulong used, int slot) => (used & (1UL << slot)) != 0;

    private static int MinUsedSlotDistance(ulong used, int slot)
    {
        var minimum = Heading.Count;
        for (var other = 0; other < Heading.Count; other++)
        {
            if (IsSlotUsed(used, other))
            {
                var distance = CircularDistance(slot, other);
                if (distance < minimum)
                {
                    minimum = distance;
                }
            }
        }

        return minimum;
    }

    private static int CircularDistance(int left, int right)
    {
        var distance = Math.Abs(left - right);
        return Math.Min(distance, Heading.Count - distance);
    }

    /// <summary>Finds or creates the reservation mask for a chase focus.</summary>
    private int SlotMaskIndex(EntityHandle focus)
    {
        for (var index = 0; index < _slotMasks.Count; index++)
        {
            if (_slotMasks[index].Focus == focus)
            {
                return index;
            }
        }

        _slotMasks.Add(new SlotMask(focus, 0));
        return _slotMasks.Count - 1;
    }

    /// <summary>The chase slots already reserved for one focus this tick.</summary>
    private readonly struct SlotMask(EntityHandle focus, ulong used)
    {
        /// <summary>The target the reservations belong to.</summary>
        public EntityHandle Focus { get; } = focus;

        /// <summary>The bit set of reserved slot indexes.</summary>
        public ulong Used { get; } = used;
    }

    private void Flee(
        World world,
        EntityHandle handle,
        in Position position,
        EntityHandle focus,
        NpcDefinition definition,
        bool due
    )
    {
        if (focus.IsNone || !world.Has<Position>(focus) || world.Read<Position>(focus).Map != position.Map)
        {
            ClearPath(world, handle);
            return;
        }

        if (!due && world.Read<PathFollow>(handle).Active)
        {
            return;
        }

        var threat = world.Read<Position>(focus).World;
        var dx = position.World.X - threat.X;
        var dy = position.World.Y - threat.Y;
        var across = new TilePosition(dx >= 0 ? 1 : -1, 0);
        var down = new TilePosition(0, dy >= 0 ? 1 : -1);
        var (first, second) = Math.Abs(dx) >= Math.Abs(dy) ? (across, down) : (down, across);

        if (
            TryRetreat(world, handle, position, first, definition)
            || TryRetreat(world, handle, position, second, definition)
        )
        {
            return;
        }

        ClearPath(world, handle);
    }

    private bool TryRetreat(
        World world,
        EntityHandle handle,
        in Position position,
        TilePosition step,
        NpcDefinition definition
    )
    {
        for (var distance = FleeDistanceTiles; distance >= 1; distance--)
        {
            var goal = new TilePosition(position.Tile.X + (step.X * distance), position.Tile.Y + (step.Y * distance));
            if (!_collision!.IsBlocked(position.Map, goal))
            {
                Steer(world, handle, position, goal.ToWorldCenter(), definition, due: true);
                return true;
            }
        }

        return false;
    }

    private void Steer(
        World world,
        EntityHandle handle,
        in Position position,
        WorldPosition goal,
        NpcDefinition definition,
        bool due
    )
    {
        var walls = new MapWalls(_collision!, position.Map);
        if (IsStraightClear(walls, position.World, goal))
        {
            WritePath(world, handle, new PathFollow(goal, Active: true));
            return;
        }

        // A failed search leaves an inactive path at its goal, and is retried only once in a while.
        var path = world.Read<PathFollow>(handle);
        var failed = !path.Active && path != PathFollow.Empty;
        var wait = failed ? (_tick + handle.Index) % FailedPlanRetryInterval != 0 : !due && path.Active;
        if (wait || LastSearchCount >= MaxSearchesPerTick)
        {
            return;
        }

        LastSearchCount++;
        Span<Direction> steps = stackalloc Direction[NpcPathPlanner.Capacity];
        if (
            !NpcPathPlanner.TryPlan(
                _collision!,
                position.Map,
                position.Tile,
                goal.ToTile(),
                handle,
                steps,
                out var length,
                out var reason
            )
        )
        {
            NpcDiagnostics.PlanFailed(handle, definition.Id, reason);
            WritePath(world, handle, new PathFollow(goal, Active: false));
            return;
        }

        // The own tile centre is the fallback: it lines the body up with a narrow way out.
        var waypoint = position.Tile.ToWorldCenter();
        var tile = position.Tile;
        for (var index = 0; index < length; index++)
        {
            tile += steps[index].Delta();
            var center = tile.ToWorldCenter();
            if (!IsStraightClear(walls, position.World, center))
            {
                break;
            }

            waypoint = center;
        }

        WritePath(world, handle, new PathFollow(waypoint, Active: true));
    }

    private static bool IsStraightClear(MapWalls walls, WorldPosition from, WorldPosition to)
    {
        const int Spacing = WorldUnits.PerTile / 8;
        const int MaxSamples = 256;

        var span = Math.Max(Math.Abs((long)to.X - from.X), Math.Abs((long)to.Y - from.Y));
        var samples = (int)Math.Min(MaxSamples + 1, (span / Spacing) + 1);
        if (samples > MaxSamples)
        {
            return false;
        }

        for (var sample = 1; sample <= samples; sample++)
        {
            if (!FreeMovementKernel.Fits(walls, WorldPosition.Lerp(from, to, sample, samples), CharacterBody.Box))
            {
                return false;
            }
        }

        return true;
    }

    private static void WritePath(World world, EntityHandle handle, PathFollow path)
    {
        if (world.Read<PathFollow>(handle) == path)
        {
            return;
        }

        using var write = world.Write<PathFollow>(handle);
        write.Value = path;
    }

    private static void ClearPath(World world, EntityHandle handle) => WritePath(world, handle, PathFollow.Empty);
}
