using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Shops;

/// <summary>
/// The authoritative shop command system of a zone.
/// </summary>
/// <remarks>
/// <para>
/// Shops are content: <see cref="ShopDefinition"/> lists the traded items, and each
/// <see cref="ShopItem"/> carries the buy and sell price in currency units. No price is hardcoded here.
/// The system charges and pays exactly those values; the global <c>ShopRules</c> multipliers are not
/// applied on top, because the two-sided <see cref="ShopItem"/> model already carries both directions and
/// scaling them again would silently change every authored price.
/// </para>
/// <para>
/// The W3-A content model has no currency field on <see cref="ShopDefinition"/>. The documented rule is
/// that the item catalog holds exactly one <see cref="ItemKind.Currency"/> definition and that item is
/// the medium of exchange; see <see cref="InventoryOperations.TryResolveCurrency"/>. If the catalog holds
/// none or several, a purchase or sale is rejected with
/// <see cref="CommandRejectionReason.InvalidState"/> instead of guessing, and the gap is recorded rather
/// than filled with a new content type.
/// </para>
/// <para>
/// Buying validates the open session, the shop identity, the offered item, the price, the currency
/// balance, and the inventory room before it writes anything. It then removes the currency and adds the
/// item into one computed inventory value and commits it in a single write scope, so there is no window
/// in which the currency is gone but the item is not there. Selling is the mirror image. A rejected
/// command leaves items and currency conserved.
/// </para>
/// <para>
/// A shop session is ephemeral. <see cref="TryOpen"/> is the interaction seam: an NPC interaction that
/// resolves an NPC whose definition names a shop calls it, and the resulting
/// <see cref="ShopSession"/> mirrors the open window. <see cref="Close"/> clears it, and the system closes
/// the session itself when the actor dies or starts a zone transfer. The host calls <see cref="Close"/>
/// on disconnect, when the session's entity is leaving the zone.
/// </para>
/// <para>
/// A player opens a shop by talking to its keeper, which the dialogue system handles. The stock and prices are content, so
/// <see cref="ShopOpenedEvent"/> only names the shop.
/// </para>
/// </remarks>
[System(
    Name = "rpg.shops",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(ShopSession),
        typeof(InventoryState),
        typeof(Position),
        typeof(NpcState),
        typeof(ZoneTransfer),
        typeof(VitalPools),
    ],
    Writes = [typeof(InventoryState), typeof(ShopSession)],
    RunsAfter = ["rpg.equipment"],
    Cadence = 1
)]
public sealed class ShopSystem : ISystem
{
    /// <summary>The distance, in world units, at which an actor may open an NPC's shop.</summary>
    public const int InteractionRange = 2 * WorldUnits.PerTile;

    /// <summary>The distance at which an open shop closes; wider than opening so a step does not close it.</summary>
    public const int LeaveRange = 3 * WorldUnits.PerTile;

    private readonly IGameDay? _day;
    private readonly IInventoryReservationQuery? _reservations;
    private readonly IItemHistoryJournal? _history;
    private readonly VariableStore? _variables;
    private readonly IPartyQuery? _parties;
    private readonly EventStage? _stage;

    /// <summary>Initializes the shop system.</summary>
    /// <param name="reservations">
    /// The trade reservation seam, or <see langword="null"/> when W4-J is not merged. The composition
    /// root must inject the same instance into the inventory, equipment, and shop systems; a mixed set
    /// would let one system sell or equip a slot another system already reserved. W4-JKL makes this
    /// dependency required.
    /// </param>
    /// <param name="history">The item history port, or <see langword="null"/> when history is off.</param>
    /// <param name="variables">Optional variable store for shop entry and buy conditions.</param>
    /// <param name="parties">Optional party query for shop entry and buy conditions.</param>
    /// <param name="stage">Where events note the shops they opened without a keeper.</param>
    /// <param name="day">The game day, for conditions that read it.</param>
    public ShopSystem(
        IInventoryReservationQuery? reservations = null,
        IItemHistoryJournal? history = null,
        VariableStore? variables = null,
        IPartyQuery? parties = null,
        EventStage? stage = null,
        IGameDay? day = null
    )
    {
        _day = day;
        _stage = stage;
        _reservations = reservations;
        _history = history;
        _variables = variables;
        _parties = parties;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;

        CloseInvalidSessions(context, world);

        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        // Buys are resolved before sells in one tick. Cross-type command order is the scheduler's
        // responsibility and this fixed order makes a same-tick buy-then-sell round trip deterministic.
        var buys = commands.Get<PlayerCommand<BuyItem>>();
        for (var index = 0; index < buys.Length; index++)
        {
            Buy(context, buys[index]);
        }

        var sells = commands.Get<PlayerCommand<SellItem>>();
        for (var index = 0; index < sells.Length; index++)
        {
            Sell(context, sells[index]);
        }
    }

