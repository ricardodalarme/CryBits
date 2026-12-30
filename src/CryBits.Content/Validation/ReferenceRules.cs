using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Spells;
using CryBits.Core.Ids;

namespace CryBits.Content.Validation;

/// <summary>
/// Cross-catalog reference rules: every identity a definition or map names must resolve.
/// </summary>
/// <remarks>
/// A missing reference is reported once per reference site, so an editor can point at the field that
/// must change. The empty identity is treated as an unresolved reference rather than as a valid
/// catalog entry, because no catalog accepts it.
/// </remarks>
internal static class ReferenceRules
{
    /// <summary>Runs the reference rules.</summary>
    /// <param name="context">The validation context.</param>
    internal static void Validate(ValidationContext context)
    {
        ValidateEveryReference(context);

        foreach (var definition in context.Definitions.Items.All)
        {
            ValidateItem(context, definition);
        }

        foreach (var definition in context.Definitions.Npcs.All)
        {
            ValidateNpc(context, definition);
        }

        foreach (var definition in context.Definitions.Classes.All)
        {
            ValidateClass(context, definition);
        }

        foreach (var definition in context.Definitions.Get<DialogueDefinition>().All)
        {
            DialogueValidationRules.ValidateDialogue(context, definition);
        }

        foreach (var definition in context.Definitions.Get<QuestDefinition>().All)
        {
            QuestValidationRules.ValidateQuest(context, definition);
        }

        foreach (var definition in context.Definitions.Weathers.All)
        {
            VisualEffectValidationRules.ValidateWeather(context, definition);
        }

        foreach (var definition in context.Definitions.VisualEffects.All)
        {
            VisualEffectValidationRules.ValidateVisualEffect(context, definition);
        }

        foreach (var definition in context.Definitions.Get<CutsceneDefinition>().All)
        {
            CutsceneValidationRules.ValidateCutscene(context, definition);
        }

        QuestValidationRules.ValidateQuestCycles(context);
        ValidateModuleDefinitions(context);

        foreach (var map in context.Maps.All)
        {
            MapReferenceValidationRules.ValidateMap(context, map);
        }
    }

    // Every definition, asset and map a built-in definition names must exist. Effects, conditions and event
    // commands are checked by their own rules, which know what each one needs.
    private static void ValidateEveryReference(ValidationContext context)
    {
        foreach (var catalog in context.Definitions.Catalogs)
        {
            var type = ContentType.Of(catalog.DefinitionType);
            if (!type.IsBuiltIn)
            {
                continue;
            }

            foreach (var definition in catalog.Definitions)
            {
                var source = ValidationSources.Definition(type.Name, type.IdOf(definition));
                ContentWalk.Visit(definition, site => CheckReference(context, site, source));
            }
        }
    }

    private static bool CheckReference(ValidationContext context, ContentSite site, string source)
    {
        void Missing(string code, string what, Guid id) =>
            context.Error(
                code,
                id == Guid.Empty
                    ? FormattableString.Invariant($"The field '{site.Field}' is empty. Choose one {what}.")
                    : FormattableString.Invariant(
                        $"The field '{site.Field}' refers to the {what} '{id:D}', which does not exist."
                    ),
                source
            );

        switch (site.Value)
        {
            case Effect or Condition or EventCommand or CutsceneStep:
                return false;
            case AssetId asset:
                // An empty identity means "none", unless the field has to name something.
                if ((!asset.IsEmpty || site.Required) && !context.HasAsset(asset))
                {
                    Missing(ValidationCodes.MissingAsset, "asset", asset.Value);
                }

                return false;
            case MapId map:
                if (!context.TryGetMap(map, out _))
                {
                    Missing(ValidationCodes.MissingMap, "map", map.Value);
                }

                return false;
        }

        if (!ContentWalk.IsDefinitionReference(site.Value, out var target, out var id))
        {
            return true;
        }

        if (context.Definitions.Knows(target, id) == false)
        {
            Missing(CodeFor(target, site.Field), ContentType.Of(target).Name, id);
        }

        return false;
    }

