using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Items;

/// <summary>
/// A category of item, forming a tree such as weapon &gt; sword.
/// </summary>
/// <remarks>
/// A rule that applies to a category also applies to its children, so a rule for <c>weapon</c> covers
/// <c>sword</c>. The category can appear as a filter in the inventory, shop and auction house.
/// </remarks>
[Definition("category", List = "itemCategories", Title = "Categories")]
public sealed record ItemCategoryDefinition : Definition<ItemCategoryDefinition>
{
    /// <summary>The highest number of item categories one game can hold.</summary>
    public const int MaxCount = 64;

    /// <summary>The stable lowercase key used in saves and rules, such as <c>sword</c>.</summary>
    public required string Key
    {
        get;
        init => field = ValidateKey(value);
    } = string.Empty;

    /// <summary>The icon shown for the category, or <see langword="null"/> when it has none.</summary>
    [Form(Asset = AssetFamily.Image)]
    public AssetId? Icon { get; init; }

    /// <summary>The parent category, or <see langword="null"/> for a root category.</summary>
    public ContentId<ItemCategoryDefinition>? Parent { get; init; }

    /// <summary>The order the category appears in filters and lists.</summary>
    public int SortOrder { get; init; }

    /// <summary>Whether the category appears as a filter in the inventory, shop and auction house.</summary>
    public bool ShowAsFilter { get; init; } = true;

    private static string ValidateKey(string value)
    {
        var key = value?.Trim() ?? string.Empty;
        if (key.Length is 0 or > 32)
        {
            throw new ArgumentException("An item category key must be 1 to 32 characters long.", nameof(Key));
        }

        foreach (var character in key)
        {
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character != '_')
            {
                throw new ArgumentException(
                    "An item category key may contain only lowercase ASCII letters, digits and '_'.",
                    nameof(Key)
                );
            }
        }

        return key;
    }
}
