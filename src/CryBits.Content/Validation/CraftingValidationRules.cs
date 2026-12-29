using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for recipes, gathering spots, and professions.</summary>
internal static class CraftingValidationRules
{
    internal static void CheckPractice(
        ValidationContext context,
        string at,
        ContentId<ProfessionDefinition>? profession,
        int level,
        int experience
    )
    {
        var known = profession is { } id && context.Definitions.Professions.TryGet(id, out _);
        GameTuningValidationRules.Check(context, profession is null || known, at, "its profession does not exist");
        GameTuningValidationRules.Check(
            context,
            experience is >= 0 and <= ProfessionDefinition.MaxStep,
            at,
            FormattableString.Invariant($"the profession experience must be 0 to {ProfessionDefinition.MaxStep}")
        );
        var highest =
            profession is { } named && context.Definitions.Professions.TryGet(named, out var definition)
                ? definition.MaxLevel
                : 1;
        GameTuningValidationRules.Check(
            context,
            level >= 1 && level <= highest,
            at,
            "the profession level needed must be 1 or more, and no higher than the profession goes"
        );
    }

    internal static bool Uses(DefinitionSet definitions, RecipeMaterial material, ContentId<ItemDefinition> item) =>
        material.Item == item
        || (
            material.Category is { } category
            && definitions.Items.TryGet(item, out var made)
            && made.Category is { } own
            && ItemCategoryRules.IsSameOrDescendant(definitions, own, category)
        );
}