    private static string CodeFor(Type target, string field) =>
        target switch
        {
            _ when target == typeof(ItemDefinition) && field.StartsWith("startingItems", StringComparison.Ordinal) =>
                ValidationCodes.MissingStartItem,
            _ when target == typeof(ItemDefinition) || target == typeof(LootTableDefinition) =>
                ValidationCodes.MissingItem,
            _ when target == typeof(ClassDefinition) => ValidationCodes.MissingClass,
            _ when target == typeof(NpcDefinition) => ValidationCodes.MissingNpc,
            _ when target == typeof(ShopDefinition) => ValidationCodes.MissingShop,
            _ when target == typeof(DialogueDefinition) => ValidationCodes.MissingDialogue,
            _ when target == typeof(QuestDefinition) => ValidationCodes.MissingQuest,
            _ when target == typeof(SpellDefinition) || target == typeof(SummonDefinition) =>
                ValidationCodes.InvalidEffect,
            _ => ValidationCodes.InvalidDefinition,
        };

    private static void ValidateModuleDefinitions(ValidationContext context)
    {
        foreach (var catalog in context.Definitions.ModuleCatalogs)
        {
            var idProperty = catalog.DefinitionType.GetProperty("Id")!;
            foreach (var definition in catalog.Definitions)
            {
                var id = idProperty.GetValue(definition)!;
                var value = (Guid)id.GetType().GetProperty(nameof(ContentId<>.Value))!.GetValue(id)!;
                var source = ValidationSources.Definition(ContentType.Of(catalog.DefinitionType).Name, value);
                foreach (var problem in ModuleReferences.Problems(definition))
                {
                    context.Error(ValidationCodes.InvalidModuleDefinition, problem, source);
                }

                foreach (var missing in ModuleReferences.FindMissing(definition, context.Definitions))
                {
                    context.Error(
                        ValidationCodes.MissingModuleReference,
                        FormattableString.Invariant(
                            $"The field '{missing.Field}' refers to {missing.Target.Name} {missing.Id:D}, which does not exist."
                        ),
                        source
                    );
                }
            }
        }
    }

    private static void ValidateItem(ValidationContext context, ItemDefinition definition)
    {
        var source = Source("item", definition.Id);
        if (definition.Appearance is { } appearance)
        {
            foreach (var layer in appearance.AddLayers)
            {
                ValidateLookLayerSheet(context, layer, source, "item appearance layer");
            }
        }
    }

    private static void ValidateNpc(ValidationContext context, NpcDefinition definition)
    {
        if (definition.RareVersion == definition.Id)
        {
            context.Error(
                ValidationCodes.InvalidRules,
                "The rare version of an NPC must be another NPC that exists.",
                Source("npc", definition.Id)
            );
        }
    }

    private static void ValidateClass(ValidationContext context, ClassDefinition definition)
    {
        var source = Source("class", definition.Id);
        if (definition.ParentClass == definition.Id)
        {
            context.Error(ValidationCodes.MissingClass, "A class cannot be promoted from itself.", source);
        }

        foreach (var look in definition.Looks)
        {
            foreach (var layer in look.Layers)
            {
                ValidateLookLayerSheet(context, layer, source, "look layer");
            }
        }
    }

    private static void ValidateLookLayerSheet(
        ValidationContext context,
        LookLayer layer,
        string source,
        string reference
    )
    {
        if (!context.Assets.TryGet(layer.Sheet, out var descriptor))
        {
            return;
        }

        // A held layer can be one picture, such as a sword or a hat.
        if (
            descriptor?.Kind != AssetKind.SpriteSheet
            && !(layer.HeldAt != AnchorPoint.None && descriptor?.Kind == AssetKind.Texture)
        )
        {
            context.Error(
                ValidationCodes.InvalidLook,
                FormattableString.Invariant($"The {reference} asset '{layer.Sheet.Value:D}' must be a sprite sheet."),
                source
            );
        }
    }

    internal static void ValidateAsset(ValidationContext context, AssetId id, string source, string reference)
    {
        if (!context.HasAsset(id))
        {
            context.Error(
                ValidationCodes.MissingAsset,
                FormattableString.Invariant(
                    $"The {reference} asset '{id.Value:D}' does not exist in the asset catalog."
                ),
                source
            );
        }
    }

    internal static string Source<T>(string kind, ContentId<T> id) => ValidationSources.Definition(kind, id.Value);
}
