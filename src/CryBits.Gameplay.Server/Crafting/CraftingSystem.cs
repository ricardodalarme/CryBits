using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Professions;
using CryBits.Gameplay.Server.Shops;
using CryBits.Gameplay.Server.Variables;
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

namespace CryBits.Gameplay.Server.Crafting;

/// <summary>
/// The authoritative crafting of a zone. Whatever opens a crafting place only calls <see cref="Open"/>.
/// </summary>
/// <remarks>
/// Each item made computes the whole next bag, without the materials and with the results, and writes it
/// once when its time is up. Nothing is taken before that, so stopping, leaving or losing the connection
/// part way through a number of them leaves exactly the finished ones.
/// </remarks>
[System(
    Name = "rpg.crafting",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(CraftingSession),
        typeof(CraftingJob),
        typeof(GatheringJob),
        typeof(ProfessionBook),
        typeof(RecipeBook),
        typeof(AttackState),
        typeof(Casting),
        typeof(EquipmentState),
        typeof(InventoryState),
        typeof(Position),
        typeof(ZoneTransfer),
        typeof(VitalPools),
    ],
    Writes = [typeof(InventoryState), typeof(CraftingSession), typeof(CraftingJob), typeof(ProfessionBook)],
    RunsAfter = ["rpg.shops", "rpg.dialogue", "rpg.events", "rpg.bank", "rpg.gathering"],
    RunsBefore = ["rpg.effects"],
    Cadence = 1
)]
public sealed class CraftingSystem(
    IInventoryReservationQuery? reservations = null,
    IItemHistoryJournal? history = null,
    VariableStore? variables = null,
    PartyRegistry? parties = null,
    IGameDay? day = null
) : ISystem
{
    /// <summary>How far a player may step from where they opened a crafting place before it closes.</summary>
    public const int LeaveRange = ShopSystem.LeaveRange - ShopSystem.InteractionRange;

    /// <summary>Asks for a crafting place to be opened where the player stands.</summary>
    /// <returns><see langword="false"/> when the player or the crafting place does not exist.</returns>
    public static bool Open(
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        ContentId<CraftingStationDefinition> station
    )
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(content);
        if (
            !world.Entities.IsAlive(actor)
            || !world.Has<CraftingSession>(actor)
            || !world.Has<Position>(actor)
            || !content.Definitions.CraftingStations.Contains(station.Value)
        )
        {
            return false;
        }

        var position = world.Read<Position>(actor);
        using var write = world.Write<CraftingSession>(actor);
        write.Value = new CraftingSession(station, position.Map, position.World, Shown: false);
        return true;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        foreach (var handle in world.Query<CraftingSession>())
        {
            var session = world.Read<CraftingSession>(handle);
            if (session.IsOpen)
            {
                Keep(context, handle, session);
            }
        }

        if (context.Commands is { } commands)
        {
            var closes = commands.Get<PlayerCommand<CloseCrafting>>();
            for (var index = 0; index < closes.Length; index++)
            {
                var actor = closes[index].Actor;
                if (!world.Entities.IsAlive(actor))
                {
                    continue;
                }

                Stop(world, actor);
                if (world.Has<CraftingSession>(actor) && world.Read<CraftingSession>(actor).IsOpen)
                {
                    Close(context, actor);
                }
            }

            var stops = commands.Get<PlayerCommand<StopCrafting>>();
            for (var index = 0; index < stops.Length; index++)
            {
                if (world.Entities.IsAlive(stops[index].Actor))
                {
                    Stop(world, stops[index].Actor);
                }
            }

            var checks = commands.Get<PlayerCommand<CheckRecipes>>();
            for (var index = 0; index < checks.Length; index++)
            {
                Check(context, checks[index].Actor);
            }

            var crafts = commands.Get<PlayerCommand<CraftRecipe>>();
            for (var index = 0; index < crafts.Length; index++)
            {
                Start(context, crafts[index].Actor, crafts[index].Sequence, crafts[index].Command);
            }
        }

        foreach (var handle in world.Query<CraftingJob>())
        {
            var job = world.Read<CraftingJob>(handle);
            if (job.IsWorking)
            {
                Continue(context, handle, job);
            }
        }
    }

    // Closes a window that may no longer stay open, and tells of one that was just opened.
    private static void Keep(in SystemContext context, EntityHandle actor, CraftingSession session)
    {
        var world = context.World;
        var gone =
            Away(world, actor)
            || !context.Content.Definitions.CraftingStations.Contains(session.Station.Value)
            || world.Read<Position>(actor) is var position
                && (
                    position.Map != session.Map
                    || position.Floor != Floors.Ground
                    || position.World.DistanceSquared(session.At) > (long)LeaveRange * LeaveRange
                );

        if (gone)
        {
            Close(context, actor);
        }
        else if (!session.Shown)
        {
            using (var write = world.Write<CraftingSession>(actor))
            {
                write.Value = session with { Shown = true };
            }

            context.Events?.Emit(new CraftingOpenedEvent(actor, session.Station, context.Tick.Tick));
        }
    }

    // Dead, leaving the zone or nowhere: nothing goes on.
    private static bool Away(World world, EntityHandle actor) =>
        !world.Has<Position>(actor)
        || (world.Has<VitalPools>(actor) && world.Read<VitalPools>(actor).IsDead)
        || (world.Has<ZoneTransfer>(actor) && world.Read<ZoneTransfer>(actor).HasTarget);

    private void Start(in SystemContext context, EntityHandle actor, uint sequence, in CraftRecipe command)
    {
        var world = context.World;
        if (
            !world.Entities.IsAlive(actor)
            || !world.Has<CraftingJob>(actor)
            || Away(world, actor)
            || !TryFind(context, actor, command.Recipe, out var recipe)
        )
        {
            Reject(context, actor, sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (world.Has<GatheringJob>(actor) && world.Read<GatheringJob>(actor).IsWorking)
        {
            Reject(context, actor, sequence, CommandRejectionReason.Occupied);
            return;
        }

        // A new request replaces what was being made: nothing of that one was taken yet.
        Stop(world, actor);
        if (Plan(context, actor, sequence, recipe, out _, out _) is { } refusal)
        {
            Reject(context, actor, sequence, refusal);
            return;
        }

        var remaining = command.Count;
        if (recipe.CraftTicks <= 0)
        {
            Make(context, actor, sequence, recipe);
            remaining--;
        }

        if (remaining > 0)
        {
            var position = world.Read<Position>(actor);
            var tick = context.Tick.Tick.Value;
            using var write = world.Write<CraftingJob>(actor);
            write.Value = new CraftingJob(
                command.Recipe,
                remaining,
                tick,
                tick + Math.Max(1, recipe.CraftTicks),
                position.Map,
                position.World
            );
        }
    }

    private void Continue(in SystemContext context, EntityHandle actor, CraftingJob job)
    {
        var world = context.World;
        if (Away(world, actor))
        {
            Stop(world, actor);
            return;
        }

        var position = world.Read<Position>(actor);
        CommandRejectionReason? interrupted =
            position.Map != job.Map || position.World != job.At ? CommandRejectionReason.Moved
            // Damage over time lands after this system, so a hit of the starting tick counts.
            : world.Has<AttackState>(actor) && world.Read<AttackState>(actor).LastHitTick >= job.StartTick
                ? CommandRejectionReason.Attacked
            : null;
        if (interrupted is { } why)
        {
            Reject(context, actor, 0, why);
            Stop(world, actor);
            return;
        }

        if (!TryFind(context, actor, job.Recipe, out var recipe))
        {
            Stop(world, actor);
            return;
        }

        // Swinging at something or preparing a spell ends the run.
        if (
            (world.Has<AttackState>(actor) && world.Read<AttackState>(actor).LastSwingTick >= job.StartTick)
            || (world.Has<Casting>(actor) && world.Read<Casting>(actor).IsCasting)
        )
        {
            Reject(context, actor, 0, CommandRejectionReason.Occupied);
            Stop(world, actor);
            return;
        }

        var tick = context.Tick.Tick.Value;
        if (tick < job.FinishTick)
        {
            return;
        }

        if (!Make(context, actor, (uint)job.Remaining, recipe))
        {
            Stop(world, actor);
            return;
        }

        using var write = world.Write<CraftingJob>(actor);
        write.Value =
            job.Remaining > 1
                ? job with
                {
                    Remaining = job.Remaining - 1,
                    StartTick = tick,
                    FinishTick = tick + Math.Max(1, recipe.CraftTicks),
                }
                : default;
    }

    // A recipe the player may work on where they are.
    private static bool TryFind(
        in SystemContext context,
        EntityHandle actor,
        ContentId<RecipeDefinition> id,
        out RecipeDefinition recipe
    )
    {
        var world = context.World;
        return context.Content.Definitions.Recipes.TryGet(id, out recipe!)
            && !recipe.Results.IsEmpty
            && world.Has<InventoryState>(actor)
            && RecipeRules.Knows(world, actor, recipe)
            && (
                recipe.Station is not { } station
                || (world.Has<CraftingSession>(actor) && world.Read<CraftingSession>(actor).Station == station)
            );
    }

    private ConditionResult Meets(in SystemContext context, EntityHandle actor, uint salt, RecipeDefinition recipe)
    {
        var conditions = new ConditionContext(
            context.World,
            context.Content,
            actor,
            variables: variables,
            parties: parties,
            random: ConditionRandom.For(context, actor, salt),
            tick: context.Tick,
            day: day
        );
        return ConditionEvaluator.EvaluateAll(in conditions, recipe.Conditions);
    }

    // Tells the player which of the recipes within reach they may make, so the window can say so.
    private void Check(in SystemContext context, EntityHandle actor)
    {
        if (!context.World.Entities.IsAlive(actor))
        {
            return;
        }

        foreach (var recipe in context.Content.Definitions.Recipes.All)
        {
            if (!recipe.Conditions.IsDefaultOrEmpty && TryFind(context, actor, recipe.Id, out _))
            {
                context.Events?.Emit(
                    new RecipeCheckedEvent(actor, recipe.Id, Meets(context, actor, 0, recipe).Passed, context.Tick.Tick)
                );
            }
        }
    }

    // What the bag would be after one attempt, whichever way it goes, or why there can be none.
    private CommandRejectionReason? Plan(
        in SystemContext context,
        EntityHandle actor,
        uint salt,
        RecipeDefinition recipe,
        out InventoryState made,
        out InventoryState failed
    )
    {
        var world = context.World;
        var owner = world.Entities.Key(actor);
        var before = world.Read<InventoryState>(actor);
        made = before;
        failed = before;

        if (!ProfessionPractice.Reaches(world, context.Content, actor, recipe.Profession, recipe.ProfessionLevel))
        {
            return CommandRejectionReason.ProfessionTooLow;
        }

        if (!recipe.Conditions.IsDefaultOrEmpty)
        {
            var allowed = Meets(context, actor, salt, recipe);
            if (!allowed.Passed)
            {
                ConditionRandom.Explain(context, actor, allowed.FailureReason);
                return CommandRejectionReason.RequirementNotMet;
            }
        }

        // A slot offered in a trade looks empty to the picking, and is never written back.
        Span<ItemStack> usable = stackalloc ItemStack[InventoryState.Capacity];
        before.CopySlotsTo(usable);
        for (var index = 0; index < usable.Length; index++)
        {
            if (InventoryOperations.IsReserved(reservations, owner, index))
            {
                usable[index] = ItemStack.Empty;
            }
        }

        if (!MaterialPicking.Take(context.Content.Definitions, recipe, usable, 1, default))
        {
            return CommandRejectionReason.MissingIngredients;
        }

        var bag = before;
        for (var index = 0; index < usable.Length; index++)
        {
            if (
                !InventoryOperations.IsReserved(reservations, owner, index)
                && !before.GetSlot(index).Equals(usable[index])
            )
            {
                bag = bag.WithSlot(index, usable[index]);
            }
        }

        // A tool is looked for in what the materials leave, so one item is never both.
        foreach (var tool in recipe.Tools)
        {
            if (
                !Wears(world, actor, tool.Item, tool.Amount)
                && InventoryOperations.TryRemove(
                    context.Content,
                    bag,
                    tool.Item,
                    tool.Amount,
                    reservations,
                    owner,
                    out _
                ) != InventoryFailure.None
            )
            {
                return CommandRejectionReason.MissingTool;
            }
        }

        failed = recipe.KeepOnFailure ? before : bag;
        foreach (var part in recipe.Results)
        {
            var failure = InventoryOperations.TryAdd(
                context.Content,
                bag,
                part.Item,
                part.Amount,
                reservations,
                owner,
                out bag
            );
            if (failure != InventoryFailure.None)
            {
                return failure == InventoryFailure.InventoryFull
                    ? CommandRejectionReason.InventoryFull
                    : CommandRejectionReason.InvalidState;
            }
        }

        made = bag;
        return null;
    }

    private static bool Wears(World world, EntityHandle actor, ContentId<ItemDefinition> item, int amount)
    {
        if (amount != 1 || !world.Has<EquipmentState>(actor))
        {
            return false;
        }

        foreach (var worn in world.Read<EquipmentState>(actor).Slots)
        {
            if (worn.Item == item)
            {
                return true;
            }
        }

        return false;
    }

    // One attempt. False when there can be none, so a run of them ends.
    private bool Make(in SystemContext context, EntityHandle actor, uint salt, RecipeDefinition recipe)
    {
        var refusal = Plan(context, actor, salt, recipe, out var made, out var failed);
        if (refusal is { } reason)
        {
            Reject(context, actor, 0, reason);
            return false;
        }

        var world = context.World;
        // The odds are rolled only once the attempt could succeed, so a full bag cannot be used to roll again.
        var succeeded =
            recipe.Chance >= 100
            || ConditionRandom.For(context, actor, salt ^ 0x63726674u).NextInt32(100) < recipe.Chance;
        var before = world.Read<InventoryState>(actor);
        var after = succeeded ? made : failed;
        if (!after.Equals(before))
        {
            using var write = world.Write<InventoryState>(actor);
            write.Value = after;
        }

        ItemHistoryFacts.RecordInventoryDelta(in context, history, actor, before, after, ItemHistoryReason.Crafting);
        if (succeeded)
        {
            context.Events?.Emit(new ItemCraftedEvent(actor, recipe.Id, context.Tick.Tick));
            ProfessionPractice.Practise(
                context,
                actor,
                recipe.Profession,
                recipe.ProfessionLevel,
                recipe.ProfessionExperience
            );
        }
        else
        {
            context.Events?.Emit(new CraftFailedEvent(actor, recipe.Id, context.Tick.Tick));
        }

        return true;
    }

    private static void Stop(World world, EntityHandle actor)
    {
        if (world.Has<CraftingJob>(actor) && world.Read<CraftingJob>(actor).IsWorking)
        {
            using var write = world.Write<CraftingJob>(actor);
            write.Value = default;
        }
    }

    private static void Close(in SystemContext context, EntityHandle actor)
    {
        using (var write = context.World.Write<CraftingSession>(actor))
        {
            write.Value = default;
        }

        context.Events?.Emit(new CraftingClosedEvent(actor, context.Tick.Tick));
    }

    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
