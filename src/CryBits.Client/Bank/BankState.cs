using System.Collections.Immutable;
using CryBits.Client.Events;
using CryBits.Client.Interface;
using CryBits.Client.Inventory;
using CryBits.Client.Items;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Bank;

namespace CryBits.Client.Bank;

/// <summary>The part of an open bank the player looks at, as the server last sent it.</summary>
/// <param name="Bank">The bank.</param>
/// <param name="Place">The part.</param>
/// <param name="HasShared">Whether the account's part can be looked at.</param>
/// <param name="Money">The money in it.</param>
/// <param name="BoughtTabs">The tabs bought for it.</param>
/// <param name="Items">Every occupied square.</param>
public sealed record BankContents(
    ContentId<BankDefinition> Bank,
    BankPlace Place,
    bool HasShared,
    int Money,
    int BoughtTabs,
    ImmutableArray<BankStack> Items
);

/// <summary>The bank the player has open, and how they look at it.</summary>
public sealed class BankState(ScreenContext context) : ScreenPart(context), InventoryWindow.IBank
{
    // Zero stands for everything.
    private static readonly int[] Steps = [0, 1000, 100, 10, 1];

    private readonly List<BankStack> _arriving = [];
    private int _step;

    /// <summary>The open bank's part, or <see langword="null"/> when none is open.</summary>
    public BankContents? Current
    {
        get;
        private set
        {
            field = value;
            Context.Changed();
        }
    }

    /// <inheritdoc />
    public ContentId<BankDefinition>? Open => Current?.Bank;

    /// <inheritdoc />
    public bool Deposit(ItemGrids grids, int inventorySlot, int amount)
    {
        ArgumentNullException.ThrowIfNull(grids);
        if (Current is not { } bank)
        {
            return false;
        }

        return grids.Send([ItemGridKind.Inventory, ItemGridKind.Bank], () =>
            Context.Session.Commands.SendModuleCommandAsync(
                new MoveBankItem(BankPlace.Bag, inventorySlot, bank.Place, MoveBankItem.AnySlot, Take(amount), Tab)
            )
        );
    }

    /// <summary>The tab looked at, from zero.</summary>
    public int Tab
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            Context.Changed();
        }
    }

    /// <summary>What the player searches for, in the bag and in the bank.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>How much one click moves; zero for everything.</summary>
    public int Step => Steps[_step];

    /// <summary>Picks the next amount.</summary>
    public void NextStep()
    {
        _step = (_step + 1) % Steps.Length;
        Context.Changed();
    }

    /// <summary>How many of a number of things one move takes.</summary>
    public int Take(int have) => Step == 0 ? have : Math.Min(Step, have);

    /// <summary>Whether an item's name is what the player searches for.</summary>
    public bool Matches(string name) =>
        Current is null || Search.Length == 0 || name.Contains(Search, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Closes the window and tells the server.</summary>
    public void Leave()
    {
        if (Current is null)
        {
            return;
        }

        Forget();
        _ = Context.Requests.Run(async () => await Context.Session.Commands.SendModuleCommandAsync(new CloseBank()));
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        if (raised.Subject != Context.Player.Key)
        {
            return;
        }

        switch (raised)
        {
            case BankShownRaised shown when shown.Bank is { } part:
                Receive(part);
                break;
            case BankClosedRaised:
                Forget();
                break;
        }
    }

    private void Forget()
    {
        Tab = 0;
        Search = string.Empty;
        Current = null;
    }

    // A full part arrives in pieces, and is only shown once it is whole.
    private void Receive(BankShownEvent part)
    {
        if (part.Part == 0)
        {
            _arriving.Clear();
        }

        for (var index = 0; index < part.Count; index++)
        {
            _arriving.Add(part.Items[index]);
        }

        if (part.Part != part.Parts - 1)
        {
            return;
        }

        if (Current is not { } shown || shown.Bank != part.Bank || shown.Place != part.Place)
        {
            Tab = 0;
            Search = string.Empty;
        }

        Current = new BankContents(part.Bank, part.Place, part.HasShared, part.Money, part.BoughtTabs, [.. _arriving]);
    }
}
