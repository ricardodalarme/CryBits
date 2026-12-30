using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Shops;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Bank;

/// <summary>
/// The authoritative bank of a zone. Whatever opens a bank (an NPC, an event, a spell) only calls
/// <see cref="Open"/>; this system decides whether it stays open, sends the contents and moves things.
/// </summary>
/// <remarks>
/// A move is computed as values first and then recorded through <see cref="IBankVaults"/>, which stores the
/// bag and the bank as one change. Only an accepted record is written to the world.
/// </remarks>
[System(
    Name = "rpg.bank",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(BankSession),
        typeof(InventoryState),
        typeof(EquipmentState),
        typeof(Position),
        typeof(ZoneTransfer),
        typeof(VitalPools),
        typeof(AttackState),
    ],
    Writes = [typeof(InventoryState), typeof(BankSession)],
    RunsAfter = ["rpg.shops", "rpg.dialogue", "rpg.events"],
    RunsBefore = ["rpg.effects"],
    Cadence = 1
)]
public sealed class BankSystem(IBankVaults vaults, IInventoryReservationQuery? reservations = null) : ISystem
{
    /// <summary>How far a player may step from where they opened a bank before it closes.</summary>
    public const int LeaveRange = ShopSystem.LeaveRange - ShopSystem.InteractionRange;

    private readonly IBankVaults _vaults = vaults ?? throw new ArgumentNullException(nameof(vaults));
    private readonly IInventoryReservationQuery? _reservations = reservations;
    private readonly ItemChanges _items = new(reservations);

    /// <summary>Asks for a bank to be opened where the player stands.</summary>
    /// <returns><see langword="false"/> when the player or the bank does not exist.</returns>
    public static bool Open(World world, ContentSnapshot content, EntityHandle actor, ContentId<BankDefinition> bank)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(content);
        if (
            !world.Entities.IsAlive(actor)
            || !world.Has<BankSession>(actor)
            || !world.Has<Position>(actor)
            || !content.Definitions.Banks.Contains(bank.Value)
        )
        {
            return false;
        }

        var position = world.Read<Position>(actor);
        using var write = world.Write<BankSession>(actor);
        write.Value = new BankSession(bank, position.Map, position.World, Shown: false);
        return true;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        foreach (var handle in world.Query<BankSession>())
        {
            var session = world.Read<BankSession>(handle);
            if (session.IsOpen)
            {
                Keep(context, handle, session);
            }
        }

        if (context.Commands is not { } commands)
        {
            return;
        }

        var views = commands.Get<PlayerCommand<ViewBank>>();
        for (var index = 0; index < views.Length; index++)
        {
            View(context, views[index].Actor, views[index].Sequence, views[index].Command.Place);
        }

        var moves = commands.Get<PlayerCommand<MoveBankItem>>();
        for (var index = 0; index < moves.Length; index++)
        {
            var (actor, sequence, move) = (moves[index].Actor, moves[index].Sequence, moves[index].Command);
            var content = context.Content;
            Change(
                context,
                actor,
                sequence,
                move.From == BankPlace.Bag ? move.To : move.From,
                (bank, owner, ref bag, ref vault) =>
                    BankOperations.Move(content, bank, move, ref bag, ref vault, _reservations, owner)
            );
        }

        var money = commands.Get<PlayerCommand<MoveBankMoney>>();
        for (var index = 0; index < money.Length; index++)
        {
            var (actor, sequence, move) = (money[index].Actor, money[index].Sequence, money[index].Command);
            var content = context.Content;
            Change(context, actor, sequence, move.Place, (bank, owner, ref bag, ref vault) =>
                BankOperations.MoveMoney(content, bank, move, owner, ref bag, ref vault, _reservations)
            );
        }

        var sorts = commands.Get<PlayerCommand<SortBank>>();
        for (var index = 0; index < sorts.Length; index++)
        {
            var (actor, sequence, sort) = (sorts[index].Actor, sorts[index].Sequence, sorts[index].Command);
            var content = context.Content;
            Change(context, actor, sequence, sort.Place, (bank, _, ref _, ref vault) =>
                BankOperations.Sort(content, bank, sort.Place, sort.Tab, ref vault)
            );
        }

        var purchases = commands.Get<PlayerCommand<BuyBankTab>>();
        for (var index = 0; index < purchases.Length; index++)
        {
            var (actor, sequence, place) = (
                purchases[index].Actor,
                purchases[index].Sequence,
                purchases[index].Command.Place
            );
            var content = context.Content;
            Change(context, actor, sequence, place, (bank, owner, ref bag, ref vault) =>
                BankOperations.BuyTab(content, bank, place, owner, ref bag, ref vault, _reservations)
            );
        }

