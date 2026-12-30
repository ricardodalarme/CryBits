using System.Globalization;
using System.Reflection;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>The tooltip of an item, written from its record.</summary>
internal static class ItemPreview
{
    public static Preview Of(object definition, ContentSnapshot content, Func<AssetId, string?>? picture)
    {
        var item = (ItemDefinition)definition;
        var lines = new List<PreviewLine>
        {
            new(DefinitionLabel.For(item.Id.Value, item.Name, content.Localization), IsTitle: true),
            new(DefinitionFormSchema.Humanize(item.Kind.ToString()), IsDim: true),
        };
        if (item.Description is { } description && content.Localization.Get(description) is { Length: > 0 } text)
        {
            lines.Add(new PreviewLine(text));
        }

        lines.AddRange(
            item.Modifiers.Select(static change => new PreviewLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{change.Amount:+0;-0}{(change.Percent ? " per mille" : string.Empty)} {change.Kind}"
                )
            ))
        );
        lines.AddRange(item.Effects.Select(static effect => new PreviewLine(Sentence(effect))));
        lines.Add(new PreviewLine($"Price {item.Price}", IsDim: true));
        return new Preview(lines, picture?.Invoke(item.Icon));
    }

    // The kind of the effect and its numbers, as in "Heal 60".
    internal static string Sentence(Effect effect)
    {
        var type = effect.GetType();
        var name = DefinitionFormSchema.Humanize(type.Name.Replace("Effect", string.Empty, StringComparison.Ordinal));
        var numbers = type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(static property => property.PropertyType == typeof(int) && property.Name != "ChancePercent")
            .Select(property => (int)property.GetValue(effect)!)
            .Where(static number => number != 0)
            .Select(static number => number.ToString(CultureInfo.InvariantCulture));
        return string.Join(' ', numbers.Prepend(name));
    }
}