    /// <summary>Opens one NPC's shop for an actor that is close enough to interact.</summary>
    /// <param name="world">The world that owns both entities.</param>
    /// <param name="content">The pinned content snapshot that resolves the NPC and shop definitions.</param>
    /// <param name="actor">The entity that opens the shop; it must own a <see cref="ShopSession"/>.</param>
    /// <param name="npc">The NPC whose definition names the shop.</param>
    /// <param name="hour">The hour of the game day, which decides whether the shop is open; noon for a caller without a clock.</param>
    /// <param name="reason">
    /// <see cref="CommandRejectionReason.InvalidState"/> on success; otherwise the reason nothing changed.
    /// </param>
    /// <param name="variables">Optional variable store for evaluating shop entry conditions.</param>
    /// <param name="parties">Optional party query for evaluating shop entry conditions.</param>
    /// <param name="tick">The tick, for conditions that read it.</param>
    /// <param name="day">The game day, for conditions that read it.</param>
    /// <returns><see langword="true"/> when the session was opened.</returns>
    /// <remarks>
    /// <para>
    /// The actor and the NPC must be alive and on the same map, within <see cref="InteractionRange"/>
    /// inclusive. A dead actor or NPC, an NPC without a shop, an NPC outside interaction range, or a shop
    /// identity that does not resolve in the snapshot is rejected without a write.
    /// </para>
    /// <para>
    /// The helper mutates the world through a scoped write and is tick-thread-only: it must be called
    /// from an ingress or NPC-interaction system inside the scheduler, never from a transport callback.
    /// </para>
    /// </remarks>
    public static bool TryOpen(
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        EntityHandle npc,
        out CommandRejectionReason reason,
        int hour = 12,
        VariableStore? variables = null,
        IPartyQuery? parties = null,
        TickContext? tick = null,
        IGameDay? day = null
    )
    {
        reason = CommandRejectionReason.InvalidState;

        if (!world.Entities.IsAlive(actor) || !world.Entities.IsAlive(npc))
        {
            reason = CommandRejectionReason.UnknownTarget;
            return false;
        }

        if (
            !world.Has<ShopSession>(actor)
            || !world.Has<Position>(actor)
            || !world.Has<Position>(npc)
            || !world.Has<NpcState>(npc)
        )
        {
            return false;
        }

        if (IsDead(world, actor) || IsDead(world, npc) || NpcSight.Apart(world, actor, npc))
        {
            return false;
        }

        var npcState = world.Read<NpcState>(npc);
        if (
            !content.Definitions.Npcs.TryGet(npcState.Definition, out var npcDefinition)
            || npcDefinition.Shop is not { } shopId
        )
        {
            return false;
        }

        if (!content.Definitions.Shops.TryGet(shopId, out var shop))
        {
            return false;
        }

        if (content.Rules.Clock.Runs && !shop.IsOpenAt(hour))
        {
            reason = CommandRejectionReason.ShopClosed;
            return false;
        }

        if (!Within(world.Read<Position>(actor), world.Read<Position>(npc), InteractionRange))
        {
            reason = CommandRejectionReason.OutOfRangeTarget;
            return false;
        }

        if (!shop.EntryConditions.IsDefaultOrEmpty)
        {
            var condCtx = new ConditionContext(world, content, actor, npc, variables, parties, tick: tick, day: day);
            if (!ConditionEvaluator.EvaluateAll(in condCtx, shop.EntryConditions).Passed)
            {
                return false;
            }
        }

        var session = new ShopSession(shopId, Open: true);
        if (world.Read<ShopSession>(actor).Equals(session))
        {
            return true;
        }

        using var write = world.Write<ShopSession>(actor);
        write.Value = session;
        return true;
    }

