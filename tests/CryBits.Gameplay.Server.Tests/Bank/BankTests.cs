using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Bank;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Bank;

/// <summary>Banks: what may move where, what is refused, and that nothing is lost or copied.</summary>
public sealed class BankTests
{
    private static readonly EntityKey Owner = CoreSystemTestKit.Key(1);

    /// <summary>A deposit stacks, a withdrawal brings it back, and money is a balance.</summary>
    [Fact]
    public void Items_and_money_go_in_and_come_back()
    {
        var content = InventoryTestKit.NewContent();
        var bank = content.Definitions.Banks.Get(InventoryTestKit.Vault);
        var bag = InventoryTestKit.Inventory((InventoryTestKit.Rock, 5), (InventoryTestKit.Gold, 30));
        var vault = BankVault.Empty;

        Assert.Null(BankOperations.Move(content, bank, Deposit(0, 3), ref bag, ref vault));
        Assert.Null(BankOperations.Move(content, bank, Deposit(0, 2), ref bag, ref vault));
        Assert.Equal(new ItemStack(InventoryTestKit.Rock, 5), vault.Slot(0));
        Assert.True(bag.GetSlot(0).IsEmpty);

        Assert.Null(
            BankOperations.MoveMoney(
                content,
                bank,
                new(BankPlace.Personal, 20, Withdraw: false),
                Owner,
                ref bag,
                ref vault
            )
        );
        Assert.Equal((20, 10), (vault.Money, bag.GetSlot(1).Amount));
        Assert.Equal(
            CommandRejectionReason.NotEnoughCurrency,
            BankOperations.MoveMoney(
                content,
                bank,
                new(BankPlace.Personal, 21, Withdraw: true),
                Owner,
                ref bag,
                ref vault
            )
        );

        var back = new MoveBankItem(BankPlace.Personal, 0, BankPlace.Bag, MoveBankItem.AnySlot, 5, 0);
        Assert.Null(BankOperations.Move(content, bank, back, ref bag, ref vault));
        Assert.Empty(vault.Items);
    }

    /// <summary>A slot a trade reserves is never deposited or written by a bank move.</summary>
    [Fact]
    public void A_reserved_bag_slot_is_refused()
    {
        var content = InventoryTestKit.NewContent();
        var bank = content.Definitions.Banks.Get(InventoryTestKit.Vault);
        var bag = InventoryTestKit.Inventory((InventoryTestKit.Rock, 5), (InventoryTestKit.Gold, 5));
        var vault = BankVault.Empty;
        var reserved = new StubReservations(0);

        Assert.Equal(
            CommandRejectionReason.ReservationConflict,
            BankOperations.Move(content, bank, Deposit(0, 2), ref bag, ref vault, reserved, Owner)
        );
        Assert.Equal(InventoryTestKit.Inventory((InventoryTestKit.Rock, 5), (InventoryTestKit.Gold, 5)), bag);
        Assert.Empty(vault.Items);
    }

    /// <summary>A full bank refuses the whole deposit, and nothing changes.</summary>
    [Fact]
    public void A_deposit_that_does_not_fit_changes_nothing()
    {
        var content = InventoryTestKit.NewContent();
        var bank = content.Definitions.Banks.Get(InventoryTestKit.Vault);
        var vault = BankVault.Empty;
        for (var slot = 0; slot < 4; slot++)
        {
            vault = vault.With(slot, new ItemStack(InventoryTestKit.Sword, 1));
        }

        var bag = InventoryTestKit.Inventory((InventoryTestKit.Rock, 5));
        var (before, held) = (bag, vault);

        Assert.Equal(
            CommandRejectionReason.BankFull,
            BankOperations.Move(content, bank, Deposit(0, 5), ref bag, ref vault)
        );
        Assert.Equal((before, held), (bag, vault));
    }

