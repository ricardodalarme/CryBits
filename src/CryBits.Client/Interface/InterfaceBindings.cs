using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Client.Interface;

/// <summary>How rare an item is, used for the tooltip title and a small cell accent.</summary>
public enum ItemRarity : byte
{
    /// <summary>The common rarity; the default.</summary>
    Common,

    /// <summary>An uncommon item.</summary>
    Uncommon,

    /// <summary>A rare item.</summary>
    Rare,

    /// <summary>An epic item.</summary>
    Epic,

    /// <summary>A legendary item.</summary>
    Legendary,
}

/// <summary>The item grids the default interface shows.</summary>
public enum ItemGridKind : byte
{
    /// <summary>The player's bag.</summary>
    Inventory,

    /// <summary>The player's worn equipment.</summary>
    Equipment,

    /// <summary>The quick-access bindings.</summary>
    Hotbar,

    /// <summary>The open shop's stock.</summary>
    Shop,

    /// <summary>The open bank.</summary>
    Bank,

    /// <summary>The recipes of the open crafting place.</summary>
    Crafting,
}

/// <summary>One row of a list the interface fills.</summary>
/// <param name="Text">What the row shows.</param>
/// <param name="Activate">What clicking, or confirming with keyboard or gamepad, does.</param>
/// <param name="Slot">When set, the row is shown as a square of an item grid.</param>
/// <param name="Equip">What the equip key or button does, or <see langword="null"/> when the row cannot be equipped.</param>
/// <param name="Bar">When set, the row is shown as a progress bar with the text over it.</param>
/// <param name="Portrait">When set, the row shows this character at its left.</param>
/// <param name="Hint">When set, what hovering or focusing a row without a square shows.</param>
public sealed record ListEntry(
    string Text,
    Action Activate,
    ItemSlot? Slot = null,
    Action? Equip = null,
    ListBar? Bar = null,
    Portrait? Portrait = null,
    string? Hint = null
);

/// <summary>A character as the world would draw it, standing and facing the player.</summary>
/// <param name="ClassId">The class definition.</param>
/// <param name="LookId">The chosen look, or empty for the class sprite.</param>
/// <param name="Equipment">The worn items, indexed by equipment slot.</param>
/// <param name="Size">The width and height of the framing, in art pixels.</param>
public sealed record Portrait(Guid ClassId, Guid LookId, ImmutableArray<Guid> Equipment, int Size)
{
    /// <summary>Equal for two portraits that look the same.</summary>
    public string Key =>
        $"{ClassId:N}{LookId:N}{Size}:{(Equipment.IsDefault ? string.Empty : string.Join(',', Equipment))}";
}

/// <summary>The fill and colour of a list row shown as a progress bar.</summary>
/// <param name="Percent">How full the bar is, from 0 to 100.</param>
/// <param name="Color">The fill colour.</param>
public readonly record struct ListBar(double Percent, LookTint Color);

/// <summary>One square of an item grid.</summary>
/// <param name="Icon">The item picture, or <see langword="null"/> for a square without an icon.</param>
/// <param name="Badge">A short text in the corner, such as a stack count or a price.</param>
/// <param name="Tooltip">What hovering shows, or empty.</param>
/// <param name="Rarity">How rare the item is, used for the tooltip colour and cell accent.</param>
/// <param name="Accent">The colour of the content-defined rarity, or <see langword="null"/> to use the built-in rarity colour.</param>
/// <param name="IsEmpty">Whether the square is an empty slot that cannot be dragged.</param>
public sealed record ItemSlot(
    AssetId? Icon,
    string Badge = "",
    string Tooltip = "",
    ItemRarity Rarity = ItemRarity.Common,
    bool IsEmpty = false,
    LookTint? Accent = null
);

/// <summary>An item dropped from one grid cell onto another grid cell.</summary>
/// <param name="SourceGrid">The list name of the grid the drag started in.</param>
/// <param name="FromIndex">The cell the drag started from.</param>
/// <param name="TargetGrid">The list name of the grid the drag ended on.</param>
/// <param name="ToIndex">The cell the drag ended on.</param>
/// <param name="Split">Whether the player asked to split the stack instead of moving all of it.</param>
public sealed record ItemGridDrop(string SourceGrid, int FromIndex, string TargetGrid, int ToIndex, bool Split);

/// <summary>The bounded row geometry of a button list inside its container.</summary>
/// <param name="RowWidth">The width of each row button.</param>
/// <param name="RowHeight">The height of each row button.</param>
/// <param name="Columns">The number of columns.</param>
/// <param name="VisibleCount">How many rows fit inside the container without overflowing.</param>
/// <param name="Layout">The Gum stack layout to apply to the container.</param>
/// <param name="Wraps">Whether the container wraps its children.</param>
public readonly record struct ButtonListLayout(
    float RowWidth,
    float RowHeight,
    int Columns,
    int VisibleCount,
    Gum.Managers.ChildrenLayout Layout,
    bool Wraps
);

/// <summary>
/// The names a screen file may use. An instance picks one with its <c>ValueName</c>, <c>ActionName</c>,
/// <c>VisibleName</c> or <c>ListName</c> variable; a name that is not here is a content problem.
/// </summary>
public sealed class InterfaceBindings
{
    private long _version;

    /// <summary>A number that changes whenever a bound value may now show something else.</summary>
    public long Version => Volatile.Read(ref _version);

    /// <summary>Marks every bound widget for the next refresh.</summary>
    public void Changed() => Interlocked.Increment(ref _version);