    /// <summary>Opens a shop where the actor stands, for an event: no keeper has to be near.</summary>
    /// <param name="world">The world that owns the actor.</param>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="actor">The player.</param>
    /// <param name="shop">The shop.</param>
    /// <param name="stage">Where the place is remembered; the shop closes when the player walks away from it.</param>
    /// <param name="reason">Why nothing changed.</param>
    /// <param name="hour">The hour of the game day.</param>
    /// <param name="variables">Optional variable store for entry conditions.</param>
    /// <param name="parties">Optional party query for entry conditions.</param>
    /// <param name="tick">The tick, for conditions that read it.</param>
    /// <param name="day">The game day, for conditions that read it.</param>
    /// <returns><see langword="true"/> when the session was opened.</returns>
    public static bool TryOpenCounter(
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        ContentId<ShopDefinition> shop,
        EventStage stage,
        out CommandRejectionReason reason,
        int hour = 12,
        VariableStore? variables = null,
        IPartyQuery? parties = null,
        TickContext? tick = null,
        IGameDay? day = null
    )
    {
        reason = CommandRejectionReason.InvalidState;
        if (
            !world.Has<ShopSession>(actor)
            || !world.Has<Position>(actor)
            || IsDead(world, actor)
            || !content.Definitions.Shops.TryGet(shop, out var definition)
        )
        {
            return false;
        }

        if (content.Rules.Clock.Runs && !definition.IsOpenAt(hour))
        {
            reason = CommandRejectionReason.ShopClosed;
            return false;
        }

        if (!definition.EntryConditions.IsDefaultOrEmpty)
        {
            var context = new ConditionContext(
                world,
                content,
                actor,
                variables: variables,
                parties: parties,
                tick: tick,
                day: day
            );
            if (!ConditionEvaluator.EvaluateAll(in context, definition.EntryConditions).Passed)
            {
                return false;
            }
        }

        var position = world.Read<Position>(actor);
        stage.OpenCounter(actor, shop, position.Map, position.World);
        using var write = world.Write<ShopSession>(actor);
        write.Value = new ShopSession(shop, Open: true);
        return true;
    }

    /// <summary>Closes the shop an entity currently has open.</summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="actor">The entity whose session is cleared.</param>
    /// <remarks>
    /// A missing <see cref="ShopSession"/> component or an already closed session is a no-op that does
    /// not bump the revision. The helper is tick-thread-only: a disconnect is marshalled by W7-D into a
    /// lifecycle system that calls it inside the scheduler, never from the transport callback. The system
    /// also calls it on death, zone transfer, and a dangling shop identity.
    /// </remarks>
    public static void Close(World world, EntityHandle actor)
    {
        if (!world.Entities.IsAlive(actor) || !world.Has<ShopSession>(actor))
        {
            return;
        }

        var session = world.Read<ShopSession>(actor);
        if (!session.IsOpen)
        {
            return;
        }

        using var write = world.Write<ShopSession>(actor);
        write.Value = new ShopSession(ContentId<ShopDefinition>.Empty, Open: false);
    }

    /// <summary>Whether a living NPC that keeps <paramref name="shop"/> is close to the actor.</summary>
    private static bool HasKeeperNearby(
        in SystemContext context,
        World world,
        EntityHandle actor,
        ContentId<ShopDefinition> shop
    )
    {
        if (!world.Has<Position>(actor))
        {
            return false;
        }

        var position = world.Read<Position>(actor);
        foreach (var npc in world.Query<NpcState>())
        {
            if (
                !IsDead(world, npc)
                && world.Has<Position>(npc)
                && context.Content.Definitions.Npcs.TryGet(world.Read<NpcState>(npc).Definition, out var definition)
                && definition.Shop == shop
                && Within(position, world.Read<Position>(npc), LeaveRange)
            )
            {
                return true;
            }
        }

        return false;
    }

    private bool AtCounter(World world, EntityHandle actor, ContentId<ShopDefinition> shop)
    {
        if (_stage is null || !world.Has<Position>(actor))
        {
            return false;
        }

        var position = world.Read<Position>(actor);
        // Events stand on the ground.
        return position.Floor == Floors.Ground
            && _stage.AtCounter(actor, shop, position.Map, position.World, LeaveRange);
    }

    private static bool Within(in Position from, in Position to, long range) =>
        from.Map == to.Map && from.Floor == to.Floor && from.World.DistanceSquared(to.World) <= range * range;

    /// <summary>Closes the sessions that death, distance, a zone transfer, or stale content invalidated.</summary>
    private void CloseInvalidSessions(in SystemContext context, World world)
    {
        foreach (var handle in world.Query<ShopSession>())
        {
            var session = world.Read<ShopSession>(handle);
            if (!session.IsOpen)
            {
                continue;
            }

            var invalid =
                IsDead(world, handle)
                || (world.Has<ZoneTransfer>(handle) && world.Read<ZoneTransfer>(handle).HasTarget)
                || !context.Content.Definitions.Shops.TryGet(session.Shop, out var shop)
                || (context.Content.Rules.Clock.Runs && !shop.IsOpenAt(WorldTime.Hour(context)))
                || !(AtCounter(world, handle, session.Shop) || HasKeeperNearby(context, world, handle, session.Shop));

            if (invalid)
            {
                using var write = world.Write<ShopSession>(handle);
                write.Value = new ShopSession(ContentId<ShopDefinition>.Empty, Open: false);
                context.Events?.Emit(new ShopClosedEvent(handle, context.Tick.Tick));
            }
        }
    }

