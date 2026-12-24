using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens.Shared;
using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;
using Microsoft.Xna.Framework.Input;
using System.Globalization;

namespace CryBits.Client.Screens.Hotbar;

/// <summary>The quick-use bar, always on screen.</summary>
public sealed class HotbarWindow : ClientWindow
{
    /// <summary>The list name of the hotbar grid.</summary>
    public const string HotbarGrid = ItemGridNames.Hotbar;

    private readonly ItemGrids _grids;
    private readonly SpellCasting _spells;
    private int _pendingHotbarIndex = -1;
    private HotbarSlotView _pendingHotbar;

    /// <summary>Creates the window.</summary>
    /// <param name="context">What every window can see.</param>
    public HotbarWindow(ScreenContext context)
        : base(context)
    {
        _grids = ItemGrids.Of(context);
        _spells = SpellCasting.Of(context);
        _grids.Settled += ClearPendingHotbar;
        _grids.Take(ItemGridNames.Inventory, HotbarGrid, BindFromInventory);
        _grids.Take(HotbarGrid, ItemGridNames.Inventory, UnbindFromHotbar);
        _grids.Take(ItemGridNames.Equipment, HotbarGrid, _ => _grids.Refuse(
            ItemGridKind.Hotbar,
            Context.Texts.Local("ui.hotbar.refuse_equipment", "Only bag items can be bound to the hotbar.")));
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings b)
    {
        b.Values["hud.hotbar_title"] = () => Context.Texts.Local("ui.hud.hotbar_title", "Hotbar");
        b.Lists[HotbarGrid] = HotbarRows;
        _grids.Declare(b, HotbarGrid, ItemGridKind.Hotbar, "hotbar",
            () => Context.Texts.Local("ui.hotbar.hint", "Drag items here. 1-0 use, click clears."));
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        if (raised.Kind == ClientEventKind.ReplicaReset)
        {
            ClearPendingHotbar();
        }
    }

    /// <inheritdoc />
    public override void ReadWorldKeys(ScreenKeys keys)
    {
        int pressed = keys.PressedHotbarSlot();
        if (pressed >= 0)
        {
            UseHotbar(pressed);
        }

        if (keys.PadPressed(Buttons.LeftShoulder))
        {
            NextHotbar();
        }

        if (keys.PreviousPad.Triggers.Left <= 0.5f && keys.Pad.Triggers.Left > 0.5f)
        {
            UseHotbar(SelectedHotbar);
        }
    }

    /// <summary>The hotbar slot the gamepad is currently pointing at.</summary>
    public int SelectedHotbar { get; private set; }

    private IReadOnlyList<ListEntry> HotbarRows()
    {
        var rows = new List<ListEntry>(HotbarView.Capacity);
        for (var index = 0; index < HotbarView.Capacity; index++)
        {
            var at = index;
            var badge = HotbarKey(index);
            HotbarSlotView bound = EffectiveHotbarSlot(index);
            if (bound.Type == HotbarSlotType.Spell && !bound.IsEmpty)
            {
                rows.Add(_spells.HotbarEntry(new ContentId<SpellDefinition>(bound.Item.Value), index, badge, () => ClearHotbar(at)));
                continue;
            }

            if (bound.IsEmpty || !Context.Content.Definitions.Items.TryGet(bound.Item, out var item))
            {
                rows.Add(new ListEntry(
                    string.Empty,
                    () => { },
                    new ItemSlot(
                        null,
                        badge,
                        Context.Texts.Format("ui.hotbar.empty_tooltip", "Hotbar {0} (empty)", index + 1),
                        IsEmpty: true)));
                continue;
            }

            rows.Add(new ListEntry(
                Context.Texts.Text(item.Name),
                () => ClearHotbar(at),
                new ItemSlot(
                    item.Icon,
                    badge,
                    Context.Texts.Format(
                        "ui.hotbar.tooltip",
                        "{0}\nHotbar {1}\nPress {2} to use\nClick to clear",
                        Context.Texts.Text(item.Name),
                        index + 1,
                        badge),
                    ItemLooks.Rarity(Context.Content, item),
                    Accent: ItemLooks.Tint(Context.Content, item))));
        }

        return rows;
    }

