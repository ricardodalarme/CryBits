using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>What the right panel says about an NPC: how it looks, how it fights and what its rules do.</summary>
internal static class NpcPanels
{
    public static Preview Look(object definition, ContentSnapshot content, Func<AssetId, string?>? picture)
    {
        var npc = (NpcDefinition)definition;
        var name = DefinitionLabel.For(npc.Id.Value, npc.Name, content.Localization);
        List<PreviewLine> lines =
        [
            new(FormattableString.Invariant($"{name} Lv {npc.Level}{(npc.Boss ? " · Boss" : null)}"), IsTitle: true),
        ];
        if (npc.Title is { } title && content.Localization.Get(title) is { Length: > 0 } text)
        {
            lines.Add(new PreviewLine(text, IsDim: true));
        }

        return new Preview(lines, picture?.Invoke(npc.Sprite));
    }

    public static IReadOnlyList<Fact> Combat(object definition, ContentSnapshot _)
    {
        var npc = (NpcDefinition)definition;
        return
        [
            new("Health", Text(npc.Vitals.MaxHp)),
            new("Magic", Text(npc.Vitals.MaxMp)),
            new("Strength", Text(npc.Stats.Strength)),
            new("Weapon", npc.Weapon is null ? "From the rules" : "Its own"),
            new("Spells", Text(npc.Spells.Length)),
            new("Experience", Text(npc.ExperienceReward)),
        ];
    }

    public static IReadOnlyList<Fact> Rules(object definition, ContentSnapshot content) =>
        [
            .. BehaviorRules
                .Of((NpcDefinition)definition)
                .Select((rule, index) => new Fact($"{index + 1}. {Sentence(rule, content)}")),
        ];

    private static string Sentence(BehaviorRule rule, ContentSnapshot content)
    {
        var when = rule.When switch
        {
            BehaviorWhen.Always => "Always",
            BehaviorWhen.Fighting => "In a fight",
            BehaviorWhen.Calm => "When calm",
            BehaviorWhen.HealthBelow => $"Below {rule.Value}% health",
            BehaviorWhen.TargetWithin => $"With the target within {rule.Value} tiles",
            BehaviorWhen.TargetBeyond => $"With the target more than {rule.Value} tiles away",
            BehaviorWhen.AllyHurt => $"When an ally is below {rule.Value}% health",
            BehaviorWhen.Chance => $"{rule.Value}% of the time",
            BehaviorWhen.ByDay => "By day",
            _ => "By night",
        };
        var does = DefinitionFormSchema.Humanize(rule.Do.ToString()).ToLowerInvariant();
        var spell =
            rule.Spell is { } id && content.Definitions.Spells.TryGet(id, out var found)
                ? $" with {DefinitionLabel.For(id.Value, found.Name, content.Localization)}"
                : string.Empty;
        var says =
            !rule.Text.IsEmpty && content.Localization.Get(rule.Text) is { Length: > 0 } line
                ? $" and says \"{line}\""
                : string.Empty;
        return $"{when}: {does}{spell}{says}.";
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
}
