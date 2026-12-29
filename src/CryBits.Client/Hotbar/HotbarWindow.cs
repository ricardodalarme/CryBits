using System.Globalization;
using CryBits.Client.Commands;
using CryBits.Client.Interface;
using CryBits.Client.Items;
using CryBits.Client.Screens;
using CryBits.Client.Spells;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Spells;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Hotbar;

/// <summary>The quick-use bar, always on screen.</summary>
public sealed class HotbarWindow : ClientWindow
{
    /// <summary>The list name of the hotbar grid.</summary>
    public const string HotbarGrid = ItemGridNames.Hotbar;

    private readonly ItemGrids _grids;
    private readonly SpellCasting _spells;
    private readonly Dictionary<int, HotbarSlot> _pending = [];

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
        _grids.Take(ItemGridNames.Spells, HotbarGrid, BindFromSpellBook);
        _grids.Take(HotbarGrid, ItemGridNames.Spells, UnbindFromHotbar);
        _grids.Take(HotbarGrid, HotbarGrid, MoveBinding);
        _grids.Take(ItemGridNames.Equipment, HotbarGrid, _ =>
            _grids.Refuse(
                ItemGridKind.Hotbar,
                Context.Texts.Local("ui.hotbar.refuse_equipment", "Only bag items can be bound to the hotbar.")
            )
        );
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Values["hud.hotbar_title"] = () => Context.Texts.Local("ui.hud.hotbar_title", "Hotbar");
        bindings.Lists[HotbarGrid] = HotbarRows;
        _grids.Declare(bindings, HotbarGrid, ItemGridKind.Hotbar, "hotbar", () =>
            Context.Texts.Local("ui.hotbar.hint", "Items or spells: 1-0 use, click clears.")
        );
    }

    internal void ResetFromReplica() => ClearPendingHotbar();

    /// <inheritdoc />
    public override void ReadWorldKeys(ScreenKeys keys)
    {
        var pressed = keys.PressedHotbarSlot();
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

    private int Slots => Context.Content.Rules.Sizes.HotbarSlots;

    private List<ListEntry> HotbarRows()
    {
        var rows = new List<ListEntry>(Slots);
        for (var index = 0; index < Slots; index++)
        {
            var at = index;
            var badge = HotbarKey(index);
            var bound = EffectiveHotbarSlot(index);
            if (bound.Type == SlotType.Spell && !bound.IsEmpty)
            {
                rows.Add(
                    _spells.HotbarEntry(new ContentId<SpellDefinition>(bound.Item.Value), index, badge, () =>
                        ClearHotbar(at)
                    )
                );
                continue;
            }

            if (bound.IsEmpty || !Context.Content.Definitions.Items.TryGet(bound.Item, out var item))
            {
                rows.Add(
                    new ListEntry(
                        string.Empty,
                        () => { },
                        new ItemSlot(
                            null,
                            badge,
                            Context.Texts.Format("ui.hotbar.empty_tooltip", "Hotbar {0} (empty)", index + 1),
                            IsEmpty: true
                        )
                    )
                );
                continue;
            }

            rows.Add(
                new ListEntry(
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
                            badge
                        ),
                        ItemLooks.Rarity(Context.Content, item),
                        Accent: ItemLooks.Tint(Context.Content, item)
                    )
                )
            );
        }

        return rows;
    }

    private static string HotbarKey(int index) =>
        (index < 10 ? (index + 1) % 10 : index + 1).ToString(CultureInfo.InvariantCulture);

    private HotbarSlot EffectiveHotbarSlot(int index)
    {
        if (index < 0 || index >= Slots)
        {
            return HotbarSlot.Empty;
        }

        if (_pending.TryGetValue(index, out var pending))
        {
            return pending;
        }

        return Context.Self?.Hotbar is { } hotbar ? hotbar[index] : HotbarSlot.Empty;
    }

    private void ClearPendingHotbar() => _pending.Clear();

    /// <summary>Selects the next hotbar slot, wrapping around.</summary>
    public void NextHotbar() => SelectedHotbar = (SelectedHotbar + 1) % Slots;

    /// <summary>Selects the previous hotbar slot, wrapping around.</summary>
    public void PreviousHotbar() => SelectedHotbar = (SelectedHotbar + Slots - 1) % Slots;

    private bool BindFromInventory(ItemGridDrop drop)
    {
        if (
            Context.Self?.Inventory is not { } inventory
            || !ItemGrids.TrySlot(inventory, drop.FromIndex, out var slot)
            || slot.IsEmpty
            || drop.ToIndex < 0
            || drop.ToIndex >= Slots
        )
        {
            return false;
        }

        var current = EffectiveHotbarSlot(drop.ToIndex);
        if (!current.IsEmpty && current.Type == SlotType.Inventory && current.Item == slot.Item)
        {
            return false;
        }

        return BindHotbar(drop.ToIndex, drop.FromIndex, new HotbarSlot(slot.Item, SlotType.Inventory));
    }

    private bool UnbindFromHotbar(ItemGridDrop drop)
    {
        if (drop.FromIndex < 0 || drop.FromIndex >= Slots || EffectiveHotbarSlot(drop.FromIndex).IsEmpty)
        {
            return false;
        }

        return BindHotbar(drop.FromIndex, Gameplay.Shared.Hotbar.BindHotbar.Clear, HotbarSlot.Empty);
    }

    private bool BindFromSpellBook(ItemGridDrop drop)
    {
        var listed = _spells.Listed();
        if (drop.FromIndex < 0 || drop.FromIndex >= listed.Count || drop.ToIndex < 0 || drop.ToIndex >= Slots)
        {
            return false;
        }

        var spell = listed[drop.FromIndex].Id;
        var bound = new HotbarSlot(new ContentId<ItemDefinition>(spell.Value), SlotType.Spell);
        return !EffectiveHotbarSlot(drop.ToIndex).Equals(bound)
            && _grids.Send(
                [ItemGridKind.Hotbar],
                () => new SpellSender(Context.Session.Commands).BindSpellAsync(drop.ToIndex, spell),
                onSent: () => _pending[drop.ToIndex] = bound
            );
    }

    // Moves a binding to another position, and swaps the two when that one is taken.
    private bool MoveBinding(ItemGridDrop drop)
    {
        var moved = EffectiveHotbarSlot(drop.FromIndex);
        var displaced = EffectiveHotbarSlot(drop.ToIndex);
        if (moved.IsEmpty || moved.Equals(displaced) || drop.ToIndex < 0 || drop.ToIndex >= Slots)
        {
            return false;
        }

        if (
            Binding(drop.ToIndex, moved) is not { } bindTarget
            || Binding(drop.FromIndex, displaced) is not { } bindSource
        )
        {
            return _grids.Refuse(
                ItemGridKind.Hotbar,
                Context.Texts.Local("ui.hotbar.refuse_gone", "You no longer have that item, so its button cannot move.")
            );
        }

        return _grids.Send(
            [ItemGridKind.Hotbar],
            async () =>
            {
                var result = await bindTarget();
                return result.Succeeded ? await bindSource() : result;
            },
            onSent: () =>
            {
                _pending[drop.ToIndex] = moved;
                _pending[drop.FromIndex] = displaced;
            }
        );
    }

    // The request that puts a binding on a position, or null when the client can no longer make it.
    private Func<Task<ClientCommandResult>>? Binding(int hotbarSlot, HotbarSlot binding)
    {
        if (binding.IsEmpty)
        {
            return () =>
                new HotbarSender(Context.Session.Commands).BindHotbarAsync(
                    hotbarSlot,
                    Gameplay.Shared.Hotbar.BindHotbar.Clear
                );
        }

        if (binding.Type == SlotType.Spell)
        {
            return () =>
                new SpellSender(Context.Session.Commands).BindSpellAsync(
                    hotbarSlot,
                    new ContentId<SpellDefinition>(binding.Item.Value)
                );
        }

        // The server binds an item from the bag slot that holds it.
        for (
            var index = 0;
            binding.Type == SlotType.Inventory
                && Context.Self?.Inventory is { } inventory
                && index < inventory.Slots.Length;
            index++
        )
        {
            if (!inventory[index].IsEmpty && inventory[index].Item == binding.Item)
            {
                var found = index;
                return () => new HotbarSender(Context.Session.Commands).BindHotbarAsync(hotbarSlot, found);
            }
        }

        return null;
    }

    private bool BindHotbar(int hotbarSlot, int inventorySlot, HotbarSlot bound)
    {
        if (hotbarSlot < 0 || hotbarSlot >= Slots)
        {
            return false;
        }

        return _grids.Send(
            [ItemGridKind.Hotbar],
            () => new HotbarSender(Context.Session.Commands).BindHotbarAsync(hotbarSlot, inventorySlot),
            onSent: () => _pending[hotbarSlot] = bound
        );
    }

    private bool ClearHotbar(int hotbarSlot)
    {
        if (hotbarSlot < 0 || hotbarSlot >= Slots || EffectiveHotbarSlot(hotbarSlot).IsEmpty)
        {
            return false;
        }

        return BindHotbar(hotbarSlot, Gameplay.Shared.Hotbar.BindHotbar.Clear, HotbarSlot.Empty);
    }

    /// <summary>Triggers one hotbar binding, as a number key or gamepad does.</summary>
    /// <param name="slot">The zero-based hotbar slot.</param>
    /// <returns><see langword="true"/> when the request was started.</returns>
    public bool UseHotbar(int slot)
    {
        if (slot < 0 || slot >= Slots)
        {
            return false;
        }

        if (EffectiveHotbarSlot(slot).IsEmpty)
        {
            _grids.Say(ItemGridKind.Hotbar, Context.Texts.Format("ui.hotbar.empty", "Hotbar {0} is empty.", slot + 1));

            return false;
        }

        var bound = EffectiveHotbarSlot(slot);
        if (bound.Type == SlotType.Spell)
        {
            _spells.Cast(new ContentId<SpellDefinition>(bound.Item.Value));
            return true;
        }

        return _grids.Send([ItemGridKind.Hotbar], () =>
            new HotbarSender(Context.Session.Commands).UseHotbarAsync(slot)
        );
    }
}
