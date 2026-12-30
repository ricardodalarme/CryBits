using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Spells;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>The tooltip of a spell, written from its record.</summary>
internal static class SpellPreview
{
    private const int TicksPerSecond = 30;

    public static Preview Of(object definition, ContentSnapshot content, Func<AssetId, string?>? picture)
    {
        var spell = (SpellDefinition)definition;
        var lines = new List<PreviewLine>
        {
            new(DefinitionLabel.For(spell.Id.Value, spell.Name, content.Localization), IsTitle: true),
        };
        string[] facts =
        [
            spell.School,
            spell.ManaCost > 0 ? FormattableString.Invariant($"{spell.ManaCost} mana") : string.Empty,
            spell.HealthCost > 0 ? FormattableString.Invariant($"{spell.HealthCost} health") : string.Empty,
            spell.CastTicks > 0 ? $"{Seconds(spell.CastTicks)} cast" : string.Empty,
            spell.CooldownTicks > 0 ? $"{Seconds(spell.CooldownTicks)} cooldown" : string.Empty,
        ];
        lines.Add(new PreviewLine(string.Join(" · ", facts.Where(static fact => fact.Length > 0)), IsDim: true));
        if (spell.Description is { } description && content.Localization.Get(description) is { Length: > 0 } text)
        {
            lines.Add(new PreviewLine(text));
        }

        lines.AddRange(spell.Effects.Select(static effect => new PreviewLine(ItemPreview.Sentence(effect))));
        return new Preview(lines, picture?.Invoke(spell.Icon));
    }

    private static string Seconds(int ticks) =>
        ((double)ticks / TicksPerSecond).ToString("0.#", CultureInfo.InvariantCulture) + " s";
}
