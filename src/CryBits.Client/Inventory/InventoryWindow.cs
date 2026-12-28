using System.Globalization;
using CryBits.Client.Chat;
using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Items;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client.Inventory;

/// <summary>The bag: its squares, what a click does, dropping on the ground and the money it holds.</summary>
public sealed class InventoryWindow : ClientWindow
{
    /// <summary>The list name of the bag's grid.</summary>
    public const string InventoryGrid = ItemGridNames.Inventory;

    private readonly ItemGrids _grids;
    private IShop OpenShop => Context.State<IShop>();
    private IBank Bank => Context.State<IBank>();
    private readonly CategoryFilter _filter;

    /// <summary>What the bag needs of an open shop, so the bag never names the shop feature.</summary>
    public interface IShop
    {
        /// <summary>The open shop, or <see langword="null"/> when none is.</summary>
        ContentId<ShopDefinition>? Current { get; }
    }

    /// <summary>What the bag needs of an open bank, so the bag never names the bank feature.</summary>
    public interface IBank
    {
        /// <summary>The open bank, or <see langword="null"/> when none is.</summary>
        ContentId<BankDefinition>? Open { get; }

        /// <summary>Whether an item's name is what the player searches for.</summary>
        /// <param name="name">The item's name.</param>
        bool Matches(string name);

        /// <summary>Puts a stack from the bag into the open bank.</summary>
        /// <param name="grids">The grids that wait for the answer.</param>
        /// <param name="inventorySlot">The zero-based bag slot.</param>
        /// <param name="amount">How many items to put in.</param>
        /// <returns><see langword="true"/> when the request was started.</returns>
        bool Deposit(ItemGrids grids, int inventorySlot, int amount);
    }

