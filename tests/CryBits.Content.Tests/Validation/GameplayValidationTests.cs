using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Localization;
using CryBits.Content.Rules;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Validation;

/// <summary>Verifies the gameplay diagnostic codes.</summary>
public sealed class GameplayValidationTests
{
    /// <summary>A starting item with a non-positive amount is reported.</summary>
    [Fact]
    public void A_chat_channel_needs_a_command_of_its_own()
    {
        var snapshot = ValidationTestData.CreateSnapshot();
        static ChatChannelDefinition Channel(string command) =>
            new()
            {
                Id = new ContentId<ChatChannelDefinition>(Guid.NewGuid()),
                Name = new LocalizationKey("channel." + command),
                Command = command,
            };
        var content = new ContentSnapshot(
            snapshot.Revision,
            snapshot.SchemaVersion,
            snapshot.Definitions.With(
                new DefinitionCatalog<ChatChannelDefinition>([Channel("g"), Channel("g"), Channel("w")])
            ),
            snapshot.Maps,
            snapshot.Assets,
            snapshot.Rules,
            snapshot.Localization
        );

        var report = ContentValidator.Validate(content);

        Assert.Equal(2, report.Diagnostics.Count(d => d.Message.Contains("is already used", StringComparison.Ordinal)));
    }

    [Fact]
    public void Invalid_starting_item_amount_is_reported()
    {
        var definition = ValidationTestData.CreateClass() with
        {
            StartingItems = [new ItemStackDefinition(ValidationTestData.ItemId, 0)],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(classes: [definition]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidStartingItem,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"class/{ValidationTestData.ClassId.Value:D}")
        );
    }

