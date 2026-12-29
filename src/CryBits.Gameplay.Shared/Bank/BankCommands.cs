using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Bank;

/// <summary>Move units between the bag and the open bank, or between two squares of one part of it.</summary>
/// <param name="From">Where they are.</param>
/// <param name="FromSlot">The square they are in, counted across tabs.</param>
/// <param name="To">Where they go.</param>
/// <param name="ToSlot">The square, or <see cref="AnySlot"/> to let the server choose.</param>
/// <param name="Amount">How many.</param>
/// <param name="Tab">The tab to try first when the server chooses the square.</param>
[Command("rpg.bank_move")]
public readonly partial record struct MoveBankItem(
    BankPlace From,
    int FromSlot,
    BankPlace To,
    int ToSlot,
    int Amount,
    int Tab
) : ICheckedCommand
{
    /// <summary>The square that means "wherever it fits".</summary>
    public const int AnySlot = -1;

    /// <summary>The most squares one place can have.</summary>
    public const int MaxSlots = 512;

    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.Slot(FromSlot, MaxSlots, nameof(FromSlot));
        if (ToSlot != AnySlot)
        {
            CommandGuard.Slot(ToSlot, MaxSlots, nameof(ToSlot));
        }

        CommandGuard.Slot(Tab, MaxSlots, nameof(Tab));
        CommandGuard.Amount(Amount, nameof(Amount));
    }
}

/// <summary>Put money into the open bank, or take it out.</summary>
/// <param name="Place">The part of the bank.</param>
/// <param name="Amount">How much.</param>
/// <param name="Withdraw">Whether it comes out of the bank.</param>
[Command("rpg.bank_money")]
public readonly partial record struct MoveBankMoney(BankPlace Place, int Amount, bool Withdraw) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check() => CommandGuard.Amount(Amount, nameof(Amount));
}

/// <summary>Look at a part of the open bank. The shared part is one character's while they look at it.</summary>
/// <param name="Place">The part.</param>
[Command("rpg.bank_view")]
public readonly partial record struct ViewBank(BankPlace Place);

/// <summary>Stack and order one tab.</summary>
/// <param name="Place">The part of the bank.</param>
/// <param name="Tab">The tab, from zero.</param>
[Command("rpg.bank_sort")]
public readonly partial record struct SortBank(BankPlace Place, int Tab) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check() => CommandGuard.Slot(Tab, MoveBankItem.MaxSlots, nameof(Tab));
}

/// <summary>Buy one more tab with the money in the bag.</summary>
/// <param name="Place">The part of the bank.</param>
[Command("rpg.bank_buy_tab")]
public readonly partial record struct BuyBankTab(BankPlace Place);

/// <summary>Close the open bank.</summary>
[Command("rpg.bank_close")]
public readonly partial record struct CloseBank;