    private static string HotbarKey(int index) =>
        (index == HotbarView.Capacity - 1 ? 0 : index + 1).ToString(CultureInfo.InvariantCulture);

    private HotbarSlotView EffectiveHotbarSlot(int index)
    {
        if (index < 0 || index >= HotbarView.Capacity)
        {
            return HotbarSlotView.Empty;
        }

        if (index == _pendingHotbarIndex)
        {
            return _pendingHotbar;
        }

        HotbarView? hotbar = Context.Self?.Hotbar;
        return hotbar is null ? HotbarSlotView.Empty : hotbar[index];
    }

    private void SetPendingHotbar(int index, HotbarSlotView slot)
    {
        _pendingHotbarIndex = index;
        _pendingHotbar = slot;
    }

    private void ClearPendingHotbar()
    {
        _pendingHotbarIndex = -1;
        _pendingHotbar = HotbarSlotView.Empty;
    }

    /// <summary>Selects the next hotbar slot, wrapping around.</summary>
    public void NextHotbar() =>
        SelectedHotbar = (SelectedHotbar + 1) % HotbarView.Capacity;

    /// <summary>Selects the previous hotbar slot, wrapping around.</summary>
    public void PreviousHotbar() =>
        SelectedHotbar = (SelectedHotbar + HotbarView.Capacity - 1) % HotbarView.Capacity;

    private bool BindFromInventory(ItemGridDrop drop)
    {
        if (Context.Self?.Inventory is not { } inventory
            || !ItemGrids.TrySlot(inventory, drop.FromIndex, out InventorySlotView slot)
            || slot.IsEmpty
            || drop.ToIndex < 0
            || drop.ToIndex >= HotbarView.Capacity)
        {
            return false;
        }

        HotbarSlotView current = EffectiveHotbarSlot(drop.ToIndex);
        if (!current.IsEmpty && current.Type == HotbarSlotType.Inventory && current.Item == slot.Item)
        {
            return false;
        }

        return BindHotbar(
            drop.ToIndex,
            drop.FromIndex,
            new HotbarSlotView(slot.Item, HotbarSlotType.Inventory));
    }

    private bool UnbindFromHotbar(ItemGridDrop drop)
    {
        if (drop.FromIndex < 0
            || drop.FromIndex >= HotbarView.Capacity
            || EffectiveHotbarSlot(drop.FromIndex).IsEmpty)
        {
            return false;
        }

        return BindHotbar(drop.FromIndex, BindHotbarCommand.Clear, HotbarSlotView.Empty);
    }

    private bool BindHotbar(int hotbarSlot, int inventorySlot, HotbarSlotView bound)
    {
        if (hotbarSlot < 0 || hotbarSlot >= HotbarView.Capacity)
        {
            return false;
        }

        return _grids.Send(
            [ItemGridKind.Hotbar],
            () => Context.Session.BindHotbarAsync(hotbarSlot, inventorySlot),
            onSent: () => SetPendingHotbar(hotbarSlot, bound));
    }

    private bool ClearHotbar(int hotbarSlot)
    {
        if (hotbarSlot < 0
            || hotbarSlot >= HotbarView.Capacity
            || EffectiveHotbarSlot(hotbarSlot).IsEmpty)
        {
            return false;
        }

        return BindHotbar(hotbarSlot, BindHotbarCommand.Clear, HotbarSlotView.Empty);
    }

    /// <summary>Triggers one hotbar binding, as a number key or gamepad does.</summary>
    /// <param name="slot">The zero-based hotbar slot.</param>
    /// <returns><see langword="true"/> when the request was started.</returns>
    public bool UseHotbar(int slot)
    {
        if (slot < 0 || slot >= HotbarView.Capacity)
        {
            return false;
        }

        if (EffectiveHotbarSlot(slot).IsEmpty)
        {
            _grids.Say(ItemGridKind.Hotbar, Context.Texts.Format("ui.hotbar.empty", "Hotbar {0} is empty.", slot + 1));

            return false;
        }

        HotbarSlotView bound = EffectiveHotbarSlot(slot);
        if (bound.Type == HotbarSlotType.Spell)
        {
            _spells.Cast(new ContentId<SpellDefinition>(bound.Item.Value));
            return true;
        }

        return _grids.Send([ItemGridKind.Hotbar], () => Context.Session.UseHotbarAsync(slot));
    }
}