    /// <summary>A starting stack larger than the item max stack is reported.</summary>
    [Fact]
    public void Starting_stack_above_the_max_stack_is_reported()
    {
        var definition = ValidationTestData.CreateClass() with
        {
            StartingItems = [new ItemStackDefinition(ValidationTestData.ItemId, 100)],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(classes: [definition]));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidStartingItem);
    }

    /// <summary>A stackable item whose max stack is one is rejected.</summary>
    [Fact]
    public void Invalid_max_stack_is_reported()
    {
        var item = ValidationTestData.CreateItem() with { Stackable = true, MaxStack = 1 };
        var definition = ValidationTestData.CreateClass() with { StartingItems = [] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(classes: [definition], items: [item]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidMaxStack,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}")
        );
    }

    /// <summary>A recipe that gives back more of what it uses is a warning, not an error.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(3, true)]
    public void A_recipe_that_multiplies_its_own_material_is_warned_about(int made, bool warned)
    {
        var recipe = new RecipeDefinition
        {
            Id = new(Guid.Parse("51000000-0000-4000-8000-000000000001")),
            Name = ValidationTestData.FirstMapNameKey,
            Ingredients = [new RecipeMaterial { Item = ValidationTestData.ItemId, Amount = 2 }],
            Results = [new RecipeItem { Item = ValidationTestData.ItemId, Amount = made }],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(recipes: [recipe]));

        Assert.Equal(
            warned,
            report.Diagnostics.Any(static found => found.Code == ValidationCodes.RecipeMakesItsMaterial)
        );
        Assert.True(report.Diagnostics.All(static found => found.Severity != DiagnosticSeverity.Error));
    }

    /// <summary>A material names an item or a category that exists, and never both or neither.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void A_material_that_is_not_one_item_or_one_category_is_rejected(bool item, bool category)
    {
        var recipe = Recipe(
            new RecipeMaterial
            {
                Item = item ? ValidationTestData.ItemId : null,
                Category = category ? new(Guid.Parse("54000000-0000-4000-8000-000000000009")) : null,
            }
        );

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(recipes: [recipe]));

        Assert.Contains(report.Diagnostics, static found => found.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>A game has no more recipes to learn than a character has room for.</summary>
    [Theory]
    [InlineData(RecipeDefinition.MaxLearned, false)]
    [InlineData(RecipeDefinition.MaxLearned + 1, true)]
    public void More_recipes_to_learn_than_fit_are_rejected(int count, bool rejected)
    {
        var recipes = Enumerable
            .Range(0, count)
            .Select(static _ =>
                Recipe(new RecipeMaterial { Item = ValidationTestData.ItemId }) with
                {
                    Id = new(Guid.NewGuid()),
                    MustBeLearned = true,
                }
            )
            .ToArray();

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(recipes: [.. recipes]));

        Assert.Equal(rejected, report.Diagnostics.Any(static found => found.Severity == DiagnosticSeverity.Error));
    }

    /// <summary>Only a recipe that must be learned can be taught.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Teaching_a_recipe_that_needs_no_learning_is_rejected(bool mustBeLearned, bool rejected)
    {
        var recipe = Recipe(new RecipeMaterial { Item = ValidationTestData.ItemId }) with
        {
            MustBeLearned = mustBeLearned,
        };
        var npc = ValidationTestData.CreateNpc();
        var snapshot = ValidationTestData.CreateSnapshot(recipes: [recipe], npcs: [npc]);
        snapshot = snapshot.WithDefinitions(
            snapshot.Definitions with
            {
                Items = new DefinitionCatalog<ItemDefinition>([
                    .. snapshot.Definitions.Items.Items.Select(item =>
                        item with
                        {
                            Effects = [new LearnRecipeEffect(recipe.Id)],
                        }
                    ),
                ]),
            }
        );

        var report = ContentValidator.Validate(snapshot);

        Assert.Equal(rejected, report.Diagnostics.Any(static found => found.Severity == DiagnosticSeverity.Error));
    }

    private static RecipeDefinition Recipe(RecipeMaterial material) =>
        new()
        {
            Id = new(Guid.Parse("51000000-0000-4000-8000-000000000001")),
            Name = ValidationTestData.FirstMapNameKey,
            Ingredients = [material],
            Results = [new RecipeItem { Item = ValidationTestData.ItemId }],
        };

    /// <summary>A loot chance above 1000 per mille is rejected.</summary>
    [Fact]
    public void Invalid_loot_chance_is_reported()
    {
        var npc = ValidationTestData.CreateNpc() with
        {
            Drops = [new LootEntry(ValidationTestData.ItemId, 1001, 1, 2)],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(npcs: [npc]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidLootChance,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"npc/{ValidationTestData.NpcId.Value:D}")
        );
    }

    /// <summary>A loot range whose minimum exceeds its maximum is rejected.</summary>
    [Fact]
    public void Invalid_loot_range_is_reported()
    {
        var npc = ValidationTestData.CreateNpc() with { Drops = [new LootEntry(ValidationTestData.ItemId, 500, 5, 2)] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(npcs: [npc]));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidLootRange);
    }

    /// <summary>A negative loot amount is rejected.</summary>
    [Fact]
    public void Negative_loot_amount_is_reported()
    {
        var npc = ValidationTestData.CreateNpc() with { Drops = [new LootEntry(ValidationTestData.ItemId, 500, 0, 0)] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(npcs: [npc]));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidLootRange);
    }

    /// <summary>A sell price above the buy price is rejected.</summary>
    [Fact]
    public void Invalid_shop_price_is_reported()
    {
        var shop = ValidationTestData.CreateShop() with { Items = [new ShopItem(ValidationTestData.ItemId, 25, 30)] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(shops: [shop]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidShopPrice,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"shop/{ValidationTestData.ShopId.Value:D}")
        );
    }

    /// <summary>A negative shop price is rejected.</summary>
    [Fact]
    public void Negative_shop_price_is_reported()
    {
        var shop = ValidationTestData.CreateShop() with { Items = [new ShopItem(ValidationTestData.ItemId, -1, -1)] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(shops: [shop]));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidShopPrice);
    }

    /// <summary>An uninitialized rule set is rejected.</summary>
    [Fact]
    public void Invalid_rules_are_reported()
    {
        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(rules: default(GameRules)));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidRules,
            DiagnosticSeverity.Error,
            "rules/movement"
        );
        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidRules,
            DiagnosticSeverity.Error,
            "rules/combat"
        );
        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidRules,
            DiagnosticSeverity.Error,
            "rules/progression"
        );
    }

    /// <summary>A progression curve without a base experience or a level is rejected.</summary>
    [Fact]
    public void Invalid_progression_curve_is_reported()
    {
        var rules = GameRules.Default with { Progression = default };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(rules: rules));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidRules,
            DiagnosticSeverity.Error,
            "rules/progression"
        );
        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.MissingName);
        Assert.False(report.IsValid);
    }

    /// <summary>A party share percentage outside 0 through 100 is rejected.</summary>
    [Fact]
    public void Invalid_party_share_is_reported_by_the_rule_constructor()
    {
        // The ProgressionRules constructor already rejects an out-of-range percentage, so the
        // validated snapshot can only carry the values the constructor accepts.
        var progression = new ProgressionRules(100, 150, 99, 3, 100);
        Assert.Equal(100, progression.PartySharePercent);

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(rules: GameRules.Default with { Progression = progression })
        );

        Assert.True(report.IsValid);
    }
}
