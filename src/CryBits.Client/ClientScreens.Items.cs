using System.Globalization;
using System.Text;
using CryBits.Client.Interface;
using CryBits.Client.Session;
using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client;

/// <summary>The inventory, equipment, hotbar and shop grids.</summary>
public sealed partial class ClientScreens
{
    /// <summary>The list names the default screen files use for the item grids.</summary>
    public const string InventoryGrid = "inventory.items";

    /// <summary>The list name of the equipment grid.</summary>
    public const string EquipmentGrid = "equipment.items";

    /// <summary>The list name of the hotbar grid.</summary>
    public const string HotbarGrid = "hotbar.items";

    /// <summary>The list name of the shop stock grid.</summary>
    public const string ShopGrid = "shop.stock";

    /// <summary>The list name of the character window's content-defined stats.</summary>
    public const string CharacterStatsList = "character.stats";

    private static readonly string[] EmptyPlaces = ["Wpn", "Armor", "Helm", "Shld", "Boot", "Acc"];
    private readonly Dictionary<ItemGridKind, GridState> _gridStates = [];
    private readonly Dictionary<string, int> _pendingCustomStats = new(StringComparer.Ordinal);
    private CryBits.Core.Ids.ContentId<ItemCategoryDefinition>? _inventoryCategoryFilter;
    private CryBits.Core.Ids.ContentId<ItemCategoryDefinition>? _shopCategoryFilter;
    private int _pendingHotbarIndex = -1;
    private HotbarSlotView _pendingHotbar;

    private IReadOnlyList<ListEntry> CharacterStatRows()
    {
        var rows = new List<ListEntry>();
        var definitions = Content.Definitions.Stats;
        if (Player?.Progression is not { } progression || definitions.Count == 0)
        {
            return rows;
        }

        var values = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["strength"] = progression.Strength,
            ["endurance"] = progression.Endurance,
            ["intelligence"] = progression.Intelligence,
            ["agility"] = progression.Agility,
            ["will"] = progression.Will,
            ["level"] = progression.Level,
        };
        var all = definitions.All;
        var count = Math.Min(all.Length, StatValues.Capacity);
        for (var index = 0; index < count; index++)
        {
            values[all[index].Key] = progression.CustomStats.IsDefaultOrEmpty || index >= progression.CustomStats.Length
                ? 0
                : progression.CustomStats[index];
        }

        var ordered = new List<(StatDefinition Definition, int Index)>(count);
        for (var index = 0; index < count; index++)
        {
            ordered.Add((all[index], index));
        }

        ordered.Sort(static (left, right) =>
        {
            var result = left.Definition.SortOrder.CompareTo(right.Definition.SortOrder);
            return result != 0 ? result : left.Definition.Id.CompareTo(right.Definition.Id);
        });
        foreach (var (definition, index) in ordered)
        {
            int value;
            var sources = string.Empty;
            if (definition.IsDerived)
            {
                if (definition.Formula is not { } formula || !StatFormula.TryEvaluate(formula, values, out value))
                {
                    continue;
                }

                value = Math.Clamp(value, definition.Minimum, definition.Maximum);
                sources = Format("ui.character.stat_formula", "formula {0}", formula);
            }
            else
            {
                value = values.TryGetValue(definition.Key, out var effective)
                    ? effective
                    : definition.StartingValue;
                var pending = _pendingCustomStats.GetValueOrDefault(definition.Key);
                value += pending;
                var totals = ModifierTotals(definition.Key, progression.Level);
                var withoutSpend = ApplyPercent(
                    ClampStat(definition.StartingValue + totals.Flat, definition.Minimum, definition.Maximum),
                    totals.Percent,
                    definition.Minimum,
                    definition.Maximum);
                var spent = value - withoutSpend;
                sources = Format(
                    "ui.character.stat_sources",
                    "base {0}, spent {1}, flat {2}, percent {3}%, gear {4}, class {5}, level {6}",
                    definition.StartingValue,
                    spent,
                    totals.Flat,
                    PercentText(totals.Percent),
                    totals.GearFlat,
                    totals.ClassFlat,
                    totals.LevelFlat);
                var key = definition.Key;
                var canSpend = definition.Spendable
                    && !definition.IsDerived
                    && value < definition.Maximum
                    && AvailableStatPoints() > 0;
                rows.Add(new ListEntry(
                    Format(
                        "ui.character.stat_row_with_sources",
                        "{0}: {1} ({2})",
                        Text(definition.Name),
                        value,
                        sources),
                    canSpend ? () => StageCustomStat(key) : () => { }));
                continue;
            }

            rows.Add(new ListEntry(
                Format(
                    "ui.character.stat_row_with_sources",
                    "{0}: {1} ({2})",
                    Text(definition.Name),
                    value,
                    sources),
                () => { }));
        }