    /// <summary>Resolves one purchase as an atomic currency-to-item transfer.</summary>
    private void Buy(in SystemContext context, in PlayerCommand<BuyItem> command)
    {
        var world = context.World;

        if (!TryGetActor(world, command.Actor, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
            return;
        }

        if (!world.Has<InventoryState>(command.Actor) || !world.Has<Position>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (!TryGetOpenShop(context, world, command.Actor, command.Command.Shop, out var shop))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (!shop.BuyConditions.IsDefaultOrEmpty)
        {
            var condCtx = new ConditionContext(
                world,
                context.Content,
                command.Actor,
                variables: _variables,
                parties: _parties,
                random: ConditionRandom.For(context, command.Actor, command.Sequence),
                tick: context.Tick,
                day: _day
            );
            if (!ConditionEvaluator.EvaluateAll(in condCtx, shop.BuyConditions).Passed)
            {
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
                return;
            }
        }

        if (!TryFindItem(shop, command.Command.Item, out var entry) || entry.BuyPrice < 0)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var total = TotalPrice(entry.BuyPrice, command.Command.Amount);
        var owner = world.Entities.Key(command.Actor);
        var inventory = world.Read<InventoryState>(command.Actor);
        var next = inventory;

        if (total > 0)
        {
            if (!InventoryOperations.TryResolveCurrency(context.Content, out var currency))
            {
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
                return;
            }

            var removal = InventoryOperations.TryRemove(
                context.Content,
                inventory,
                currency,
                total,
                _reservations,
                owner,
                out next
            );

            if (removal != InventoryFailure.None)
            {
                Reject(
                    context,
                    command.Actor,
                    command.Sequence,
                    removal == InventoryFailure.NotEnoughItems && IsItemReserved(inventory, currency, owner)
                        ? CommandRejectionReason.ReservationConflict
                        : BuyFailure(removal)
                );
                return;
            }
        }

        var addition = InventoryOperations.TryAdd(
            context.Content,
            next,
            command.Command.Item,
            command.Command.Amount,
            _reservations,
            owner,
            out next
        );

        if (addition != InventoryFailure.None)
        {
            Reject(context, command.Actor, command.Sequence, BuyFailure(addition));
            return;
        }

        if (!next.Equals(inventory))
        {
            using var write = world.Write<InventoryState>(command.Actor);
            write.Value = next;
        }

        ItemHistoryFacts.RecordInventoryDelta(
            in context,
            _history,
            command.Actor,
            inventory,
            next,
            ItemHistoryReason.Shop
        );

        context.Events?.Emit(
            new ShopPurchaseEvent(command.Actor, command.Command.Item, command.Command.Amount, total, context.Tick.Tick)
        );
    }

    /// <summary>Resolves one sale as an atomic item-to-currency transfer.</summary>
    private void Sell(in SystemContext context, in PlayerCommand<SellItem> command)
    {
        var world = context.World;

        if (!TryGetActor(world, command.Actor, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
            return;
        }

        if (!world.Has<InventoryState>(command.Actor) || !world.Has<Position>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (!TryGetOpenShop(context, world, command.Actor, command.Command.Shop, out var shop))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (!TryFindItem(shop, command.Command.Item, out var entry) || entry.SellPrice <= 0)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (
            !InventoryOperations.TryResolveCurrency(context.Content, out var currency)
            || currency.Equals(command.Command.Item)
        )
        {
            // Selling the currency itself for currency would let a price above one mint money, and a
            // catalog without exactly one currency item has no medium of exchange to pay with.
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var total = TotalPrice(entry.SellPrice, command.Command.Amount);
        var owner = world.Entities.Key(command.Actor);
        var inventory = world.Read<InventoryState>(command.Actor);

        var removal = InventoryOperations.TryRemove(
            context.Content,
            inventory,
            command.Command.Item,
            command.Command.Amount,
            _reservations,
            owner,
            out var next
        );

        if (removal != InventoryFailure.None)
        {
            Reject(
                context,
                command.Actor,
                command.Sequence,
                removal == InventoryFailure.NotEnoughItems && IsItemReserved(inventory, command.Command.Item, owner)
                    ? CommandRejectionReason.ReservationConflict
                    : SellFailure(removal)
            );
            return;
        }

        var addition = InventoryOperations.TryAdd(
            context.Content,
            next,
            currency,
            total,
            _reservations,
            owner,
            out next
        );

        if (addition != InventoryFailure.None)
        {
            Reject(context, command.Actor, command.Sequence, SellFailure(addition));
            return;
        }

        if (!next.Equals(inventory))
        {
            using var write = world.Write<InventoryState>(command.Actor);
            write.Value = next;
        }

        ItemHistoryFacts.RecordInventoryDelta(
            in context,
            _history,
            command.Actor,
            inventory,
            next,
            ItemHistoryReason.Shop
        );

        context.Events?.Emit(
            new ShopSaleEvent(command.Actor, command.Command.Item, command.Command.Amount, total, context.Tick.Tick)
        );
    }

    /// <summary>Reads and validates the open session and resolves the shop definition.</summary>
    private static bool TryGetOpenShop(
        in SystemContext context,
        World world,
        EntityHandle actor,
        ContentId<ShopDefinition> requested,
        out ShopDefinition shop
    )
    {
        shop = null!;

        if (!world.Has<ShopSession>(actor))
        {
            return false;
        }

        var session = world.Read<ShopSession>(actor);
        if (!session.IsOpen || !session.Shop.Equals(requested))
        {
            return false;
        }

        if (!context.Content.Definitions.Shops.TryGet(requested, out var resolved))
        {
            return false;
        }

        shop = resolved;
        return true;
    }

    /// <summary>Finds the shop entry for one item identity.</summary>
    private static bool TryFindItem(ShopDefinition shop, ContentId<ItemDefinition> item, out ShopItem entry)
    {
        var items = shop.Items;

        for (var index = 0; index < items.Length; index++)
        {
            if (items[index].Item.Equals(item))
            {
                entry = items[index];
                return true;
            }
        }

        entry = default;
        return false;
    }

    /// <summary>Determines whether any stack of the item sits in a reserved slot.</summary>
    private bool IsItemReserved(in InventoryState inventory, ContentId<ItemDefinition> item, EntityKey owner)
    {
        if (_reservations is null)
        {
            return false;
        }

        var slots = inventory.Slots;

        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty && slots[index].Item.Equals(item) && _reservations.IsSlotReserved(owner, index))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Validates that the actor is alive and placed.</summary>
    private static bool TryGetActor(World world, EntityHandle actor, out CommandRejectionReason reason)
    {
        reason = CommandRejectionReason.InvalidState;

        if (!world.Entities.IsAlive(actor))
        {
            reason = CommandRejectionReason.UnknownTarget;
            return false;
        }

        return !IsDead(world, actor);
    }

    /// <summary>Maps an internal inventory failure of a purchase to a stable rejection reason.</summary>
    private static CommandRejectionReason BuyFailure(InventoryFailure failure) =>
        failure switch
        {
            InventoryFailure.NotEnoughItems => CommandRejectionReason.NotEnoughCurrency,
            InventoryFailure.InventoryFull => CommandRejectionReason.InventoryFull,
            InventoryFailure.ReservationConflict => CommandRejectionReason.ReservationConflict,
            InventoryFailure.InvalidAmount => CommandRejectionReason.OutOfRange,
            _ => CommandRejectionReason.InvalidState,
        };

    /// <summary>Maps an internal inventory failure of a sale to a stable rejection reason.</summary>
    private static CommandRejectionReason SellFailure(InventoryFailure failure) =>
        failure switch
        {
            InventoryFailure.NotEnoughItems => CommandRejectionReason.InvalidState,
            InventoryFailure.InventoryFull => CommandRejectionReason.InventoryFull,
            InventoryFailure.ReservationConflict => CommandRejectionReason.ReservationConflict,
            InventoryFailure.InvalidAmount => CommandRejectionReason.OutOfRange,
            _ => CommandRejectionReason.InvalidState,
        };

    /// <summary>Multiplies a unit price by an amount, saturating at <see cref="int.MaxValue"/>.</summary>
    private static int TotalPrice(int unitPrice, int amount)
    {
        var total = (long)unitPrice * amount;
        return total > int.MaxValue ? int.MaxValue : (int)total;
    }

    /// <summary>Determines whether the entity is dead.</summary>
    private static bool IsDead(World world, EntityHandle actor) =>
        world.Has<VitalPools>(actor) && world.Read<VitalPools>(actor).IsDead;

    /// <summary>Emits the structured rejection fact of a command.</summary>
    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
