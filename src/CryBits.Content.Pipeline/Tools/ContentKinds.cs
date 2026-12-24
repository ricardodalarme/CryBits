using CryBits.Content.Pipeline.Workspace.Documents;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>Parses the tool names of content definition kinds.</summary>
public static class ContentKinds
{
    private static readonly (DefinitionKind Kind, string Name)[] Known =
    [
        (DefinitionKind.Class, "class"),
        (DefinitionKind.Item, "item"),
        (DefinitionKind.Npc, "npc"),
        (DefinitionKind.Shop, "shop"),
        (DefinitionKind.Tileset, "tileset"),
        (DefinitionKind.Dialogue, "dialogue"),
        (DefinitionKind.Quest, "quest"),
        (DefinitionKind.Stat, "stat"),
        (DefinitionKind.Vital, "vital"),
        (DefinitionKind.EquipmentSlot, "slot"),
        (DefinitionKind.ItemCategory, "category"),
        (DefinitionKind.DamageType, "damageType"),
        (DefinitionKind.Rarity, "rarity"),
        (DefinitionKind.Weather, "weather"),
        (DefinitionKind.Variable, "variable"),
        (DefinitionKind.Status, "status"),
        (DefinitionKind.Spell, "spell"),
        (DefinitionKind.LootTable, "loot-table"),
        (DefinitionKind.Event, "event"),
        (DefinitionKind.VisualEffect, "visual-effect"),
    ];

    /// <summary>The singular tool names of every built-in definition kind.</summary>
    public static IReadOnlyList<string> Names => [.. Known.Select(static entry => entry.Name)];

    /// <summary>Parses a definition kind name, accepting singular or plural and ignoring case.</summary>
    /// <param name="text">The kind text, such as <c>item</c> or <c>items</c>.</param>
    /// <param name="kind">The parsed kind when found.</param>
    /// <returns><see langword="true"/> when the text names a definition kind.</returns>
    public static bool TryParse(string? text, out DefinitionKind kind)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            foreach (var entry in Known)
            {
                if (string.Equals(entry.Name, text, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(entry.Name + "s", text, StringComparison.OrdinalIgnoreCase))
                {
                    kind = entry.Kind;
                    return true;
                }
            }
        }

        kind = DefinitionKind.None;
        return false;
    }

    /// <summary>Parses a definition kind name or throws a readable error.</summary>
    /// <param name="text">The kind text.</param>
    /// <returns>The parsed kind.</returns>
    /// <exception cref="ContentToolException">The text is not a definition kind.</exception>
    public static DefinitionKind Parse(string? text) =>
        TryParse(text, out var kind)
            ? kind
            : throw new ContentToolException(
                "content.kind.unknown",
                FormattableString.Invariant(
                    $"'{text}' is not a content definition kind. Use one of: {string.Join(", ", Names)}."));

    /// <summary>Returns the singular tool name of a definition kind.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <returns>The lowercase name.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The kind is not a definition kind.</exception>
    public static string NameOf(DefinitionKind kind)
    {
        foreach (var entry in Known)
        {
            if (entry.Kind == kind)
            {
                return entry.Name;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(kind), kind, "The value is not a definition kind.");
    }
}
