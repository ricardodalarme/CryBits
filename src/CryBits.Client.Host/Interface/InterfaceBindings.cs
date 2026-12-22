using CryBits.Core.Ids;

namespace CryBits.Client.Host.Interface;

/// <summary>One row of a list the interface fills.</summary>
/// <param name="Text">What the row shows.</param>
/// <param name="Activate">What clicking the row does.</param>
/// <param name="Slot">When set, the row is shown as a square of an item grid.</param>
public sealed record ListEntry(string Text, Action Activate, ItemSlot? Slot = null);

/// <summary>One square of an item grid.</summary>
/// <param name="Icon">The item picture, or <see langword="null"/> for an empty square.</param>
/// <param name="Badge">A short text in the corner, such as a stack count or a price.</param>
/// <param name="Tooltip">What hovering shows, or empty.</param>
public sealed record ItemSlot(AssetId? Icon, string Badge = "", string Tooltip = "");

/// <summary>
/// The names a screen file may use. An instance picks one with its <c>ValueName</c>, <c>ActionName</c>,
/// <c>VisibleName</c> or <c>ListName</c> variable; a name that is not here is a content problem.
/// </summary>
public sealed class InterfaceBindings
{
    /// <summary>Texts and, for progress bars, percentages from 0 to 100.</summary>
    public Dictionary<string, Func<string>> Values { get; } = new(StringComparer.Ordinal);

    /// <summary>Progress bar fill, 0 to 100.</summary>
    public Dictionary<string, Func<double>> Percents { get; } = new(StringComparer.Ordinal);

    /// <summary>Visibility conditions.</summary>
    public Dictionary<string, Func<bool>> Flags { get; } = new(StringComparer.Ordinal);

    /// <summary>Button actions.</summary>
    public Dictionary<string, Action> Actions { get; } = new(StringComparer.Ordinal);

    /// <summary>Rows of a container.</summary>
    public Dictionary<string, Func<IReadOnlyList<ListEntry>>> Lists { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether a name of one kind of variable exists.</summary>
    /// <param name="variable">The variable, such as <c>ValueName</c>.</param>
    /// <param name="name">The name the screen uses.</param>
    public bool Knows(string variable, string name) => variable switch
    {
        "ValueName" => Values.ContainsKey(name) || Percents.ContainsKey(name),
        "ActionName" => Actions.ContainsKey(name),
        "VisibleName" => Flags.ContainsKey(name),
        "ListName" => Lists.ContainsKey(name),
        _ => false,
    };
}