    /// <summary>A bound item stays with its character: the own part takes it, the account's does not.</summary>
    [Fact]
    public void The_shared_part_refuses_a_bound_item()
    {
        var content = InventoryTestKit.NewContent();
        var bank = content.Definitions.Banks.Get(InventoryTestKit.Vault);
        var bag = InventoryTestKit.Inventory((InventoryTestKit.MageStaff, 1));
        var vault = BankVault.Empty;

        var shared = new MoveBankItem(BankPlace.Bag, 0, BankPlace.Shared, MoveBankItem.AnySlot, 1, 0);
        Assert.Equal(CommandRejectionReason.BankBound, BankOperations.Move(content, bank, shared, ref bag, ref vault));
        Assert.Null(BankOperations.Move(content, bank, Deposit(0, 1), ref bag, ref vault));
    }

    /// <summary>A bought tab costs more each time, is added once paid, and no more than are for sale.</summary>
    [Fact]
    public void A_tab_is_bought_with_the_money_in_the_bag()
    {
        var content = InventoryTestKit.NewContent();
        var bank = content.Definitions.Banks.Get(InventoryTestKit.Vault);
        var bag = InventoryTestKit.Inventory((InventoryTestKit.Gold, 15));
        var vault = BankVault.Empty;

        Assert.Null(BankOperations.BuyTab(content, bank, BankPlace.Personal, Owner, ref bag, ref vault));
        Assert.Equal(
            (1, 8, 5),
            (vault.BoughtTabs, BankOperations.Capacity(bank, BankPlace.Personal, vault), bag.GetSlot(0).Amount)
        );
        Assert.Equal(
            CommandRejectionReason.InvalidState,
            BankOperations.BuyTab(content, bank, BankPlace.Personal, Owner, ref bag, ref vault)
        );
    }

    /// <summary>Sorting stacks what is alike in one tab and leaves the other tabs as they are.</summary>
    [Fact]
    public void Sort_stacks_and_orders_one_tab()
    {
        var content = InventoryTestKit.NewContent();
        var bank = content.Definitions.Banks.Get(InventoryTestKit.Vault);
        var vault = (BankVault.Empty with { BoughtTabs = 1 })
            .With(1, new ItemStack(InventoryTestKit.Rock, 3))
            .With(3, new ItemStack(InventoryTestKit.Rock, 4))
            .With(5, new ItemStack(InventoryTestKit.Sword, 1));

        Assert.Null(BankOperations.Sort(content, bank, BankPlace.Personal, 0, ref vault));

        Assert.Equal(new ItemStack(InventoryTestKit.Rock, 5), vault.Slot(0));
        Assert.Equal(new ItemStack(InventoryTestKit.Rock, 2), vault.Slot(1));
        Assert.Equal(new ItemStack(InventoryTestKit.Sword, 1), vault.Slot(5));
        Assert.Equal(3, vault.Items.Count);
    }

    /// <summary>A deposit goes to the tab looked at, even when another holds a stack with room.</summary>
    [Fact]
    public void A_deposit_lands_in_the_tab_looked_at()
    {
        var content = InventoryTestKit.NewContent();
        var bank = content.Definitions.Banks.Get(InventoryTestKit.Vault);
        var bag = InventoryTestKit.Inventory((InventoryTestKit.Rock, 2));
        var vault = (BankVault.Empty with { BoughtTabs = 1 }).With(0, new ItemStack(InventoryTestKit.Rock, 1));

        var deposit = new MoveBankItem(BankPlace.Bag, 0, BankPlace.Personal, MoveBankItem.AnySlot, 2, 1);
        Assert.Null(BankOperations.Move(content, bank, deposit, ref bag, ref vault));

        Assert.Equal(new ItemStack(InventoryTestKit.Rock, 2), vault.Slot(4));
        Assert.Equal(1, vault.Slot(0).Amount);
    }

