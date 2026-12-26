using CryBits.Content.Localization;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>
/// An equipment slot a game defines, such as two ring slots or a cape.
/// </summary>
/// <remarks>
/// A slot names which item categories fit in it, how many copies of the slot a character has, where it
/// sits in the equipment window, and which layer of the character's look it draws. A slot with
/// <see cref="Copies"/> two allows two items of the same category to be worn at once.
/// </remarks>
[Definition("slot", List = "equipmentSlots", Title = "Slots")]
public sealed record EquipmentSlotDefinition : Definition<EquipmentSlotDefinition>
{
    /// <summary>The highest number of content-defined equipment slots one game can hold.</summary>
    public const int MaxCount = 10;

    private readonly string _key = string.Empty;
    private readonly ImmutableArray<ContentId<ItemCategoryDefinition>> _categories = [];

    /// <summary>The stable lowercase key used in saves, such as <c>ring</c>.</summary>
    public required string Key
    {
        get => _key;
        init => _key = ValidateKey(value);
    }

    /// <summary>The short label shown in the equipment window, or <see langword="null"/> for the full name.</summary>
    public LocalizationKey? ShortName { get; init; }

    /// <summary>The icon shown for the empty slot, or <see langword="null"/> when it has none.</summary>
    public AssetId? Icon { get; init; }

    /// <summary>The position of the slot in the equipment window; lower values come first.</summary>
    public int Position { get; init; }

    /// <summary>The item categories that fit in this slot; empty accepts any equipment category.</summary>
    public ImmutableArray<ContentId<ItemCategoryDefinition>> Categories
    {
        get => _categories;
        init => _categories = ContentArrays.Normalize(value);
    }

    /// <summary>The number of copies of this slot a character has, at least one.</summary>
    public int Copies { get; init; } = 1;

    /// <summary>The look layer an item in this slot draws.</summary>
    public LookLayerRole LookRole { get; init; } = LookLayerRole.Extra;

    /// <summary>The level at which the slot opens, or zero when it is always open.</summary>
    public int RequiredLevel { get; init; }

    /// <summary>The stat key the slot requires, or <see langword="null"/> when it requires no stat.</summary>
    public string? RequiredStatKey { get; init; }

    /// <summary>The minimum effective value of <see cref="RequiredStatKey"/>, when one is named.</summary>
    public int RequiredStatValue { get; init; }

    /// <summary>The order the slot appears in lists.</summary>
    public int SortOrder { get; init; }

    private static string ValidateKey(string value)
    {
        var key = value?.Trim() ?? string.Empty;
        if (key.Length == 0 || key.Length > 32)
        {
            throw new ArgumentException("An equipment slot key must be 1 to 32 characters long.", nameof(Key));
        }

        foreach (var character in key)
        {
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character != '_')
            {
                throw new ArgumentException(
                    "An equipment slot key may contain only lowercase ASCII letters, digits and '_'.",
                    nameof(Key));
            }
        }

        return key;
    }
}
