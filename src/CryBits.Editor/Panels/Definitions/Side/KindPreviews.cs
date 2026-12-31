using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>The previews of the kinds without a screen of their own.</summary>
internal static class KindPreviews
{
    public static Preview Shop(object definition, ContentSnapshot content)
    {
        var shop = (Content.Definitions.Shops.ShopDefinition)definition;
        List<PreviewLine> lines = [Title(content, shop.Id.Value, shop.Name)];
        lines.AddRange(
            shop.Items.Select(sold => new PreviewLine(
                FormattableString.Invariant($"{ItemName(content, sold.Item.Value)}: {sold.BuyPrice}")
            ))
        );
        return new Preview(lines);
    }

    public static Preview Recipe(object definition, ContentSnapshot content)
    {
        var recipe = (Content.Definitions.Crafting.RecipeDefinition)definition;
        List<PreviewLine> lines = [Title(content, recipe.Id.Value, recipe.Name)];
        lines.AddRange(
            recipe.Ingredients.Select(material => new PreviewLine(
                FormattableString.Invariant(
                    $"Needs {material.Amount} {(material.Item is { } item ? ItemName(content, item.Value) : "of a category")}"
                )
            ))
        );
        lines.AddRange(
            recipe.Results.Select(made => new PreviewLine(
                FormattableString.Invariant($"Makes {made.Amount} {ItemName(content, made.Item.Value)}")
            ))
        );
        lines.Add(new PreviewLine(FormattableString.Invariant($"{recipe.Chance} % chance"), IsDim: true));
        return new Preview(lines);
    }

    public static Preview Profession(object definition, ContentSnapshot content)
    {
        var profession = (ProfessionDefinition)definition;
        List<PreviewLine> lines = [Title(content, profession.Id.Value, profession.Name)];
        // Level 2 costs one step, level 3 two, and so on.
        lines.AddRange(
            Enumerable
                .Range(2, Math.Max(0, Math.Min(profession.MaxLevel, 6) - 1))
                .Select(level => new PreviewLine(
                    FormattableString.Invariant($"Level {level}: {(long)profession.ExperienceStep * (level - 1)} XP")
                ))
        );
        lines.Add(new PreviewLine(FormattableString.Invariant($"Highest level {profession.MaxLevel}"), IsDim: true));
        return new Preview(lines);
    }

    public static Preview Area(object definition, ContentSnapshot content)
    {
        var area = (AreaDefinition)definition;
        return new Preview([
            Title(content, area.Id.Value, area.Name),
            new(FormattableString.Invariant($"{area.Shape}, radius {area.RadiusTiles} tiles")),
            new(FormattableString.Invariant($"{area.Pulses} pulses, affects {area.Targets}"), IsDim: true),
        ]);
    }

    private static PreviewLine Title(ContentSnapshot content, Guid id, LocalizationKey name) =>
        new(DefinitionLabel.For(id, name, content.Localization), IsTitle: true);

    private static string ItemName(ContentSnapshot content, Guid id) =>
        DefinitionNames.Find(content, ContentType.Of<ItemDefinition>(), id) ?? "?";
}