        var closes = commands.Get<PlayerCommand<CloseBank>>();
        for (var index = 0; index < closes.Length; index++)
        {
            var actor = closes[index].Actor;
            if (world.Entities.IsAlive(actor) && world.Has<BankSession>(actor) && world.Read<BankSession>(actor).IsOpen)
            {
                Close(context, actor);
            }
        }
    }

    // What was put into an account's part stays reachable when a game takes its tabs away.
    private bool HasShared(BankDefinition bank, EntityKey owner, ContentId<BankDefinition> id) =>
        bank.SharedTabs > 0 || _vaults.Holds(owner, id, BankPlace.Shared);

    private static long Total(in InventoryState bag, ContentId<ItemDefinition> item)
    {
        long total = 0;
        for (var slot = 0; slot < InventoryState.Capacity; slot++)
        {
            var stack = bag.GetSlot(slot);
            if (stack.Item.Equals(item))
            {
                total += stack.Amount;
            }
        }

        return total;
    }

    private delegate CommandRejectionReason? Operation(
        BankDefinition bank,
        EntityKey owner,
        ref InventoryState bag,
        ref BankVault vault
    );

    private static bool TryOpen(
        in SystemContext context,
        EntityHandle actor,
        out BankSession session,
        [NotNullWhen(true)] out BankDefinition? bank
    )
    {
        var world = context.World;
        session = default;
        bank = null;
        if (!world.Entities.IsAlive(actor) || !world.Has<BankSession>(actor))
        {
            return false;
        }

        session = world.Read<BankSession>(actor);
        return session.IsOpen && context.Content.Definitions.Banks.TryGet(session.Bank, out bank!);
    }

    private void View(in SystemContext context, EntityHandle actor, uint sequence, BankPlace place)
    {
        if (
            !TryOpen(context, actor, out var session, out var bank)
            || place is not (BankPlace.Personal or BankPlace.Shared)
            || (place == BankPlace.Shared && !HasShared(bank, context.World.Entities.Key(actor), session.Bank))
        )
        {
            Reject(context, actor, sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var owner = context.World.Entities.Key(actor);
        if (place == BankPlace.Shared && !_vaults.TryHold(owner, context.Tick.Tick))
        {
            Reject(context, actor, sequence, CommandRejectionReason.BankInUse);
            return;
        }

        if (place != BankPlace.Shared)
        {
            _vaults.Release(owner);
        }

        using (var write = context.World.Write<BankSession>(actor))
        {
            write.Value = session with { Viewing = place };
        }

        Show(context, actor, session.Bank, place);
    }

    private void Change(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        BankPlace place,
        Operation operation
    )
    {
        var world = context.World;

        // The shared part is only changed by who looks at it, and so holds it.
        if (
            !TryOpen(context, actor, out var session, out var bank)
            || !world.Has<InventoryState>(actor)
            || (place != BankPlace.Personal && (place != BankPlace.Shared || session.Viewing != BankPlace.Shared))
        )
        {
            Reject(context, actor, sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var owner = world.Entities.Key(actor);

        // One change on its way to storage per character, so no one can fill the queue of a slow database.
        if (_vaults.IsBusy(owner))
        {
            Reject(context, actor, sequence, CommandRejectionReason.RateLimited);
            return;
        }

        if (
            (place == BankPlace.Shared && !_vaults.TryHold(owner, context.Tick.Tick))
            || !_vaults.TryRead(owner, session.Bank, place, out var vault)
        )
        {
            Reject(context, actor, sequence, CommandRejectionReason.BankInUse);
            return;
        }

        var bag = world.Read<InventoryState>(actor);
        var before = bag;
        var old = vault;
        if (operation(bank, owner, ref bag, ref vault) is { } refusal)
        {
            Reject(context, actor, sequence, refusal);
            return;
        }

        // Sorting what is sorted changes nothing, and only needs to be answered.
        if (
            bag.Equals(before)
            && vault.Money == old.Money
            && vault.BoughtTabs == old.BoughtTabs
            && vault.Items.SequenceEqual(old.Items)
        )
        {
            Show(context, actor, session.Bank, place);
            return;
        }

        EquipmentState? equipment = world.Has<EquipmentState>(actor) ? world.Read<EquipmentState>(actor) : null;
        var currency = InventoryOperations.TryResolveCurrency(context.Content, out var money) ? money : default;
        var change = new BankChange(owner, context.Tick.Tick, before, bag, equipment, session.Bank, place, vault)
        {
            Currency = currency,

            // What the bag lost and the bank did not gain was paid away.
            Spent = currency.Equals(default)
                ? 0
                : (int)Math.Max(0, Total(before, currency) - Total(bag, currency) - (vault.Money - old.Money)),
        };
        if (!_vaults.TryRecord(in change))
        {
            Reject(context, actor, sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (!bag.Equals(before))
        {
            var failure = _items.Write(new ItemChangeContext(in context), actor, bag);
            if (failure != InventoryFailure.None)
            {
                Reject(
                    context,
                    actor,
                    sequence,
                    failure == InventoryFailure.ReservationConflict
                        ? CommandRejectionReason.ReservationConflict
                        : CommandRejectionReason.InvalidState
                );
                return;
            }
        }

        Show(context, actor, session.Bank, place);
    }

    // Closes a bank that may no longer stay open, and sends one that was just opened.
    private void Keep(in SystemContext context, EntityHandle actor, BankSession session)
    {
        var world = context.World;
        CommandRejectionReason? refusal = null;
        var gone =
            (world.Has<VitalPools>(actor) && world.Read<VitalPools>(actor).IsDead)
            || (world.Has<ZoneTransfer>(actor) && world.Read<ZoneTransfer>(actor).HasTarget)
            || !context.Content.Definitions.Banks.Contains(session.Bank.Value)
            || !world.Has<Position>(actor)
            || world.Read<Position>(actor) is var position
                && (
                    position.Map != session.Map
                    || position.Floor != Floors.Ground
                    || position.World.DistanceSquared(session.At) > (long)LeaveRange * LeaveRange
                );

        if (!gone)
        {
            if ((_reservations as TradeRegistry)?.IsTrading(world.Entities.Key(actor)) == true)
            {
                refusal = CommandRejectionReason.Trading;
            }
            else if (FightRules.InCombat(world, context.Tick, actor))
            {
                refusal = CommandRejectionReason.InCombat;
            }
            else if (
                !session.Shown && !_vaults.TryRead(world.Entities.Key(actor), session.Bank, BankPlace.Personal, out _)
            )
            {
                refusal = CommandRejectionReason.BankInUse;
            }
        }

        if (gone || refusal is not null)
        {
            Close(context, actor);
            if (refusal is { } reason)
            {
                Reject(context, actor, 0, reason);
            }
        }
        else if (!session.Shown)
        {
            using (var write = world.Write<BankSession>(actor))
            {
                write.Value = session with { Shown = true };
            }

            Show(context, actor, session.Bank, BankPlace.Personal);
        }
        else if (session.Viewing == BankPlace.Shared)
        {
            // Holding it again every tick is what keeps it.
            _ = _vaults.TryHold(world.Entities.Key(actor), context.Tick.Tick);
        }
    }

    private void Show(in SystemContext context, EntityHandle actor, ContentId<BankDefinition> bank, BankPlace place)
    {
        if (
            context.Events is not { } events
            || !_vaults.TryRead(context.World.Entities.Key(actor), bank, place, out var vault)
        )
        {
            return;
        }

        var shared =
            context.Content.Definitions.Banks.TryGet(bank, out var definition)
            && HasShared(definition, context.World.Entities.Key(actor), bank);
        var parts = Math.Max(1, (vault.Items.Count + BankShownEvent.MaxStacks - 1) / BankShownEvent.MaxStacks);
        var items = default(BankStackList);
        var count = 0;
        var part = 0;
        foreach (var (slot, stack) in vault.Items)
        {
            items[count++] = new BankStack(slot, stack.Item, stack.Amount);
            if (count == BankShownEvent.MaxStacks && part < parts - 1)
            {
                events.Emit(
                    new BankShownEvent(
                        actor,
                        bank,
                        place,
                        shared,
                        vault.Money,
                        vault.BoughtTabs,
                        part++,
                        parts,
                        items,
                        count,
                        context.Tick.Tick
                    )
                );
                (items, count) = (default, 0);
            }
        }

        events.Emit(
            new BankShownEvent(
                actor,
                bank,
                place,
                shared,
                vault.Money,
                vault.BoughtTabs,
                part,
                parts,
                items,
                count,
                context.Tick.Tick
            )
        );
    }

    private void Close(in SystemContext context, EntityHandle actor)
    {
        _vaults.Release(context.World.Entities.Key(actor));
        using (var write = context.World.Write<BankSession>(actor))
        {
            write.Value = default;
        }

        context.Events?.Emit(new BankClosedEvent(actor, context.Tick.Tick));
    }

    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