    /// <summary>
    /// Text of a label or button, placeholder of a text box, or, for progress bars, percentages
    /// from 0 to 100.
    /// </summary>
    public Dictionary<string, Func<string>> Values { get; } = [with(StringComparer.Ordinal)];

    /// <summary>Progress bar fill, 0 to 100.</summary>
    public Dictionary<string, Func<double>> Percents { get; } = [with(StringComparer.Ordinal)];

    /// <summary>Visibility conditions.</summary>
    public Dictionary<string, Func<bool>> Flags { get; } = [with(StringComparer.Ordinal)];

    /// <summary>Button actions.</summary>
    public Dictionary<string, Action> Actions { get; } = [with(StringComparer.Ordinal)];

    /// <summary>Rows of a container.</summary>
    public Dictionary<string, Func<IReadOnlyList<ListEntry>>> Lists { get; } = [with(StringComparer.Ordinal)];

    /// <summary>What happens when an item is dropped onto a cell; keyed by the source grid's list name.</summary>
    public Dictionary<string, Action<ItemGridDrop>> GridDrops { get; } = [with(StringComparer.Ordinal)];

    /// <summary>Whether a grid is waiting for the server; keyed by the grid's list name.</summary>
    public Dictionary<string, Func<bool>> GridWaiting { get; } = [with(StringComparer.Ordinal)];

    /// <summary>
    /// Resolves a value name that the content defines at runtime, such as a custom vital bar.
    /// </summary>
    public Func<string, Func<string>?>? DynamicValues { get; set; }

    /// <summary>
    /// Resolves a percent name that the content defines at runtime, such as a custom vital bar.
    /// </summary>
    public Func<string, Func<double>?>? DynamicPercents { get; set; }

    /// <summary>
    /// Resolves a visibility name that the content defines at runtime, such as a custom vital bar.
    /// </summary>
    public Func<string, Func<bool>?>? DynamicFlags { get; set; }

    /// <summary>
    /// Resolves an action name that the content defines at runtime, such as a category filter.
    /// </summary>
    public Func<string, Action?>? DynamicActions { get; set; }

    /// <summary>Adds another table's names.</summary>
    /// <param name="other">The names to add.</param>
    /// <exception cref="ArgumentException">A name is already declared.</exception>
    public void Add(InterfaceBindings other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Merge(Values, other.Values);
        Merge(Percents, other.Percents);
        Merge(Flags, other.Flags);
        Merge(Actions, other.Actions);
        Merge(Lists, other.Lists);
        Merge(GridDrops, other.GridDrops);
        Merge(GridWaiting, other.GridWaiting);
    }

    private static void Merge<T>(Dictionary<string, T> into, Dictionary<string, T> from)
    {
        foreach (var (name, value) in from)
        {
            into.Add(name, value);
        }
    }

    /// <summary>Looks up a value name, checking the content-defined names when the fixed table misses.</summary>
    /// <param name="name">The name the screen uses.</param>
    /// <param name="value">The bound function when found.</param>
    /// <returns><see langword="true"/> when the name exists.</returns>
    public bool TryGetValue(string name, [NotNullWhen(true)] out Func<string>? value)
    {
        if (Values.TryGetValue(name, out var fixedValue))
        {
            value = fixedValue;
            return true;
        }

        if (DynamicValues?.Invoke(name) is { } dynamicValue)
        {
            value = dynamicValue;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>Looks up a percent name, checking the content-defined names when the fixed table misses.</summary>
    /// <param name="name">The name the screen uses.</param>
    /// <param name="value">The bound function when found.</param>
    /// <returns><see langword="true"/> when the name exists.</returns>
    public bool TryGetPercent(string name, [NotNullWhen(true)] out Func<double>? value)
    {
        if (Percents.TryGetValue(name, out var fixedValue))
        {
            value = fixedValue;
            return true;
        }

        if (DynamicPercents?.Invoke(name) is { } dynamicValue)
        {
            value = dynamicValue;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>Looks up a visibility name, checking the content-defined names when the fixed table misses.</summary>
    /// <param name="name">The name the screen uses.</param>
    /// <param name="value">The bound function when found.</param>
    /// <returns><see langword="true"/> when the name exists.</returns>
    public bool TryGetFlag(string name, [NotNullWhen(true)] out Func<bool>? value)
    {
        if (Flags.TryGetValue(name, out var fixedValue))
        {
            value = fixedValue;
            return true;
        }

        if (DynamicFlags?.Invoke(name) is { } dynamicValue)
        {
            value = dynamicValue;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>Looks up an action name, checking the content-defined names when the fixed table misses.</summary>
    /// <param name="name">The name the screen uses.</param>
    /// <param name="action">The bound action when found.</param>
    /// <returns><see langword="true"/> when the name exists.</returns>
    public bool TryGetAction(string name, [NotNullWhen(true)] out Action? action)
    {
        if (Actions.TryGetValue(name, out var fixedAction))
        {
            action = fixedAction;
            return true;
        }

        if (DynamicActions?.Invoke(name) is { } dynamicAction)
        {
            action = dynamicAction;
            return true;
        }

        action = null;
        return false;
    }

    /// <summary>Whether a name of one kind of variable exists.</summary>
    /// <param name="variable">The variable, such as <c>ValueName</c>.</param>
    /// <param name="name">The name the screen uses.</param>
    public bool Knows(string variable, string name) =>
        variable switch
        {
            "ValueName" => TryGetPercent(name, out _) || TryGetValue(name, out _),
            "ActionName" => TryGetAction(name, out _),
            "VisibleName" => TryGetFlag(name, out _),
            "ListName" => Lists.ContainsKey(name),
            _ => false,
        };
}