    /// <summary>Creates the window.</summary>
    /// <param name="context">What every window can see.</param>
    public InventoryWindow(ScreenContext context)
        : base(context)
    {
        _grids = ItemGrids.Of(context);
        _filter = new CategoryFilter(context);
        _grids.Take(InventoryGrid, InventoryGrid, MoveInventory);
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        // The bag opens beside a shop, to sell from.
        if (
            raised is ShopOpenedRaised or BankShownRaised or CraftingOpenedRaised
            && raised.Subject == Context.Player.Key
        )
        {
            IsOpen = true;
        }
    }

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Items;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.Inventory;

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Flags["window.inventory"] = () => IsOpen;
        bindings.Actions["rpg.toggle_inventory"] = () => IsOpen = !IsOpen;
        bindings.Actions["rpg.close_inventory"] = () => IsOpen = false;
        bindings.Values["hud.inventory_button"] = () => Context.Texts.Local("ui.hud.inventory_button", "Inventory (I)");
        bindings.Values["hud.inventory_title"] = () => Context.Texts.Local("ui.hud.inventory_title", "Inventory");
        bindings.Values["inventory.filter"] = _filter.Text;
        bindings.Values["player.gold"] = () => Context.Texts.Format("ui.hud.gold", "{0} gold", Gold());
        bindings.Lists[InventoryGrid] = InventoryRows;
        _grids.Declare(bindings, InventoryGrid, ItemGridKind.Inventory, "inventory", () =>
            OpenShop.Current is not null
                ? Context.Texts.Local("ui.inventory.hint_shop", "Click to sell. Drag to move, Shift-drag splits.")
                : Context.Texts.Local("ui.inventory.hint", "Drag to move, Shift-drag splits. E equips.")
        );
    }

    /// <inheritdoc />
    public override Action? DynamicAction(string name) =>
        name switch
        {
            "rpg.inventory_filter_next" => () => _filter.Cycle(1),
            "rpg.inventory_filter_prev" => () => _filter.Cycle(-1),
            _ => null,
        };

    /// <inheritdoc />
    public override void ReadItemKeys(ScreenKeys keys)
    {
        if (
            keys.WasPressed(InputAction.DropItem)
            && keys.Ui.ActiveGridName == InventoryGrid
            && keys.Ui.SelectedCell >= 0
        )
        {
            DropItem(keys.Ui.SelectedCell);
        }

        if (keys.WasPressed(InputAction.LinkItem) && keys.Ui.ChosenCell(InventoryGrid) is >= 0 and var linked)
        {
            Context.Shared(static context => new ChatInput(context)).Link(linked);
        }
    }

    private List<ListEntry> InventoryRows()
    {
        var rows = new List<ListEntry>();
        if (Context.Self?.Inventory is not { } inventory)
        {
            return rows;
        }

        // Every slot has its square, so the player sees how much room is left.
        // A game that shrank its bag still shows what was left beyond the new end.
        var size = Context.Content.Rules.Sizes.BagSlots;
        for (var index = size; index < inventory.Slots.Length; index++)
        {
            size = inventory[index].IsEmpty ? size : index + 1;
        }

        for (var index = 0; index < Math.Min(size, inventory.Slots.Length); index++)
        {
            var slot = inventory[index];
            var at = index;
            if (
                slot.IsEmpty
                || !Context.Content.Definitions.Items.TryGet(slot.Item, out var item)
                || !_filter.Fits(item)
                || !Bank.Matches(Context.Texts.Text(item.Name))
            )
            {
                rows.Add(new ListEntry(string.Empty, () => { }, new ItemSlot(null, IsEmpty: true)));
                continue;
            }

            var hint =
                Bank.Open is not null ? DepositHint()
                : OpenShop.Current is not null ? Context.Texts.Local("ui.inventory.hint_sell_one", "Click to sell one")
                : item.EquipSlot is not null || item.EquipSlotId is not null
                    ? Context.Texts.Local("ui.inventory.hint_equip", "Click to equip")
                : Context.Texts.Local("ui.inventory.hint_use", "Click to use");
            void Activate() => UseSlot(at, slot);
            rows.Add(
                new ListEntry(
                    $"{Context.Texts.Text(item.Name)} x{slot.Amount}",
                    Activate,
                    new ItemSlot(
                        item.Icon,
                        slot.Amount > 1 ? slot.Amount.ToString(CultureInfo.InvariantCulture) : string.Empty,
                        ItemText.Describe(
                            Context,
                            item,
                            Context.Texts.Format("ui.inventory.tooltip", "{0}\nDrag to move, Shift-drag to split", hint)
                        ),
                        ItemLooks.Rarity(Context.Content, item),
                        Accent: ItemLooks.Tint(Context.Content, item)
                    ),
                    item.EquipSlot is not null || item.EquipSlotId is not null ? () => _grids.Equip(at) : null
                )
            );
        }

        return rows;
    }

    private string DepositHint() =>
        Bank.Open is { } open && Context.Content.Definitions.Banks.TryGet(open, out var bank) && bank.Fee > 0
            ? Context.Texts.Format("ui.inventory.hint_deposit_fee", "Click to put it in the bank ({0} gold)", bank.Fee)
            : Context.Texts.Local("ui.inventory.hint_deposit", "Click to put it in the bank");

    private void UseSlot(int index, InventorySlotView slot)
    {
        if (Bank.Open is not null)
        {
            Bank.Deposit(_grids, index, slot.Amount);
        }
        else if (OpenShop.Current is { } shop)
        {
            _grids.Send([ItemGridKind.Inventory, ItemGridKind.Shop], () =>
                Context.Session.Commands.SellAsync(shop, slot.Item, 1)
            );
        }
        else if (Context.Content.Definitions.Items.TryGet(slot.Item, out var item) && item.EquipSlot is not null)
        {
            _grids.Equip(index);
        }
        else
        {
            _grids.Send([ItemGridKind.Inventory], () => Context.Session.Commands.UseItemAsync(index));
        }
    }

    /// <summary>Drops items from one inventory slot onto the ground.</summary>
    /// <param name="slot">The zero-based inventory slot.</param>
    /// <param name="amount">How many items to drop; must be positive and no more than the stack.</param>
    /// <returns><see langword="true"/> when the drop request was started.</returns>
    public bool DropItem(int slot, int amount = 1)
    {
        if (
            amount <= 0
            || Context.Self?.Inventory is not { } inventory
            || !ItemGrids.TrySlot(inventory, slot, out var stack)
            || stack.IsEmpty
            || amount > stack.Amount
        )
        {
            return false;
        }

        return _grids.Send([ItemGridKind.Inventory], () => Context.Session.Commands.DropItemAsync(slot, amount));
    }

    private bool MoveInventory(ItemGridDrop drop)
    {
        if (
            Context.Self?.Inventory is not { } inventory
            || !ItemGrids.TrySlot(inventory, drop.FromIndex, out var slot)
            || slot.IsEmpty
        )
        {
            return false;
        }

        if (drop.FromIndex == drop.ToIndex)
        {
            return false;
        }

        var amount = drop.Split ? Math.Max(1, slot.Amount / 2) : slot.Amount;
        return _grids.Send([ItemGridKind.Inventory], () =>
            Context.Session.Commands.MoveItemAsync(drop.FromIndex, drop.ToIndex, amount)
        );
    }

    // Money is the currency item in the bag.
    private long Gold()
    {
        long total = 0;
        if (Context.Self?.Inventory is { } inventory)
        {
            for (var index = 0; index < inventory.Slots.Length; index++)
            {
                var slot = inventory[index];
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
