using System.Collections.Immutable;
using CryBits.Editor.Panels.Properties;
using Nox.Avalonia;
using Nox.Avalonia.Graph;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The badges of a dialogue graph: what a line or an answer asks for and does.</summary>
internal static class DialogueTags
{
    internal static ImmutableArray<GraphTag> Of(DialogueNodeRow line)
    {
        var tags = ImmutableArray.CreateBuilder<GraphTag>();
        Condition(
            tags,
            line.ConditionQuest,
            line.ConditionState.ToString(),
            line.ConditionMinLevel,
            line.Conditions,
            line.ConditionColumns
        );
        return tags.ToImmutable();
    }

    internal static ImmutableArray<GraphTag> Of(DialogueChoiceRow choice)
    {
        var tags = ImmutableArray.CreateBuilder<GraphTag>();
        Condition(
            tags,
            choice.ConditionQuest,
            choice.ConditionState.ToString(),
            choice.ConditionMinLevel,
            choice.Conditions,
            choice.ConditionColumns
        );
        if (!choice.StartsQuest.IsNone)
        {
            tags.Add(new GraphTag("Quest start", BadgeKind.Success, $"Starts quest {choice.StartsQuest.Label}"));
        }

        if (!choice.FinishesQuest.IsNone)
        {
            tags.Add(new GraphTag("Quest end", BadgeKind.Success, $"Finishes quest {choice.FinishesQuest.Label}"));
        }

        if (choice.OpensShop)
        {
            tags.Add(new GraphTag("Shop", Tip: "Opens the NPC's shop"));
        }

        if (choice.Effects.Rows.Count > 0)
        {
            var effects = DialogueRuleText.Of(choice.Effects, choice.EffectColumns);
            tags.Add(new GraphTag("Effect", Tip: string.Join(Environment.NewLine, effects)));
        }

        return tags.ToImmutable();
    }

    private static void Condition(
        ImmutableArray<GraphTag>.Builder tags,
        ReferenceChoice quest,
        string state,
        int minLevel,
        PropertyGridListValue conditions,
        IReadOnlyList<PropertyGridListColumn> columns
    )
    {
        var all = new List<string>();
        if (!quest.IsNone)
        {
            all.Add($"Quest {quest.Label}: {state}");
        }

        if (minLevel > 0)
        {
            all.Add(FormattableString.Invariant($"Level at least {minLevel}"));
        }

        all.AddRange(DialogueRuleText.Of(conditions, columns));
        if (all.Count > 0)
        {
            tags.Add(new GraphTag("If", BadgeKind.Warning, string.Join(Environment.NewLine, all)));
        }
    }
}
