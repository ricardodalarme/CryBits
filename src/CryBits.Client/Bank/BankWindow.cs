using System.Globalization;
using CryBits.Client.Interface;
using CryBits.Client.Items;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Gameplay.Shared.Bank;
using Gum.Forms.Controls;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Bank;

/// <summary>The open bank: one part of it, a tab at a time or what a search finds.</summary>
public sealed class BankWindow : ClientWindow
{
    /// <summary>The list of the bank's squares.</summary>
    public const string BankGrid = ItemGridNames.Bank;

    private readonly ItemGrids _grids;

    // The bank square behind each square shown.
    private readonly List<int> _slots = [];
    private TextBox? _search;
    private string _typed = string.Empty;
    private bool _wasTyping;

    /// <summary>Creates the window.</summary>
    public BankWindow(ScreenContext context)
        : base(context)
    {
        _grids = ItemGrids.Of(context);
        _grids.Watch(() => State.Current);
        _grids.Take(ItemGridNames.Inventory, BankGrid, DepositByDrop);
        _grids.Take(BankGrid, ItemGridNames.Inventory, WithdrawByDrop);
        _grids.Take(BankGrid, BankGrid, MoveByDrop);
    }

    private BankState State => Context.State<BankState>();

    private BankContents? Current => State.Current;

    private BankDefinition? Definition =>
        Current is { } shown && Context.Content.Definitions.Banks.TryGet(shown.Bank, out var bank) ? bank : null;