    /// <summary>The maker's rules: a forbidden item, a bank's own stack size and a fee per deposit.</summary>
    [Fact]
    public void Forbidden_items_stack_size_and_fee_follow_the_definition()
    {
        var content = InventoryTestKit.NewContent();
        var bank = content.Definitions.Banks.Get(InventoryTestKit.Vault) with
        {
            StackSize = 8,
            Fee = 3,
            Forbidden = [InventoryTestKit.Sword],
        };
        var bag = InventoryTestKit.Inventory(
            (InventoryTestKit.Rock, 5),
            (InventoryTestKit.Rock, 5),
            (InventoryTestKit.Sword, 1),
            (InventoryTestKit.Gold, 7)
        );
        var vault = BankVault.Empty;

        Assert.Equal(
            CommandRejectionReason.BankRefused,
            BankOperations.Move(content, bank, Deposit(2, 1), ref bag, ref vault)
        );
        Assert.Null(BankOperations.Move(content, bank, Deposit(0, 5), ref bag, ref vault));
        Assert.Null(BankOperations.Move(content, bank, Deposit(1, 3), ref bag, ref vault));
        Assert.Equal((8, 1), (vault.Slot(0).Amount, bag.GetSlot(3).Amount));

        // The fee cannot be paid: nothing moves.
        var before = (bag, vault);
        Assert.Equal(
            CommandRejectionReason.NotEnoughCurrency,
            BankOperations.Move(content, bank, Deposit(1, 2), ref bag, ref vault)
        );
        Assert.Equal(before, (bag, vault));

        // Out again, the bag splits by its own stack size.
        var take = new MoveBankItem(BankPlace.Personal, 0, BankPlace.Bag, MoveBankItem.AnySlot, 8, 0);
        Assert.Null(BankOperations.Move(content, bank, take, ref bag, ref vault));
        Assert.All(Enumerable.Range(0, InventoryState.Capacity).Select(bag.GetSlot), stack =>
            Assert.True(stack.Amount <= InventoryTestKit.RockMaxStack || stack.Item == InventoryTestKit.Gold)
        );
    }

    /// <summary>Dragging a bank stack onto another item in the bag deposits that item, so it costs the fee.</summary>
    [Fact]
    public void Trading_places_with_a_bag_stack_costs_the_fee()
    {
        var content = InventoryTestKit.NewContent();
        var bank = content.Definitions.Banks.Get(InventoryTestKit.Vault) with { Fee = 3 };
        var trade = new MoveBankItem(BankPlace.Personal, 0, BankPlace.Bag, 0, 1, 0);
        var vault = BankVault.Empty.With(0, new ItemStack(InventoryTestKit.Sword, 1));

        var poor = InventoryTestKit.Inventory((InventoryTestKit.Rock, 2));
        var held = vault;
        Assert.Equal(
            CommandRejectionReason.NotEnoughCurrency,
            BankOperations.Move(content, bank, trade, ref poor, ref held)
        );
        Assert.Equal((InventoryTestKit.Inventory((InventoryTestKit.Rock, 2)), vault), (poor, held));

        var bag = InventoryTestKit.Inventory((InventoryTestKit.Rock, 2), (InventoryTestKit.Gold, 7));
        Assert.Null(BankOperations.Move(content, bank, trade, ref bag, ref vault));
        Assert.Equal(new ItemStack(InventoryTestKit.Rock, 2), vault.Slot(0));
        Assert.Equal((InventoryTestKit.Sword, 4), (bag.GetSlot(0).Item, bag.GetSlot(1).Amount));
    }

