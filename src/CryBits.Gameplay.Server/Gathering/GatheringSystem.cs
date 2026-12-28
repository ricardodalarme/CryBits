using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Professions;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Gathering;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Professions;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Gathering;

/// <summary>
/// The authoritative gathering of a zone. Whatever makes a player gather only calls <see cref="Start"/>.
/// </summary>
/// <remarks>
/// A spot serves one player at a time: whoever started first has it until they stop or it is empty.
/// Items and the use of the spot change together when the time is up, so an interrupted gathering costs
/// and gives nothing.
/// </remarks>
[System(
    Name = "rpg.gathering",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(GatheringJob),
        typeof(GatheringNode),
        typeof(CraftingJob),
        typeof(ProfessionBook),
        typeof(NpcState),
        typeof(AttackState),
        typeof(Casting),
        typeof(EquipmentState),
        typeof(InventoryState),
        typeof(Position),
        typeof(ZoneTransfer),
        typeof(VitalPools),
    ],
    Writes = [
        typeof(GatheringJob),
        typeof(GatheringNode),
        typeof(Appearance),
        typeof(InventoryState),
        typeof(ProfessionBook),
    ],
    RunsAfter = ["rpg.shops", "rpg.dialogue", "rpg.events", "rpg.bank"],
    RunsBefore = ["rpg.effects"],
    Cadence = 1
)]
public sealed class GatheringSystem(
    IInventoryReservationQuery? reservations = null,
    IItemHistoryJournal? history = null,
    VariableStore? variables = null,
    PartyRegistry? parties = null,
    IGameDay? day = null
) : ISystem
{
    private readonly List<EntityHandle> _working = [];
    private readonly List<LootResult> _found = [];

    /// <summary>Asks for a player to gather from a spot. The next run of the system says yes or no.</summary>
    /// <returns><see langword="false"/> when the NPC is not a gathering spot.</returns>
    public static bool Start(World world, ContentSnapshot content, EntityHandle actor, EntityHandle node)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(content);
        if (
            !world.Entities.IsAlive(actor)
            || !world.Has<GatheringJob>(actor)
            || !world.Has<Position>(actor)
            || !TryFind(world, content, node, out var spot)
        )
        {
            return false;
        }

        var job = world.Read<GatheringJob>(actor);
        // Asking again for what is already under way does not start it over.
        if (job.IsWorking && job.Node == node)
        {
            return true;
        }

        var position = world.Read<Position>(actor);
        using var write = world.Write<GatheringJob>(actor);
        write.Value = new GatheringJob(node, spot.Id, 0, 0, position.Map, position.World);
        return true;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        Refill(context);

        _working.Clear();
        foreach (var handle in world.Query<GatheringJob>())
        {
            if (world.Read<GatheringJob>(handle).IsWorking)
            {
                _working.Add(handle);
            }
        }

        // Those already at it keep their spot; only then are new requests answered.
        foreach (var actor in _working)
        {
            var job = world.Read<GatheringJob>(actor);
            if (job.StartTick != 0)
            {
                Continue(context, actor, job);
            }
        }

        foreach (var actor in _working)
        {
            var job = world.Read<GatheringJob>(actor);
            if (job.IsWorking && job.StartTick == 0)
            {
                Accept(context, actor, job);
            }
        }
    }

    private static bool TryFind(World world, ContentSnapshot content, EntityHandle node, out GatheringDefinition spot)
    {
        spot = null!;
        return world.Entities.IsAlive(node)
            && world.Has<NpcState>(node)
            && content.Definitions.Npcs.TryGet(world.Read<NpcState>(node).Definition, out var npc)
            && npc.Gathering is { } id
            && content.Definitions.GatheringSpots.TryGet(id, out spot!);
    }

    private static bool IsEmpty(World world, EntityHandle node) =>
        world.Has<GatheringNode>(node) && world.Read<GatheringNode>(node).BackTick != 0;

    private void Accept(in SystemContext context, EntityHandle actor, GatheringJob job)
    {
        var world = context.World;
        if (!TryFind(world, context.Content, job.Node, out var spot) || Gone(world, actor, job))
        {
            SayMoved(context, actor, job);
            Stop(world, actor);
            return;
        }

        CommandRejectionReason? refusal =
            IsEmpty(world, job.Node) ? CommandRejectionReason.SpotEmpty
            : Claimed(world, actor, job.Node) ? CommandRejectionReason.SpotInUse
            : world.Has<CraftingJob>(actor) && world.Read<CraftingJob>(actor).IsWorking
                ? CommandRejectionReason.Occupied
            : !HasTool(world, actor, spot) ? CommandRejectionReason.MissingTool
            : !ProfessionPractice.Reaches(world, context.Content, actor, spot.Profession, spot.ProfessionLevel)
                ? CommandRejectionReason.ProfessionTooLow
            : !Allowed(context, actor, spot) ? CommandRejectionReason.RequirementNotMet
            : null;
        if (refusal is { } reason)
        {
            Reject(context, actor, reason);
            Stop(world, actor);
            return;
        }

        var tick = context.Tick.Tick.Value;
        using var write = world.Write<GatheringJob>(actor);
        write.Value = job with { StartTick = tick, FinishTick = tick + Math.Max(1, spot.Ticks) };
    }

    private void Continue(in SystemContext context, EntityHandle actor, GatheringJob job)
    {
        var world = context.World;
        if (!TryFind(world, context.Content, job.Node, out var spot) || Gone(world, actor, job))
        {
            SayMoved(context, actor, job);
            Stop(world, actor);
            return;
        }

        // Told a tick after the last item, so the words arrive after what was got.
        if (IsEmpty(world, job.Node))
        {
            Reject(context, actor, CommandRejectionReason.SpotEmpty);
            Stop(world, actor);
            return;
        }

        // Damage over time lands after this system, so a hit of the starting tick counts.
        if (world.Has<AttackState>(actor) && world.Read<AttackState>(actor).LastHitTick >= job.StartTick)
        {
            Reject(context, actor, CommandRejectionReason.Attacked);
            Stop(world, actor);
            return;
        }

        if (Acted(world, actor, job.StartTick))
        {
            Reject(context, actor, CommandRejectionReason.Occupied);
            Stop(world, actor);
            return;
        }

        var tick = context.Tick.Tick.Value;
        if (tick < job.FinishTick)
        {
            return;
        }

        if (!Take(context, actor, job.Node, spot))
        {
            Stop(world, actor);
            return;
        }

        if (IsEmpty(world, job.Node))
        {
            return;
        }

        using var write = world.Write<GatheringJob>(actor);
        write.Value = job with { StartTick = tick, FinishTick = tick + Math.Max(1, spot.Ticks) };
    }

    // One gathering: the items arrive and a use of the spot goes, or neither.
    private bool Take(in SystemContext context, EntityHandle actor, EntityHandle node, GatheringDefinition spot)
    {
        var world = context.World;
        CommandRejectionReason? refusal =
            !world.Has<InventoryState>(actor) ? CommandRejectionReason.InvalidState
            : !HasTool(world, actor, spot) ? CommandRejectionReason.MissingTool
            : !Allowed(context, actor, spot) ? CommandRejectionReason.RequirementNotMet
            : null;
        if (refusal is { } reason)
        {
            Reject(context, actor, reason);
            return false;
        }

        _found.Clear();
        foreach (var part in spot.Results)
        {
            _found.Add(new LootResult(part.Item, part.Amount));
        }

        if (spot.Loot is { } tableId && context.Content.Definitions.LootTables.TryGet(tableId, out var table))
        {
            var random = ConditionRandom.For(context, actor, 0x67617468u);
            var chances = ConditionRandom.For(context, actor, 0x636f6e64u);
            var draws = 0UL;
            var content = context.Content;
            var tick = context.Tick;
            LootRoller.Roll(
                table,
                content.Definitions.LootTables,
                ref random,
                1000,
                conditions =>
                    ConditionEvaluator
                        .EvaluateAll(
                            new ConditionContext(
                                world,
                                content,
                                actor,
                                variables: variables,
                                parties: parties,
                                random: chances.Fork(++draws),
                                tick: tick,
                                day: day
                            ),
                            conditions
                        )
                        .Passed,
                _found
            );
        }

        var owner = world.Entities.Key(actor);
        var before = world.Read<InventoryState>(actor);
        var bag = before;
        foreach (var found in _found)
        {
            var failure = InventoryOperations.TryAdd(
                context.Content,
                bag,
                found.Item,
                found.Amount,
                reservations,
                owner,
                out bag
            );
            if (failure != InventoryFailure.None)
            {
                Reject(
                    context,
                    actor,
                    failure == InventoryFailure.InventoryFull
                        ? CommandRejectionReason.InventoryFull
                        : CommandRejectionReason.InvalidState
                );
                return false;
            }
        }

        if (!bag.Equals(before))
        {
            using var write = world.Write<InventoryState>(actor);
            write.Value = bag;
        }

        ItemHistoryFacts.RecordInventoryDelta(in context, history, actor, before, bag, ItemHistoryReason.Gathering);
        Wear(context, node, spot);
        ProfessionPractice.Practise(context, actor, spot.Profession, spot.ProfessionLevel, spot.ProfessionExperience);

        if (_found.Count == 0)
        {
            context.Events?.Emit(new GatheredEvent(actor, spot.Id, default, 0, context.Tick.Tick));
        }

        foreach (var found in _found)
        {
            context.Events?.Emit(new GatheredEvent(actor, spot.Id, found.Item, found.Amount, context.Tick.Tick));
        }

        return true;
    }

    private static void Wear(in SystemContext context, EntityHandle node, GatheringDefinition spot)
    {
        var world = context.World;
        if (!world.Has<GatheringNode>(node))
        {
            world.Add(node, default(GatheringNode));
        }

        var used = world.Read<GatheringNode>(node).Used + 1;
        var empty = used >= spot.Uses;
        using (var write = world.Write<GatheringNode>(node))
        {
            write.Value = new GatheringNode(
                used,
                empty ? context.Tick.Tick.Value + ((long)Math.Max(1, spot.BackSeconds) * context.Tick.Rate.Hertz) : 0
            );
        }

        if (empty && !spot.EmptyPicture.IsEmpty)
        {
            Draw(world, node, spot.EmptyPicture);
        }
    }

    private static void Refill(in SystemContext context)
    {
        var world = context.World;
        List<EntityHandle>? due = null;
        foreach (var node in world.Query<GatheringNode>())
        {
            var state = world.Read<GatheringNode>(node);
            if (state.BackTick != 0 && state.BackTick <= context.Tick.Tick.Value)
            {
                (due ??= []).Add(node);
            }
        }

        foreach (var node in due ?? [])
        {
            using (var write = world.Write<GatheringNode>(node))
            {
                write.Value = default;
            }

            if (
                world.Has<Appearance>(node)
                && world.Has<NpcState>(node)
                && context.Content.Definitions.Npcs.TryGet(world.Read<NpcState>(node).Definition, out var npc)
            )
            {
                Draw(world, node, npc.Sprite);
            }
        }
    }

    private static void Draw(World world, EntityHandle node, AssetId sprite)
    {
        var look = new Appearance(sprite, 0, 0, 0, 0);
        if (!world.Has<Appearance>(node))
        {
            world.Add(node, look);
            return;
        }

        using var write = world.Write<Appearance>(node);
        write.Value = look;
    }

    private static void SayMoved(in SystemContext context, EntityHandle actor, GatheringJob job)
    {
        var world = context.World;
        if (
            world.Has<Position>(actor)
            && world.Read<Position>(actor) is var position
            && position.Map == job.Map
            && position.World != job.At
        )
        {
            Reject(context, actor, CommandRejectionReason.Moved);
        }
    }

    // Swinging at something or preparing a spell ends it.
    private static bool Acted(World world, EntityHandle actor, long since) =>
        (world.Has<AttackState>(actor) && world.Read<AttackState>(actor).LastSwingTick >= since)
        || (world.Has<Casting>(actor) && world.Read<Casting>(actor).IsCasting);

    private static bool Gone(World world, EntityHandle actor, GatheringJob job) =>
        !world.Has<Position>(actor)
        || (world.Has<VitalPools>(actor) && world.Read<VitalPools>(actor).IsDead)
        || (world.Has<ZoneTransfer>(actor) && world.Read<ZoneTransfer>(actor).HasTarget)
        || world.Read<Position>(actor) is var position && (position.Map != job.Map || position.World != job.At);

    private bool Claimed(World world, EntityHandle actor, EntityHandle node)
    {
        foreach (var other in _working)
        {
            if (other != actor && world.Read<GatheringJob>(other) is { StartTick: not 0 } job && job.Node == node)
            {
                return true;
            }
        }

        return false;
    }

    private bool HasTool(World world, EntityHandle actor, GatheringDefinition spot)
    {
        if (spot.Tool is not { } tool)
        {
            return true;
        }

        if (world.Has<EquipmentState>(actor))
        {
            foreach (var worn in world.Read<EquipmentState>(actor).Slots)
            {
                if (worn.Item == tool)
                {
                    return true;
                }
            }
        }

        if (!world.Has<InventoryState>(actor))
        {
            return false;
        }

        var bag = world.Read<InventoryState>(actor);
        for (var slot = 0; slot < InventoryState.Capacity; slot++)
        {
            if (bag.GetSlot(slot).Item == tool && reservations?.IsSlotReserved(world.Entities.Key(actor), slot) != true)
            {
                return true;
            }
        }

        return false;
    }

    private bool Allowed(in SystemContext context, EntityHandle actor, GatheringDefinition spot)
    {
        if (spot.Conditions.IsDefaultOrEmpty)
        {
            return true;
        }

        var conditions = new ConditionContext(
            context.World,
            context.Content,
            actor,
            variables: variables,
            parties: parties,
            random: ConditionRandom.For(context, actor, 0x72657175u),
            tick: context.Tick,
            day: day
        );
        var allowed = ConditionEvaluator.EvaluateAll(in conditions, spot.Conditions);
        if (!allowed.Passed)
        {
            ConditionRandom.Explain(context, actor, allowed.FailureReason);
        }

        return allowed.Passed;
    }

    private static void Stop(World world, EntityHandle actor)
    {
        using var write = world.Write<GatheringJob>(actor);
        write.Value = default;
    }

    private static void Reject(in SystemContext context, EntityHandle actor, CommandRejectionReason reason) =>
        context.Events?.Emit(new CommandRejectedEvent(actor, 0, reason, context.Tick.Tick));
}
