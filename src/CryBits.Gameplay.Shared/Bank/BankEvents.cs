using System.Runtime.CompilerServices;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Bank;

/// <summary>One occupied square of a bank.</summary>
/// <param name="Slot">The square, counted across tabs.</param>
/// <param name="Item">The item.</param>
/// <param name="Amount">How many.</param>
public readonly record struct BankStack(int Slot, ContentId<ItemDefinition> Item, int Amount);

/// <summary>The inline storage of the squares one <see cref="BankShownEvent"/> carries.</summary>
[InlineArray(BankShownEvent.MaxStacks)]
public struct BankStackList
{
    private BankStack _element0;
}

/// <summary>A fact for one player: what their open bank holds, sent on opening and after every change.</summary>
/// <remarks>A full bank takes several events of one tick; the last one completes the picture.</remarks>
/// <param name="Entity">The player.</param>
/// <param name="Bank">The bank.</param>
/// <param name="Place">The part these squares are of.</param>
/// <param name="HasShared">Whether the account's part can be looked at.</param>
/// <param name="Money">The money in that part.</param>
/// <param name="BoughtTabs">The tabs bought for that part.</param>
/// <param name="Part">Which event of the picture this is, from zero.</param>
/// <param name="Parts">How many events the picture takes.</param>
/// <param name="Items">Occupied squares, valid for the first <paramref name="Count"/> entries.</param>
/// <param name="Count">The number of squares in <paramref name="Items"/>.</param>
/// <param name="Tick">The tick.</param>
[Event("rpg.bank_shown")]
public readonly partial record struct BankShownEvent(
    EntityHandle Entity,
    ContentId<BankDefinition> Bank,
    BankPlace Place,
    bool HasShared,
    int Money,
    int BoughtTabs,
    int Part,
    int Parts,
    BankStackList Items,
    int Count,
    Tick Tick
)
{
    /// <summary>The most squares one event carries.</summary>
    public const int MaxStacks = 16;
}

/// <summary>A fact for one player: their bank closed.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Tick">The tick.</param>
[Event("rpg.bank_shut")]
public readonly partial record struct BankClosedEvent(EntityHandle Entity, Tick Tick);