    /// <summary>A game that takes the account tabs away keeps what was in them reachable.</summary>
    [Fact]
    public void What_lies_in_a_removed_account_part_can_still_be_taken()
    {
        var content = InventoryTestKit.NewContent();
        var bank = content.Definitions.Banks.Get(InventoryTestKit.Vault) with { SharedTabs = 0 };
        var vault = BankVault.Empty.With(0, new ItemStack(InventoryTestKit.Sword, 1));
        var bag = InventoryTestKit.Inventory((InventoryTestKit.Rock, 1));

        Assert.NotNull(
            BankOperations.Move(
                content,
                bank,
                new(BankPlace.Bag, 0, BankPlace.Shared, MoveBankItem.AnySlot, 1, 0),
                ref bag,
                ref vault
            )
        );
        Assert.Null(
            BankOperations.Move(
                content,
                bank,
                new(BankPlace.Shared, 0, BankPlace.Bag, MoveBankItem.AnySlot, 1, 0),
                ref bag,
                ref vault
            )
        );
        Assert.Empty(vault.Items);
    }

    /// <summary>What lies beyond a bank that was made smaller can still be taken, and nothing put there.</summary>
    [Fact]
    public void A_smaller_bank_still_gives_back_what_it_held()
    {
        var content = InventoryTestKit.NewContent();
        var bank = content.Definitions.Banks.Get(InventoryTestKit.Vault);
        var vault = BankVault.Empty.With(9, new ItemStack(InventoryTestKit.Sword, 1));
        var bag = InventoryTestKit.Inventory((InventoryTestKit.Rock, 1));

        var put = new MoveBankItem(BankPlace.Bag, 0, BankPlace.Personal, 9, 1, 0);
        Assert.NotNull(BankOperations.Move(content, bank, put, ref bag, ref vault));
        var take = new MoveBankItem(BankPlace.Personal, 9, BankPlace.Bag, MoveBankItem.AnySlot, 1, 0);
        Assert.Null(BankOperations.Move(content, bank, take, ref bag, ref vault));
        Assert.Empty(vault.Items);
    }

    /// <summary>Two characters of one account: the second may look at the shared part only when the first left it.</summary>
    [Fact]
    public void The_shared_part_is_one_characters_at_a_time()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var first = Opened(zone, 1);
        var second = Opened(zone, 2);

        zone.AddCommand(new PlayerCommand<ViewBank>(first, 1, new ViewBank(BankPlace.Shared)));
        zone.RunPhase(SystemPhase.Simulation, 2);
        zone.AddCommand(new PlayerCommand<ViewBank>(second, 1, new ViewBank(BankPlace.Shared)));
        zone.RunPhase(SystemPhase.Simulation, 3);
        Assert.Equal(BankPlace.Personal, zone.World.Read<BankSession>(second).Viewing);

        zone.AddCommand(
            new PlayerCommand<MoveBankItem>(
                second,
                2,
                new MoveBankItem(BankPlace.Bag, 0, BankPlace.Shared, MoveBankItem.AnySlot, 1, 0)
            )
        );
        zone.RunPhase(SystemPhase.Simulation, 4);
        Assert.Equal(new ItemStack(InventoryTestKit.Rock, 3), zone.World.Read<InventoryState>(second).GetSlot(0));

        zone.AddCommand(new PlayerCommand<CloseBank>(first, 3, default));
        zone.RunPhase(SystemPhase.Simulation, 5);
        zone.AddCommand(new PlayerCommand<ViewBank>(second, 3, new ViewBank(BankPlace.Shared)));
        zone.RunPhase(SystemPhase.Simulation, 6);
        Assert.Equal(BankPlace.Shared, zone.World.Read<BankSession>(second).Viewing);
    }

    private static MoveBankItem Deposit(int slot, int amount) =>
        new(BankPlace.Bag, slot, BankPlace.Personal, MoveBankItem.AnySlot, amount, 0);

    private static EntityHandle Opened(InventoryZone zone, int key)
    {
        var player = zone.AddPlayer(
            key,
            new TilePosition(1, 1),
            inventory: InventoryTestKit.Inventory((InventoryTestKit.Rock, 3))
        );
        BankSystem.Open(zone.World, zone.Content, player, InventoryTestKit.Vault);
        zone.RunPhase(SystemPhase.Simulation, 1);
        return player;
    }
}
