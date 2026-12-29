using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Npcs;

namespace CryBits.Content.Validation;

/// <summary>
/// Gameplay rules: starting inventory, stack limits, loot ranges, shop prices, and rule tunables.
/// </summary>
/// <remarks>
/// These rules encode the balance invariants a definition can hold without any cross-catalog lookup.
/// Reference existence is reported by <see cref="ReferenceRules"/>; this group only judges the values
/// once the reference resolves.
/// <para>
/// Zero versus positive follows whether zero has a meaningful reading. Zero is accepted where it
/// means "absent" or "off": aggro range, respawn delay, loot chance, regeneration amounts and
/// interval, critical chance, attack cooldown, experience growth, and stat points per level. A value
/// must be positive where zero would make the mechanic unusable: walk speed, diagonal costs, base
/// experience, attack range, and max level. Damage and defense scale only need to be non-negative
/// because zero is a valid "no bonus" tuning.
/// </para>
/// </remarks>
internal static class GameplayRules
{
    /// <summary>Runs the gameplay rules.</summary>
    /// <param name="context">The validation context.</param>
    internal static void Validate(ValidationContext context)
    {
        foreach (var definition in context.Definitions.Classes.All)
        {
            ClassValidationRules.ValidateClass(context, definition);
        }

        foreach (var definition in context.Definitions.Items.All)
        {
            ItemValidationRules.ValidateItem(context, definition);
        }

        foreach (var table in context.Definitions.LootTables.All)
        {
            LootValidationRules.ValidateLootTable(context, table);
        }

        foreach (var definition in context.Definitions.Npcs.All)
        {
            NpcValidationRules.ValidateNpc(context, definition);
        }

        foreach (var definition in context.Definitions.Shops.All)
        {
            ShopValidationRules.ValidateShop(context, definition);
        }

        foreach (var definition in context.Definitions.Banks.All)
        {
            GameTuningValidationRules.Check(
                context,
                definition.TabSlots is >= 1 and <= BankDefinition.MaxTabSlots
                    && definition.Tabs is >= 1
                    && definition.SharedTabs >= 0
                    && definition.BuyableTabs >= 0
                    && definition.TabPrice >= 0
                    && definition.StackSize >= 0
                    && definition.Fee >= 0
                    && Math.Max(definition.Tabs, definition.SharedTabs) + definition.BuyableTabs
                        <= BankDefinition.MaxTabs,
                ValidationSources.Definition("bank", definition.Id.Value),
                FormattableString.Invariant(
                    $"tabSlots must be 1 to {BankDefinition.MaxTabSlots}, tabs at least 1, and free plus bought tabs at most {BankDefinition.MaxTabs}"
                )
            );
        }

        foreach (var definition in context.Definitions.Recipes.All)
        {
            var at = ValidationSources.Definition("recipe", definition.Id.Value);
            GameTuningValidationRules.Check(
                context,
                definition.Ingredients.Length is >= 1 and <= RecipeDefinition.MaxItems,
                at,
                FormattableString.Invariant($"materials must list 1 to {RecipeDefinition.MaxItems} items")
            );
            GameTuningValidationRules.Check(
                context,
                definition.Results.Length is >= 1 and <= RecipeDefinition.MaxItems,
                at,
                FormattableString.Invariant($"results must list 1 to {RecipeDefinition.MaxItems} items")
            );
            GameTuningValidationRules.Check(
                context,
                definition
                    .Ingredients.Select(static part => part.Amount)
                    .Concat(definition.Results.Select(static part => part.Amount))
                    .All(static amount => amount is >= 1 and <= RecipeDefinition.MaxAmount),
                at,
                FormattableString.Invariant($"every amount must be 1 to {RecipeDefinition.MaxAmount}")
            );
            GameTuningValidationRules.Check(
                context,
                definition.Tools.Length <= RecipeDefinition.MaxItems
                    && definition.Tools.All(static part => part.Amount is >= 1 and <= RecipeDefinition.MaxAmount),
                at,
                FormattableString.Invariant($"tools must list at most {RecipeDefinition.MaxItems} items")
            );
            GameTuningValidationRules.Check(
                context,
                definition.Ingredients.All(static part => part.Item is null != part.Category is null),
                at,
                "every material names an item or a category, not both"
            );
            GameTuningValidationRules.Check(
                context,
                definition.Ingredients.All(part =>
                    part.Category is not { } category || context.Definitions.ItemCategories.Contains(category.Value)
                ),
                at,
                "a material names a category that does not exist"
            );
            GameTuningValidationRules.Check(
                context,
                definition.Chance is >= 1 and <= 100,
                at,
                "the chance must be 1 to 100"
            );
            GameTuningValidationRules.Check(
                context,
                definition.CraftTicks is >= 0 and <= RecipeDefinition.MaxCraftTicks,
                at,
                FormattableString.Invariant($"the time must be 0 to {RecipeDefinition.MaxCraftTicks} ticks")
            );
            ConditionRules.Validate(context, definition.Conditions, at, "conditions");
            if (
                definition
                    .Results.GroupBy(static part => part.Item)
                    .Any(made =>
                    {
                        var used = definition
                            .Ingredients.Where(part =>
                                CraftingValidationRules.Uses(context.Definitions, part, made.Key)
                            )
                            .Sum(static part => (long)part.Amount);
                        return used > 0 && made.Sum(static part => (long)part.Amount) > used;
                    })
            )
            {
                context.Warning(
                    ValidationCodes.RecipeMakesItsMaterial,
                    "The recipe gives back one of its own materials in a larger amount, so players can make it without end.",
                    at
                );
            }
        }

        GameTuningValidationRules.Check(
            context,
            context.Definitions.Recipes.Items.Count(static recipe => recipe.MustBeLearned)
                <= RecipeDefinition.MaxLearned,
            ValidationSources.Definition(
                "recipe",
                context.Definitions.Recipes.Items.FirstOrDefault()?.Id.Value ?? default
            ),
            FormattableString.Invariant($"at most {RecipeDefinition.MaxLearned} recipes can have 'Must be learned' on")
        );

        foreach (var npc in context.Definitions.Npcs.All)
        {
            if (npc.Gathering is not null)
            {
                // Otherwise it could be killed or walk off while gathered from, or talk instead of being gathered.
                GameTuningValidationRules.Check(
                    context,
                    npc is { Unattackable: true, Behavior: NpcBehavior.Idle, Conversation: null },
                    ValidationSources.Definition("npc", npc.Id.Value),
                    "a gathering spot cannot be attacked, stands idle and has no conversation"
                );
            }
        }

        var professions = context.Definitions.Professions;
        foreach (var definition in professions.All)
        {
            var at = ValidationSources.Definition("profession", definition.Id.Value);
            GameTuningValidationRules.Check(
                context,
                definition.MaxLevel is >= 1 and <= ProfessionDefinition.HighestLevel,
                at,
                FormattableString.Invariant($"the highest level must be 1 to {ProfessionDefinition.HighestLevel}")
            );
            GameTuningValidationRules.Check(
                context,
                definition.ExperienceStep is >= 1 and <= ProfessionDefinition.MaxStep,
                at,
                FormattableString.Invariant($"the experience step must be 1 to {ProfessionDefinition.MaxStep}")
            );
        }

        if (professions.All.Length > ProfessionDefinition.MaxProfessions)
        {
            GameTuningValidationRules.Check(
                context,
                false,
                ValidationSources.Definition("profession", professions.All[^1].Id.Value),
                FormattableString.Invariant($"a game has at most {ProfessionDefinition.MaxProfessions} professions")
            );
        }

        foreach (var definition in context.Definitions.Recipes.All)
        {
            CraftingValidationRules.CheckPractice(
                context,
                ValidationSources.Definition("recipe", definition.Id.Value),
                definition.Profession,
                definition.ProfessionLevel,
                definition.ProfessionExperience
            );
        }

        foreach (var definition in context.Definitions.GatheringSpots.All)
        {
            CraftingValidationRules.CheckPractice(
                context,
                ValidationSources.Definition("gathering spot", definition.Id.Value),
                definition.Profession,
                definition.ProfessionLevel,
                definition.ProfessionExperience
            );
        }

        foreach (var definition in context.Definitions.GatheringSpots.All)
        {
            var at = ValidationSources.Definition("gathering spot", definition.Id.Value);
            GameTuningValidationRules.Check(
                context,
                definition.Ticks is >= 1 and <= GatheringDefinition.MaxTicks,
                at,
                FormattableString.Invariant($"the time must be 1 to {GatheringDefinition.MaxTicks} ticks")
            );
            GameTuningValidationRules.Check(
                context,
                definition.Uses is >= 1 and <= GatheringDefinition.MaxUses,
                at,
                FormattableString.Invariant($"the uses must be 1 to {GatheringDefinition.MaxUses}")
            );
            GameTuningValidationRules.Check(
                context,
                definition.BackSeconds is >= 1 and <= GatheringDefinition.MaxBackSeconds,
                at,
                FormattableString.Invariant($"it must be back after 1 to {GatheringDefinition.MaxBackSeconds} seconds")
            );
            GameTuningValidationRules.Check(
                context,
                definition.Results.Length <= RecipeDefinition.MaxItems
                    && definition.Results.All(static part => part.Amount is >= 1 and <= RecipeDefinition.MaxAmount),
                at,
                FormattableString.Invariant(
                    $"it gives at most {RecipeDefinition.MaxItems} items, each 1 to {RecipeDefinition.MaxAmount}"
                )
            );
            GameTuningValidationRules.Check(
                context,
                !definition.Results.IsEmpty || definition.Loot is not null,
                at,
                "it must give something"
            );
            ConditionRules.Validate(context, definition.Conditions, at, "conditions");
        }

        StaffRoleValidationRules.ValidateStaffRoles(context);
        ClassValidationRules.ValidatePlayableClass(context);
        GameTuningValidationRules.ValidateTileSizes(context);
        GameTuningValidationRules.ValidateRules(context);
    }
}
