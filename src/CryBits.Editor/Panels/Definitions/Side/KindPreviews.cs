using Avalonia.Media;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>The previews of the kinds without a screen of their own.</summary>
internal static class KindPreviews
{
    public static Preview Rarity(object definition, ContentSnapshot content)
    {
        var rarity = (RarityDefinition)definition;
        List<PreviewLine> lines = [Title(content, rarity.Id.Value, rarity.Name)];
        if (rarity.GroundLight > 0)
        {
            lines.Add(new PreviewLine(FormattableString.Invariant($"Lights the ground: {rarity.GroundLight}")));
        }

        return new Preview(lines, Swatch: Brush(rarity.Color));
    }

    public static Preview DamageType(object definition, ContentSnapshot content)
    {
        var type = (DamageTypeDefinition)definition;
        return new Preview(
            [Title(content, type.Id.Value, type.Name), new(type.Category.ToString(), IsDim: true)],
            Swatch: Brush(type.Color)
        );
    }

    public static Preview Vital(object definition, ContentSnapshot content)
    {
        var vital = (Content.Definitions.Stats.VitalDefinition)definition;
        return new Preview(
            [
                Title(content, vital.Id.Value, vital.Name),
                new(FormattableString.Invariant($"Starts at {vital.StartingAmount} of {vital.Maximum}")),
            ],
            Swatch: Brush(vital.Color)
        );
    }

    public static Preview StaffRole(object definition, ContentSnapshot content)
    {
        var role = (StaffRoleDefinition)definition;
        var name = DefinitionLabel.For(role.Id.Value, role.Name, content.Localization);
        return new Preview(
            [
                new($"{role.Mark} {name}".Trim(), IsTitle: true),
                new(
                    FormattableString.Invariant($"Bans up to {role.MaxBanHours} h, mutes up to {role.MaxMuteHours} h"),
                    IsDim: true
                ),
            ],
            Swatch: Brush(role.Color)
        );
    }

    public static Preview Channel(object definition, ContentSnapshot content)
    {
        var channel = (ChatChannelDefinition)definition;
        var name = DefinitionLabel.For(channel.Id.Value, channel.Name, content.Localization);
        List<PreviewLine> lines = [new($"[{name}] Player: Hello!", IsTitle: true)];
        if (channel.Command.Length > 0)
        {
            lines.Add(new PreviewLine($"Typed as /{channel.Command}", IsDim: true));
        }

        return new Preview(lines, Swatch: Brush(channel.Color));
    }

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

    private static SolidColorBrush Brush(LookTint tint) => new(Color.FromRgb(tint.R, tint.G, tint.B));
}