    /// <inheritdoc />
    public override bool IsOpen
    {
        get => Current is not null;
        set
        {
            if (!value)
            {
                State.Leave();
            }
        }
    }

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Items;

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Flags["window.bank"] = () => IsOpen;
        // An account part emptied after its tabs were removed keeps its buttons while it is looked at.
        bindings.Flags["bank.shared.visible"] = () => Current is { HasShared: true } or { Place: BankPlace.Shared };
        bindings.Flags["bank.mine.open"] = () => Current is { Place: BankPlace.Personal, HasShared: true };
        bindings.Flags["bank.shared.open"] = () => Current is { Place: BankPlace.Shared };
        bindings.Flags["bank.tabs.visible"] = () => Tabs() > 1;
        bindings.Flags["bank.buy.visible"] = () => TabPrice() is not null;
        bindings.Actions["rpg.close_bank"] = () => IsOpen = false;
        bindings.Actions["rpg.bank_mine"] = () => Look(BankPlace.Personal);
        bindings.Actions["rpg.bank_account"] = () => Look(BankPlace.Shared);
        bindings.Actions["rpg.bank_clear"] = () =>
        {
            State.Search = string.Empty;
            Context.Changed();
        };
        bindings.Actions["rpg.bank_tab"] = () => State.Tab = (State.Tab + 1) % Math.Max(1, Tabs());
        bindings.Actions["rpg.bank_buy_tab"] = BuyTab;
        bindings.Actions["rpg.bank_sort"] = Sort;
        bindings.Actions["rpg.bank_amount"] = () => Context.State<BankState>().NextStep();
        bindings.Actions["rpg.bank_deposit"] = () => MoveMoney(withdraw: false);
        bindings.Actions["rpg.bank_withdraw"] = () => MoveMoney(withdraw: true);
        bindings.Values["hud.bank_title"] = Title;
        bindings.Values["bank.mine"] = () => Context.Texts.Local("ui.bank.personal", "My bank");
        bindings.Values["bank.account"] = () => Context.Texts.Local("ui.bank.shared", "Account bank");
        bindings.Values["bank.tab"] = TabName;
        bindings.Lists["bank.tab_icon"] = TabIcon;
        bindings.Values["bank.buy_tab"] = () =>
            Context.Texts.Format("ui.bank.buy_tab", "New tab: {0} gold", TabPrice() ?? 0);
        bindings.Values["bank.search"] = () => Context.Texts.Local("ui.bank.search", "Search bag and bank");
        bindings.Values["bank.sort"] = () => Context.Texts.Local("ui.bank.sort", "Sort");
        bindings.Values["bank.money"] = () =>
            Context.Texts.Format("ui.bank.money", "In the bank: {0} gold", Current?.Money ?? 0);
        bindings.Values["bank.amount"] = () =>
            State.Step == 0
                ? Context.Texts.Local("ui.bank.all", "All")
                : State.Step.ToString(CultureInfo.InvariantCulture);
        bindings.Values["bank.deposit"] = () => Context.Texts.Local("ui.bank.deposit", "Deposit");
        bindings.Values["bank.withdraw"] = () => Context.Texts.Local("ui.bank.withdraw", "Withdraw");
        bindings.Lists[BankGrid] = Rows;
        _grids.Declare(bindings, BankGrid, ItemGridKind.Bank, "bank", () =>
            Context.Texts.Local("ui.bank.hint", "Click to take. Drag items in and out.")
        );
    }

    /// <inheritdoc />
    public override void Shown(string screen, GumInterface ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        _search = screen == "Hud" && ui.ElementOrNull("BankSearch") is not null ? ui.TextBox("BankSearch") : null;
    }

    /// <inheritdoc />
    public override bool ReadCapturedKeys(ScreenKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);

        // A box the player is typing in keeps every key. It gives up the focus on Enter before this runs, and
        // that Enter must not also open the chat.
        if (!IsOpen || _search is not { } box || !(box.IsFocused || _wasTyping))
        {
            return false;
        }

        if (keys.Pressed(Keys.Escape) || keys.Pressed(Keys.Enter))
        {
            box.IsFocused = false;
            _wasTyping = false;
            return true;
        }

        return box.IsFocused;
    }

    /// <inheritdoc />
    public override void Update()
    {
        if (_search is not { } box)
        {
            return;
        }

        _wasTyping = box.IsFocused;
        if (!IsOpen)
        {
            box.IsFocused = false;
        }

        var typed = box.Text ?? string.Empty;
        if (typed != _typed && IsOpen)
        {
            _typed = State.Search = typed;
            Context.Changed();
        }
        else if (typed != State.Search)
        {
            // Cleared by the button, another part of the bank, or closing.
            _typed = box.Text = State.Search;
            Context.Changed();
        }
    }

    private int Tabs()
    {
        if (Current is not { } shown || Definition is not { } bank)
        {
            return 0;
        }

        var free = shown.Place == BankPlace.Shared ? bank.SharedTabs : bank.Tabs;
        var tabs = Math.Min(free + shown.BoughtTabs, BankDefinition.MaxTabs);

        // What a game that made its banks smaller left beyond the end is still there to take.
        return shown.Items.IsEmpty
            ? tabs
            : Math.Max(tabs, (shown.Items.Max(static stack => stack.Slot) / bank.TabSlots) + 1);
    }

    private long? TabPrice()
    {
        if (Current is not { } shown || Definition is not { } bank || shown.BoughtTabs >= bank.BuyableTabs)
        {
            return null;
        }

        var free = shown.Place == BankPlace.Shared ? bank.SharedTabs : bank.Tabs;
        return free + shown.BoughtTabs >= BankDefinition.MaxTabs ? null : (long)bank.TabPrice * (shown.BoughtTabs + 1);
    }

    private string Title() =>
        Definition is { } bank ? Context.Texts.Text(bank.Name) : Context.Texts.Local("ui.hud.bank_title", "Bank");

    private List<ListEntry> Rows()
    {
        _slots.Clear();
        if (Current is not { } shown || Definition is not { } bank)
        {
            return [];
        }

        var held = shown.Items.ToDictionary(static stack => stack.Slot);
        State.Tab = Math.Clamp(State.Tab, 0, Math.Max(0, Tabs() - 1));
        if (State.Search.Length == 0)
        {
            _slots.AddRange(Enumerable.Range(State.Tab * bank.TabSlots, bank.TabSlots));
        }
        else
        {
            // A search looks through every tab, and shows as many finds as one tab holds.
            _slots.AddRange(
                shown
                    .Items.Where(stack => State.Matches(Context.Names.Item(stack.Item)))
                    .Take(bank.TabSlots)
                    .Select(static stack => stack.Slot)
            );
        }

        var rows = new List<ListEntry>(bank.TabSlots);
        foreach (var slot in _slots)
        {
            if (
                !held.TryGetValue(slot, out var stack)
                || !Context.Content.Definitions.Items.TryGet(stack.Item, out var item)
            )
            {
                rows.Add(Empty());
                continue;
            }

            var at = stack;
            rows.Add(
                new ListEntry(
                    $"{Context.Texts.Text(item.Name)} x{stack.Amount}",
                    () => Withdraw(at),
                    new ItemSlot(
                        item.Icon,
                        stack.Amount > 1 ? stack.Amount.ToString(CultureInfo.InvariantCulture) : string.Empty,
                        ItemText.Describe(Context, item, Context.Texts.Local("ui.bank.hint_take", "Click to take")),
                        ItemLooks.Rarity(Context.Content, item),
                        Accent: ItemLooks.Tint(Context.Content, item)
                    )
                )
            );
        }

        while (rows.Count < bank.TabSlots)
        {
            rows.Add(Empty());
        }

        return rows;

        static ListEntry Empty() => new(string.Empty, () => { }, new ItemSlot(null, IsEmpty: true));
    }

    private bool Send<T>(T command)
        where T : struct =>
        _grids.Send([ItemGridKind.Bank, ItemGridKind.Inventory], () =>
            Context.Session.Commands.SendModuleCommandAsync(command)
        );

    private void Look(BankPlace place)
    {
        if (Current is { } shown && shown.Place != place)
        {
            Send(new ViewBank(place));
        }
    }

    // What the maker called the tab looked at, when they named it.
    private BankTabLook? Look() =>
        Definition is { } bank && State.Tab >= 0 && State.Tab < bank.TabLooks.Length ? bank.TabLooks[State.Tab] : null;

    private string TabName()
    {
        var count = Tabs();
        return Look() is { } look
            ? $"{Context.Texts.Text(look.Name)} {State.Tab + 1}/{count}"
            : Context.Texts.Format("ui.bank.tab", "Tab {0}/{1}", State.Tab + 1, count);
    }

    private IReadOnlyList<ListEntry> TabIcon() =>
        Current is not null && Look() is { Icon.IsEmpty: false } look
            ?
            [
                new ListEntry(
                    TabName(),
                    () => State.Tab = (State.Tab + 1) % Math.Max(1, Tabs()),
                    new ItemSlot(look.Icon, Tooltip: TabName())
                ),
            ]
            : [];

    private void BuyTab()
    {
        if (Current is { } shown)
        {
            Send(new BuyBankTab(shown.Place));
        }
    }

    private void Sort()
    {
        if (Current is { } shown)
        {
            Send(new SortBank(shown.Place, State.Tab));
        }
    }

    private void Withdraw(BankStack stack)
    {
        if (Current is { } shown)
        {
            Send(
                new MoveBankItem(
                    shown.Place,
                    stack.Slot,
                    BankPlace.Bag,
                    MoveBankItem.AnySlot,
                    State.Take(stack.Amount),
                    0
                )
            );
        }
    }

    // The bank square a drop lands on; a search shows finds, not squares, so the server chooses there.
    private int Target(int index) =>
        State.Search.Length == 0 && index >= 0 && index < _slots.Count ? _slots[index] : MoveBankItem.AnySlot;

    private bool DepositByDrop(ItemGridDrop drop) =>
        Current is { } shown
        && Context.Self?.Inventory is { } inventory
        && ItemGrids.TrySlot(inventory, drop.FromIndex, out var slot)
        && !slot.IsEmpty
        && Send(
            new MoveBankItem(
                BankPlace.Bag,
                drop.FromIndex,
                shown.Place,
                Target(drop.ToIndex),
                Part(slot.Amount, drop.Split),
                State.Tab
            )
        );

    private bool WithdrawByDrop(ItemGridDrop drop) =>
        Current is { } shown
        && Find(drop.FromIndex) is { } stack
        && Send(
            new MoveBankItem(shown.Place, stack.Slot, BankPlace.Bag, drop.ToIndex, Part(stack.Amount, drop.Split), 0)
        );

    private bool MoveByDrop(ItemGridDrop drop) =>
        drop.FromIndex != drop.ToIndex
        && Current is { } shown
        && Find(drop.FromIndex) is { } stack
        && Target(drop.ToIndex) is >= 0 and var to
        && Send(new MoveBankItem(shown.Place, stack.Slot, shown.Place, to, Part(stack.Amount, drop.Split), State.Tab));

    private BankStack? Find(int index)
    {
        if (Current is not { } shown || index < 0 || index >= _slots.Count)
        {
            return null;
        }

        foreach (var stack in shown.Items)
        {
            if (stack.Slot == _slots[index])
            {
                return stack;
            }
        }

        return null;
    }

    private int Part(int amount, bool split) => split ? Math.Max(1, amount / 2) : State.Take(amount);

    private void MoveMoney(bool withdraw)
    {
        if (Current is not { } shown)
        {
            return;
        }

        // Asking for more than there is moves what there is.
        var amount = State.Take((int)Math.Min(withdraw ? shown.Money : Gold(), int.MaxValue));
        if (amount <= 0)
        {
            _grids.Say(ItemGridKind.Bank, Context.Texts.Local("ui.bank.no_money", "There is no gold to move."));
            return;
        }

        Send(new MoveBankMoney(shown.Place, amount, withdraw));
    }

    // Money is the currency item in the bag.
    private long Gold()
    {
        long total = 0;
        if (Context.Self?.Inventory is { } inventory)
        {
            foreach (var slot in inventory.Slots)
            {
                if (
                    !slot.IsEmpty
                    && Context.Content.Definitions.Items.TryGet(slot.Item, out var item)
                    && item.Kind == ItemKind.Currency
                )
                {
                    total += slot.Amount;
                }
            }
        }

        return total;
    }
}