        return rows;
    }

    private int PendingCustomSpend()
    {
        var total = 0;
        foreach (var amount in _pendingCustomStats.Values)
        {
            total += amount;
        }

        return total;
    }

    private int AvailableStatPoints() => Math.Max(0, (Player?.Progression?.StatPoints ?? 0) - PendingCustomSpend());

    private void StageCustomStat(string key)
    {
        if (AvailableStatPoints() <= 0)
        {
            return;
        }

        _pendingCustomStats.TryGetValue(key, out var current);
        _pendingCustomStats[key] = current + 1;
    }

    private void UndoCustomStats() => _pendingCustomStats.Clear();

    private void ConfirmCustomStats()
    {
        if (_pendingCustomStats.Count == 0)
        {
            return;
        }

        var pending = _pendingCustomStats
            .Where(static pair => pair.Value > 0)
            .ToArray();
        _pendingCustomStats.Clear();
        foreach (var (key, count) in pending)
        {
            for (var index = 0; index < count; index++)
            {
                var statKey = key;
                Send(() => _session.AllocateNamedStatAsync(statKey));
            }
        }
    }

    private (int Flat, int Percent, int GearFlat, int ClassFlat, int LevelFlat) ModifierTotals(
        string key,
        int level)
    {
        var flat = 0;
        var percent = 0;
        var gearFlat = 0;
        var classFlat = 0;
        var levelFlat = 0;
        var levels = Math.Max(0, level - 1);

        if (Player?.Profile is { } profile
            && Content.Definitions.Classes.TryGet(profile.Class, out var characterClass)
            && characterClass is not null)
        {
            foreach (var modifier in characterClass.Modifiers)
            {
                if (!string.Equals(AttributeKey(modifier.Kind), key, StringComparison.Ordinal))
                {
                    continue;
                }

                var amount = modifier.PerLevel ? modifier.Amount * levels : modifier.Amount;
                if (modifier.Percent)
                {
                    percent += amount;
                }
                else
                {
                    flat += amount;
                    classFlat += modifier.PerLevel ? 0 : amount;
                    levelFlat += modifier.PerLevel ? amount : 0;
                }
            }

            foreach (var modifier in characterClass.StatModifiers)
            {
                if (!string.Equals(modifier.StatKey, key, StringComparison.Ordinal))
                {
                    continue;
                }

                var amount = modifier.PerLevel ? modifier.Amount * levels : modifier.Amount;
                if (modifier.Percent)
                {
                    percent += amount;
                }
                else
                {
                    flat += amount;
                    classFlat += modifier.PerLevel ? 0 : amount;
                    levelFlat += modifier.PerLevel ? amount : 0;
                }
            }
        }

        if (Player?.Equipment is { } equipment)
        {
            for (var index = 0; index < equipment.Slots.Length; index++)
            {
                var slot = equipment[index];
                if (slot.IsEmpty || !Content.Definitions.Items.TryGet(slot.Item, out var item))
                {
                    continue;
                }

                foreach (var modifier in item.Modifiers)
                {
                    if (!string.Equals(AttributeKey(modifier.Kind), key, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var amount = modifier.PerLevel ? modifier.Amount * levels : modifier.Amount;
                    if (modifier.Percent)
                    {
                        percent += amount;
                    }
                    else
                    {
                        flat += amount;
                        gearFlat += amount;
                    }
                }

                foreach (var modifier in item.StatModifiers)
                {
                    if (!string.Equals(modifier.StatKey, key, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var amount = modifier.PerLevel ? modifier.Amount * levels : modifier.Amount;
                    if (modifier.Percent)
                    {
                        percent += amount;
                    }
                    else
                    {
                        flat += amount;
                        gearFlat += amount;
                    }
                }
            }
        }

        return (flat, percent, gearFlat, classFlat, levelFlat);
    }

    private static string AttributeKey(AttributeKind kind) => kind switch
    {
        AttributeKind.Strength => "strength",
        AttributeKind.Endurance => "endurance",
        AttributeKind.Intelligence => "intelligence",
        AttributeKind.Agility => "agility",
        AttributeKind.Will => "will",
        _ => kind.ToString().ToLowerInvariant(),
    };

    private static int ApplyPercent(int value, int perMille, int minimum, int maximum)
    {
        if (perMille == 0 || value == 0)
        {
            return ClampStat(value, minimum, maximum);
        }

        var scaled = (long)value * (1000L + perMille) / 1000;
        var clamped = Math.Clamp(scaled, int.MinValue, int.MaxValue);
        return ClampStat((int)clamped, minimum, maximum);
    }

    private static int ClampStat(int value, int minimum, int maximum) =>
        value < minimum ? minimum : value > maximum ? maximum : value;

    private static string PercentText(int perMille)
    {
        var whole = perMille / 10;
        var fraction = Math.Abs(perMille % 10);
        return fraction == 0
            ? whole.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{whole}.{fraction}");
    }

    private IReadOnlyList<ListEntry> InventoryRows()
    {
        var rows = new List<ListEntry>();
        if (Player?.Inventory is not { } inventory)
        {
            return rows;
        }

        // Every slot has its square, so the player sees how much room is left.
        for (var index = 0; index < inventory.Slots.Length; index++)
        {
            InventorySlotView slot = inventory[index];
            var at = index;
            if (slot.IsEmpty
                || !Content.Definitions.Items.TryGet(slot.Item, out var item)
                || !FitsSelectedCategory(ItemGridKind.Inventory, item))
            {
                rows.Add(new ListEntry(string.Empty, () => { }, new ItemSlot(null, IsEmpty: true)));
                continue;
            }

            var hint = Shop is not null
                ? Local("ui.inventory.hint_sell_one", "Click to sell one")
                : item.EquipSlot is not null || item.EquipSlotId is not null
                    ? Local("ui.inventory.hint_equip", "Click to equip")
                    : Local("ui.inventory.hint_use", "Click to use");
            Action activate = () => UseSlot(at, slot);
            rows.Add(new ListEntry(
                $"{Text(item.Name)} x{slot.Amount}",
                activate,
                new ItemSlot(
                    item.Icon,
                    slot.Amount > 1 ? slot.Amount.ToString(CultureInfo.InvariantCulture) : string.Empty,
                    Describe(
                        item,
                        Format(
                            "ui.inventory.tooltip",
                            "{0}\nDrag to move, Shift-drag to split",
                            hint)),
                    RarityOf(item),
                    Accent: RarityTintOf(item)),
                item.EquipSlot is not null || item.EquipSlotId is not null ? () => EquipSlot(at) : null));
        }

        return rows;
    }

    private IReadOnlyList<ListEntry> EquipmentRows()
    {
        var rows = new List<ListEntry>();
        if (Player?.Equipment is not { } equipment)
        {
            return rows;
        }

        var slotCount = Math.Min(
            equipment.Slots.Length,
            EquipmentSlotCatalog.BuiltInCapacity + EquipmentSlotCatalog.CustomSlotCount(Content.Definitions));
        for (var index = 0; index < slotCount; index++)
        {
            InventorySlotView slot = equipment[index];
            string placeText = SlotName(index);
            var worn = !slot.IsEmpty && Content.Definitions.Items.TryGet(slot.Item, out var item) ? item : null;
            var placeIndex = index;
            Action unequip = () => UnequipSlotAt(placeIndex);
            rows.Add(new ListEntry(
                Format("ui.equipment.row", "{0}: {1}", placeText, worn is null ? "-" : Text(worn.Name)),
                unequip,
                worn is null
                    ? new ItemSlot(
                        null,
                        EmptyPlace(index),
                        Format("ui.equipment.empty", "{0} (empty)", placeText),
                        IsEmpty: true)
                    : new ItemSlot(
                        worn.Icon,
                        string.Empty,
                        Describe(worn, Local("ui.equipment.hint_take_off", "Click to take off")),
                        RarityOf(worn),
                        Accent: RarityTintOf(worn)),
                worn is null ? null : unequip));
        }

        return rows;
    }

    private IReadOnlyList<ListEntry> ShopRows() =>
        Shop is { } id && Content.Definitions.Shops.TryGet(id, out var shop)
            ? [.. shop.Items.Select(stock =>
            {
                var price = stock.BuyPrice.ToString(CultureInfo.InvariantCulture);
                var known = Content.Definitions.Items.TryGet(stock.Item, out var item);
                if (known && !FitsSelectedCategory(ItemGridKind.Shop, item!))
                {
                    return new ListEntry(
                        Format("ui.shop.row", "{0}  -  {1} gold", ItemName(stock.Item), price),
                        () => { },
                        new ItemSlot(null, price, Local("ui.shop.filtered", "Filtered out"), IsEmpty: true));
                }

                var at = stock;
                return new ListEntry(
                    Format("ui.shop.row", "{0}  -  {1} gold", ItemName(stock.Item), price),
                    () => BuyStock(id, at),
                    known
                        ? new ItemSlot(
                            item!.Icon,
                            price,
                            Describe(
                                item,
                                Format("ui.shop.hint_buy", "Click to buy for {0} gold", price)),
                            RarityOf(item),
                            Accent: RarityTintOf(item))
                        : new ItemSlot(null, price, Local("ui.item.unknown", "Unknown item"), IsEmpty: true));
            })]
            : [];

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
            if (bound.IsEmpty || !Content.Definitions.Items.TryGet(bound.Item, out var item))
            {
                rows.Add(new ListEntry(
                    string.Empty,
                    () => { },
                    new ItemSlot(
                        null,
                        badge,
                        Format("ui.hotbar.empty_tooltip", "Hotbar {0} (empty)", index + 1),
                        IsEmpty: true)));
                continue;
            }

            rows.Add(new ListEntry(
                Text(item.Name),
                () => ClearHotbar(at),
                new ItemSlot(
                    item.Icon,
                    badge,
                    Format(
                        "ui.hotbar.tooltip",
                        "{0}\nHotbar {1}\nPress {2} to use\nClick to clear",
                        Text(item.Name),
                        index + 1,
                        badge),
                    RarityOf(item),
                    Accent: RarityTintOf(item))));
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

        HotbarView? hotbar = Player?.Hotbar;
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

    private ItemRarity RarityOf(ItemDefinition item) =>
        item.Rarity is { } id && Content.Definitions.Rarities.TryGet(id, out var rarity) && rarity is not null
            ? rarity.Key switch
            {
                "uncommon" => ItemRarity.Uncommon,
                "rare" => ItemRarity.Rare,
                "epic" => ItemRarity.Epic,
                "legendary" => ItemRarity.Legendary,
                _ => ItemRarity.Common,
            }
            : ItemRarity.Common;

    private LookTint? RarityTintOf(ItemDefinition item) =>
        item.Rarity is { } id && Content.Definitions.Rarities.TryGet(id, out var rarity) && rarity is not null
            ? rarity.Color
            : null;

    private string SlotName(EquipmentSlot place) =>
        Local("ui.equipment.slot." + place, place.ToString());

    private string SlotName(int index)
    {
        if (index < EquipmentSlotCatalog.BuiltInCapacity)
        {
            return SlotName((EquipmentSlot)index);
        }

        if (EquipmentSlotCatalog.TryGet(Content.Definitions, index - EquipmentSlotCatalog.BuiltInCapacity, out var definition, out var copy)
            && definition is not null)
        {
            return definition.Copies > 1
                ? Format("ui.equipment.slot_copy", "{0} {1}", Text(definition.Name), copy + 1)
                : Text(definition.Name);
        }

        return string.Empty;
    }

    private string EmptyPlace(int index)
    {
        if (index < EquipmentSlotCatalog.BuiltInCapacity)
        {
            return index >= 0 && index < EmptyPlaces.Length
                ? Local("ui.equipment.badge." + EmptyPlaces[index], EmptyPlaces[index])
                : string.Empty;
        }

        if (EquipmentSlotCatalog.TryGet(Content.Definitions, index - EquipmentSlotCatalog.BuiltInCapacity, out var definition, out var copy)
            && definition is not null)
        {
            var text = Text(definition.ShortName ?? definition.Name);
            return definition.Copies > 1 ? text + (copy + 1).ToString(CultureInfo.InvariantCulture) : text;
        }

        return string.Empty;
    }

    private string CustomSlotName(ContentId<EquipmentSlotDefinition> id)
    {
        foreach (var definition in Content.Definitions.EquipmentSlots.Items)
        {
            if (definition.Id == id)
            {
                return Text(definition.Name);
            }
        }

        return string.Empty;
    }

    private string Describe(ItemDefinition item, string hint)
    {
        var text = new StringBuilder(Text(item.Name));
        if (item.Description is { } description)
        {
            text.Append('\n').Append(Text(description));
        }

        if (item.EquipSlot is { } place)
        {
            text.Append('\n').Append(SlotName(place));
        }
        else if (item.EquipSlotId is { } customSlot)
        {
            text.Append('\n').Append(CustomSlotName(customSlot));
        }

        foreach (var modifier in item.Modifiers)
        {
            text.Append('\n').Append(Format(
                "ui.item.modifier",
                "{0} {1}",
                modifier.Amount.ToString("+0;-0", CultureInfo.InvariantCulture),
                AttributeName(modifier.Kind)));
        }

        foreach (var modifier in item.StatModifiers)
        {
            var name = modifier.StatKey;
            foreach (var stat in Content.Definitions.Stats.Items)
            {
                if (string.Equals(stat.Key, modifier.StatKey, StringComparison.Ordinal))
                {
                    name = Text(stat.Name);
                    break;
                }
            }

            text.Append('\n').Append(Format(
                "ui.item.modifier",
                "{0} {1}",
                modifier.Amount.ToString("+0;-0", CultureInfo.InvariantCulture),
                name));
        }

        if (item.DamageType is { } damageType)
        {
            foreach (var definition in Content.Definitions.DamageTypes.Items)
            {
                if (definition.Id == damageType)
                {
                    text.Append('\n').Append(Text(definition.Name));
                    break;
                }
            }
        }

        foreach (var effect in item.Effects)
        {
            text.Append('\n').Append(DescribeEffect(effect));
        }

        return text.Append('\n').Append(hint).ToString();
    }

    /// <summary>Drops items from one inventory slot onto the ground.</summary>
    /// <param name="slot">The zero-based inventory slot.</param>
    /// <param name="amount">How many items to drop; must be positive and no more than the stack.</param>
    /// <returns><see langword="true"/> when the drop request was started.</returns>
    public bool DropItem(int slot, int amount = 1)
    {
        if (amount <= 0
            || Player?.Inventory is not { } inventory
            || !TrySlot(inventory, slot, out InventorySlotView stack)
            || stack.IsEmpty
            || amount > stack.Amount)
        {
            return false;
        }

        return SendGrid(
            [ItemGridKind.Inventory],
            () => _session.DropItemAsync(slot, amount));
    }

    /// <summary>Applies one drag-and-drop between grid cells.</summary>
    /// <param name="drop">The source and target cells.</param>
    /// <returns><see langword="true"/> when a request or local change was started.</returns>
    public bool ApplyGridDrop(ItemGridDrop drop)
    {
        ArgumentNullException.ThrowIfNull(drop);
        if (IsAnyWaiting() || !TryGrid(drop.SourceGrid, out ItemGridKind source) || !TryGrid(drop.TargetGrid, out ItemGridKind target))
        {
            return false;
        }

        return (source, target) switch
        {
            (ItemGridKind.Inventory, ItemGridKind.Inventory) => MoveInventory(drop),
            (ItemGridKind.Inventory, ItemGridKind.Equipment) => EquipFromInventory(drop),
            (ItemGridKind.Equipment, ItemGridKind.Inventory) => UnequipToInventory(drop),
            (ItemGridKind.Inventory, ItemGridKind.Hotbar) => BindFromInventory(drop),
            (ItemGridKind.Hotbar, ItemGridKind.Inventory) => UnbindFromHotbar(drop),
            (ItemGridKind.Inventory, ItemGridKind.Shop) => SellByDrop(drop),
            (ItemGridKind.Shop, ItemGridKind.Inventory) => BuyByDrop(drop),
            (ItemGridKind.Equipment, ItemGridKind.Hotbar) => Refuse(
                ItemGridKind.Hotbar,
                Local("ui.hotbar.refuse_equipment", "Only bag items can be bound to the hotbar.")),
            _ => false,
        };
    }

    private bool MoveInventory(ItemGridDrop drop)
    {
        if (Player?.Inventory is not { } inventory
            || !TrySlot(inventory, drop.FromIndex, out InventorySlotView slot)
            || slot.IsEmpty)
        {
            return false;
        }

        if (drop.FromIndex == drop.ToIndex)
        {
            return false;
        }

        int amount = drop.Split ? Math.Max(1, slot.Amount / 2) : slot.Amount;
        return SendGrid(
            [ItemGridKind.Inventory],
            () => _session.MoveItemAsync(drop.FromIndex, drop.ToIndex, amount));
    }

    private bool EquipFromInventory(ItemGridDrop drop)
    {
        if (Player?.Inventory is not { } inventory
            || !TrySlot(inventory, drop.FromIndex, out InventorySlotView slot)
            || slot.IsEmpty
            || !Content.Definitions.Items.TryGet(slot.Item, out var item))
        {
            return false;
        }

        if (item.EquipSlot != (EquipmentSlot)drop.ToIndex)
        {
            return Refuse(
                ItemGridKind.Equipment,
                Format("ui.equipment.does_not_fit", "{0} does not fit that slot.", Text(item.Name)));
        }

        return EquipSlot(drop.FromIndex);
    }

    private bool UnequipToInventory(ItemGridDrop drop)
    {
        if (Player?.Equipment is not { } equipment
            || drop.FromIndex < 0
            || drop.FromIndex >= equipment.Slots.Length
            || equipment[drop.FromIndex].IsEmpty
            || Player?.Inventory is not { } inventory
            || drop.ToIndex < 0
            || drop.ToIndex >= inventory.Slots.Length)
        {
            return false;
        }

        return UnequipSlot((EquipmentSlot)drop.FromIndex);
    }

    private bool BindFromInventory(ItemGridDrop drop)
    {
        if (Player?.Inventory is not { } inventory
            || !TrySlot(inventory, drop.FromIndex, out InventorySlotView slot)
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

    private bool SellByDrop(ItemGridDrop drop)
    {
        if (Shop is not { } shop
            || Player?.Inventory is not { } inventory
            || !TrySlot(inventory, drop.FromIndex, out InventorySlotView slot)
            || slot.IsEmpty)
        {
            return false;
        }

        return SendGrid(
            [ItemGridKind.Inventory, ItemGridKind.Shop],
            () => _session.SellAsync(shop, slot.Item, 1));
    }

    private bool BuyByDrop(ItemGridDrop drop)
    {
        if (Shop is not { } id
            || !Content.Definitions.Shops.TryGet(id, out var shop)
            || drop.FromIndex < 0
            || drop.FromIndex >= shop.Items.Length
            || drop.ToIndex < 0
            || Player?.Inventory is not { } inventory
            || drop.ToIndex >= inventory.Slots.Length)
        {
            return false;
        }

        ContentId<ItemDefinition> item = shop.Items[drop.FromIndex].Item;
        return SendGrid(
            [ItemGridKind.Shop, ItemGridKind.Inventory],
            () => _session.BuyAsync(id, item, 1));
    }

    private void UseSlot(int index, InventorySlotView slot)
    {
        if (Shop is { } shop)
        {
            SendGrid(
                [ItemGridKind.Inventory, ItemGridKind.Shop],
                () => _session.SellAsync(shop, slot.Item, 1));
        }
        else if (Content.Definitions.Items.TryGet(slot.Item, out var item) && item.EquipSlot is not null)
        {
            EquipSlot(index);
        }
        else
        {
            SendGrid(
                [ItemGridKind.Inventory],
                () => _session.UseItemAsync(index));
        }
    }

    private bool EquipSlot(int index)
    {
        if (Player?.Inventory is not { } inventory
            || !TrySlot(inventory, index, out InventorySlotView slot)
            || slot.IsEmpty
            || !Content.Definitions.Items.TryGet(slot.Item, out var item)
            || item.EquipSlot is null)
        {
            return false;
        }

        return SendGrid(
            [ItemGridKind.Inventory, ItemGridKind.Equipment],
            () => _session.EquipAsync(index));
    }

    private bool UnequipSlotAt(int index)
    {
        if (Player?.Equipment is not { } equipment
            || index < 0
            || index >= equipment.Slots.Length
            || equipment[index].IsEmpty)
        {
            return false;
        }

        if (index < EquipmentSlotCatalog.BuiltInCapacity)
        {
            return UnequipSlot((EquipmentSlot)index);
        }

        return SendGrid(
            [ItemGridKind.Equipment, ItemGridKind.Inventory],
            () => _session.UnequipSlotAsync(index));
    }

    private bool UnequipSlot(EquipmentSlot place)
    {
        if (Player?.Equipment is not { } equipment
            || equipment[(int)place].IsEmpty)
        {
            return false;
        }

        return SendGrid(
            [ItemGridKind.Equipment, ItemGridKind.Inventory],
            () => _session.UnequipAsync(place));
    }

    private bool BuyStock(ContentId<ShopDefinition> shop, ShopItem stock)
    {
        if (IsAnyWaiting())
        {
            return false;
        }

        return SendGrid(
            [ItemGridKind.Shop, ItemGridKind.Inventory],
            () => _session.BuyAsync(shop, stock.Item, 1));
    }

    private bool BindHotbar(int hotbarSlot, int inventorySlot, HotbarSlotView bound)
    {
        if (hotbarSlot < 0 || hotbarSlot >= HotbarView.Capacity)
        {
            return false;
        }

        return SendGrid(
            [ItemGridKind.Hotbar],
            () => _session.BindHotbarAsync(hotbarSlot, inventorySlot),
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
            if (!IsAnyWaiting())
            {
                State(ItemGridKind.Hotbar).Message = Format("ui.hotbar.empty", "Hotbar {0} is empty.", slot + 1);
            }

            return false;
        }

        return SendGrid([ItemGridKind.Hotbar], () => _session.UseHotbarAsync(slot));
    }

    private bool Refuse(ItemGridKind grid, string message)
    {
        if (RefuseWaiting(message))
        {
            Log(message);
        }
        else
        {
            GridState state = State(grid);
            state.Message = message;
        }

        return false;
    }

    private bool SendGrid(
        IReadOnlyList<ItemGridKind> grids,
        Func<Task<ClientCommandResult>> request,
        Action? onSent = null)
    {
        if (IsAnyWaiting())
        {
            return false;
        }

        (object? Inventory, object? Equipment, object? Hotbar) stamp =
            (Player?.Inventory, Player?.Equipment, Player?.Hotbar);
        long now = Environment.TickCount64;
        foreach (ItemGridKind grid in grids)
        {
            GridState state = State(grid);
            state.Waiting = true;
            state.Pending = Local("ui.common.waiting", "Waiting for the server...");
            state.Message = string.Empty;
            state.Since = now;
            state.Stamp = stamp;
        }

        _ = OnGameThread(() => CompleteGridRequestAsync(grids, request, onSent));
        return true;
    }

    private async Task CompleteGridRequestAsync(
        IReadOnlyList<ItemGridKind> grids,
        Func<Task<ClientCommandResult>> request,
        Action? onSent)
    {
        ClientCommandResult result;
        try
        {
            result = await request();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            result = ClientCommandResult.Fail(exception.Message);
        }

        if (!result.Succeeded)
        {
            RefuseGrids(grids, Friendly(result.Error!), log: true);
            return;
        }

        onSent?.Invoke();
    }

    private void UpdateGridWaiting()
    {
        if (!IsAnyWaiting())
        {
            return;
        }

        (object? Inventory, object? Equipment, object? Hotbar) stamp =
            (Player?.Inventory, Player?.Equipment, Player?.Hotbar);
        long now = Environment.TickCount64;
        foreach (GridState state in _gridStates.Values)
        {
            if (!state.Waiting)
            {
                continue;
            }

            if (!Equals(state.Stamp, stamp))
            {
                state.Waiting = false;
                state.Pending = string.Empty;
                ClearPendingHotbar();
            }
            else if (now - state.Since > 5000)
            {
                state.Waiting = false;
                state.Pending = string.Empty;
                state.Message = Local("ui.common.timeout", "The server did not answer.");
                ClearPendingHotbar();
            }
        }
    }

    private bool RefuseWaiting(string message)
    {
        bool refused = false;
        foreach (GridState state in _gridStates.Values)
        {
            if (!state.Waiting)
            {
                continue;
            }

            refused = true;
            state.Waiting = false;
            state.Pending = string.Empty;
            state.Message = message;
        }

        ClearPendingHotbar();
        return refused;
    }

    private void RefuseGrids(IReadOnlyList<ItemGridKind> grids, string message, bool log)
    {
        ClearPendingHotbar();
        foreach (ItemGridKind grid in grids)
        {
            GridState state = State(grid);
            state.Waiting = false;
            state.Pending = string.Empty;
            state.Message = message;
        }

        if (log && message.Length > 0)
        {
            Log(message);
        }
    }

    private bool IsAnyWaiting()
    {
        foreach (GridState state in _gridStates.Values)
        {
            if (state.Waiting)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsGridWaiting(ItemGridKind grid) => State(grid).Waiting;

    private string GridStatusText(ItemGridKind grid)
    {
        GridState state = State(grid);
        return state.Waiting ? state.Pending
            : state.Message.Length > 0 ? state.Message
            : Hint(grid);
    }

    private string Hint(ItemGridKind grid) => grid switch
    {
        ItemGridKind.Inventory when Shop is not null => Local(
            "ui.inventory.hint_shop",
            "Click to sell. Drag to move, Shift-drag splits."),
        ItemGridKind.Inventory => Local(
            "ui.inventory.hint",
            "Drag to move, Shift-drag splits. E equips."),
        ItemGridKind.Equipment => Local(
            "ui.equipment.hint",
            "Click to take off. Drop here to equip."),
        ItemGridKind.Shop => Local(
            "ui.shop.hint",
            "Click to buy. Drop bag items here to sell."),
        ItemGridKind.Hotbar => Local(
            "ui.hotbar.hint",
            "Drag items here. 1-0 use, click clears."),
        _ => string.Empty,
    };

    private GridState State(ItemGridKind grid)
    {
        if (!_gridStates.TryGetValue(grid, out GridState? state))
        {
            state = new GridState();
            _gridStates.Add(grid, state);
        }

        return state;
    }

    private static bool TryGrid(string name, out ItemGridKind kind)
    {
        (kind, bool found) = name switch
        {
            InventoryGrid => (ItemGridKind.Inventory, true),
            EquipmentGrid => (ItemGridKind.Equipment, true),
            HotbarGrid => (ItemGridKind.Hotbar, true),
            ShopGrid => (ItemGridKind.Shop, true),
            _ => (default, false),
        };
        return found;
    }

    private static bool TrySlot(InventoryView inventory, int index, out InventorySlotView slot)
    {
        if (index < 0 || index >= inventory.Slots.Length)
        {
            slot = InventorySlotView.Empty;
            return false;
        }

        slot = inventory[index];
        return true;
    }

    private sealed class GridState
    {
        public bool Waiting;
        public string Pending = string.Empty;
        public string Message = string.Empty;
        public long Since;
        public (object? Inventory, object? Equipment, object? Hotbar) Stamp;
    }

    private string DescribeEffect(Effect effect) => effect switch
    {
        DamageEffect damage => Format("ui.item.effect.damage", "-{0} hp", damage.Amount),
        HealEffect heal => Format("ui.item.effect.heal", "+{0} hp", heal.Amount),
        ChangeVitalEffect change => Format(
            "ui.item.effect.change_vital",
            "{0} {1}",
            change.Amount.ToString("+0;-0", CultureInfo.InvariantCulture),
            Local("ui.vital." + change.Vital, change.Vital.ToString())),
        GiveItemEffect give => Format("ui.item.effect.give_item", "+{0} item", give.Amount),
        TakeItemEffect take => Format("ui.item.effect.take_item", "-{0} item", take.Amount),
        GiveExperienceEffect experience => Format(
            "ui.item.effect.experience",
            "+{0} experience",
            experience.Amount),
        WarpEffect warp => Format(
            "ui.item.effect.warp",
            "warp to ({0}, {1})",
            warp.Position.X,
            warp.Position.Y),
        ApplyStatusEffect apply => Format(
            "ui.item.effect.apply_status",
            "{0} for {1} ticks",
            apply.Status,
            apply.DurationTicks),
        RemoveStatusEffect remove => Format(
            "ui.item.effect.remove_status",
            "remove {0}",
            remove.Status),
        _ => effect.Type,
    };
}
