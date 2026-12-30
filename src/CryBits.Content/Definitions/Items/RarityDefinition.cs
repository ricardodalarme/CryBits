using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Items;

/// <summary>
/// A rarity of item, such as common or legendary, with its colour and drop feedback.
/// </summary>
[Definition("rarity", List = "rarities", Title = "Rarities")]
public sealed record RarityDefinition : Definition<RarityDefinition>
{
    /// <summary>The highest number of rarities one game can hold.</summary>
    public const int MaxCount = 16;

    /// <summary>The stable lowercase key used in saves, such as <c>rare</c>.</summary>
    public required string Key
    {
        get;
        init => field = ValidateKey(value);
    } = string.Empty;

    /// <summary>The colour of the rarity in tooltips and item names.</summary>
    public LookTint Color { get; init; } = LookTint.White;

    /// <summary>The order the rarity appears in lists; lower values come first.</summary>
    public int SortOrder { get; init; }

    /// <summary>The sound played when an item of this rarity drops, or <see langword="null"/> for none.</summary>
    [Form(Asset = AssetFamily.Audio)]
    public AssetId? DropSound { get; init; }

    /// <summary>The radius in world units of the light an item of this rarity sheds on the ground, or zero.</summary>
    public int GroundLight { get; init; }

    private static string ValidateKey(string value)
    {
        var key = value?.Trim() ?? string.Empty;
        if (key.Length is 0 or > 32)
        {
            throw new ArgumentException("A rarity key must be 1 to 32 characters long.", nameof(Key));
        }

        foreach (var character in key)
        {
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character != '_')
            {
                throw new ArgumentException(
                    "A rarity key may contain only lowercase ASCII letters, digits and '_'.",
                    nameof(Key)
                );
            }
        }

        return key;
    }
}
