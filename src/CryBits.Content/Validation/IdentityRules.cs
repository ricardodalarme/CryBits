using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;

namespace CryBits.Content.Validation;

/// <summary>
/// Identity and schema rules: required fields, stable identities, enum values, and positive limits.
/// </summary>
/// <remarks>
/// The catalogs already reject empty and duplicate identities at construction. The checks here are the
/// defensive snapshot-boundary re-check the content contract requires, plus every field a catalog
/// cannot enforce because it lives inside a record.
/// </remarks>
internal static class IdentityRules
{
    private const TileFlags AllTileFlags =
        TileFlags.FlipX | TileFlags.FlipY | TileFlags.Rotate90 | TileFlags.Autotile | TileFlags.Animated;

    /// <summary>Runs the identity and schema rules.</summary>
    /// <param name="context">The validation context.</param>
    internal static void Validate(ValidationContext context)
    {
        ValidateUniqueIds(context, context.Definitions.Classes, "class");
        ValidateUniqueIds(context, context.Definitions.Items, "item");
        ValidateUniqueIds(context, context.Definitions.Npcs, "npc");
        ValidateUniqueIds(context, context.Definitions.Shops, "shop");
        ValidateUniqueIds(context, context.Definitions.LootTables, "loot table");
        ValidateUniqueIds(context, context.Definitions.VisualEffects, "visual effect");
        ValidateUniqueIds(context, context.Definitions.Tilesets, "tileset");
        ValidateUniqueIds(context, context.Definitions.Get<DialogueDefinition>(), "dialogue");
        ValidateUniqueIds(context, context.Definitions.Events, "event");
        ValidateUniqueIds(context, context.Definitions.Get<QuestDefinition>(), "quest");

        foreach (var definition in context.Definitions.Classes.All)
        {
            ValidateCommon(context, definition, "class");

            var source = Source("class", definition.Id);
            if (definition.AllowedGenders == 0 || (definition.AllowedGenders & ~Gender.Unisex) != 0)
            {
                context.Error(
                    ValidationCodes.UndefinedEnum,
                    "The allowed genders must combine the defined Male and Female values.",
                    source);
            }

            ValidateEnum(context, definition.StartDirection, source, "start direction");
            ValidateLooks(context, definition, source);
        }

        foreach (var definition in context.Definitions.Items.All)
        {
            ValidateCommon(context, definition, "item");

            var source = Source("item", definition.Id);
            ValidateEnum(context, definition.Kind, source, "kind");
            if (definition.EquipSlot is { } slot)
            {
                ValidateEnum(context, slot, source, "equipment slot");
            }

            foreach (var modifier in definition.Modifiers)
            {
                ValidateEnum(context, modifier.Kind, source, "attribute modifier");
            }

            if (definition.Appearance is { } appearance)
            {
                foreach (var layer in appearance.AddLayers)
                {
                    ValidateEnum(context, layer.Role, source, "item appearance layer role");
                }

                foreach (var role in appearance.HideRoles)
                {
                    ValidateEnum(context, role, source, "item appearance hidden role");
                }
            }

            if (definition.Price < 0)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant($"The item price must not be negative, but it is {definition.Price}."),
                    source);
            }
        }

        foreach (var definition in context.Definitions.Npcs.All)
        {
            ValidateCommon(context, definition, "npc");

            var source = Source("npc", definition.Id);
            ValidateEnum(context, definition.Behavior, source, "behavior");
            ValidateLimit(context, definition.AggroRangeTiles, 0, "aggro range in tiles", source);
            ValidateLimit(context, definition.MovementSpeed, 1, "movement speed", source);
            ValidateLimit(context, definition.RespawnSeconds, 0, "respawn delay in seconds", source);
        }

        foreach (var definition in context.Definitions.Shops.All)
        {
            ValidateCommon(context, definition, "shop");
        }

        foreach (var definition in context.Definitions.Spells.All)
        {
            ValidateCommon(context, definition, "spell");
        }

        foreach (var definition in context.Definitions.Statuses.All)
        {
            ValidateCommon(context, definition, "status");
        }

        foreach (var definition in context.Definitions.Stats.All)
        {
            ValidateCommon(context, definition, "stat");
        }

        foreach (var definition in context.Definitions.Vitals.All)
        {
            ValidateCommon(context, definition, "vital");
        }

        foreach (var definition in context.Definitions.DamageTypes.All)
        {
            ValidateCommon(context, definition, "damage type");
        }

        foreach (var definition in context.Definitions.ItemCategories.All)
        {
            ValidateCommon(context, definition, "item category");
        }

        foreach (var definition in context.Definitions.EquipmentSlots.All)
        {
            ValidateCommon(context, definition, "equipment slot");
        }

        foreach (var definition in context.Definitions.Rarities.All)
        {
            ValidateCommon(context, definition, "rarity");
        }

        foreach (var definition in context.Definitions.Weathers.All)
        {
            ValidateCommon(context, definition, "weather");
        }

        foreach (var definition in context.Definitions.Variables.All)
        {
            ValidateCommon(context, definition, "variable");
        }

        foreach (var definition in context.Definitions.Events.All)
        {
            ValidateCommon(context, definition, "event");
        }

        foreach (var definition in context.Definitions.VisualEffects.All)
        {
            ValidateCommon(context, definition, "visual effect");
        }

        foreach (var definition in context.Definitions.LootTables.All)
        {
            ValidateCommon(context, definition, "loot table");
        }

        foreach (var definition in context.Definitions.Get<QuestDefinition>().All)
        {
            ValidateCommon(context, definition, "quest");

            if (definition.MinLevel < 0)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"The quest field 'minLevel' must not be negative, but it is {definition.MinLevel}."),
                    Source("quest", definition.Id));
            }

            if (definition.Experience < 0)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"The quest field 'experience' must not be negative, but it is {definition.Experience}."),
                    Source("quest", definition.Id));
            }
        }

        foreach (var definition in context.Definitions.Tilesets.All)
        {
            ValidateCommon(context, definition, "tileset");

            var source = Source("tileset", definition.Id);
            ValidateLimit(context, definition.TileWidth, 1, "tile width in pixels", source);
            ValidateLimit(context, definition.TileHeight, 1, "tile height in pixels", source);

            if (definition.HasDuplicateTileIndices())
            {
                context.Error(
                    ValidationCodes.DuplicateTilesetIndex,
                    "Two tiles of the tileset share the same tile index.",
                    source);
            }

            foreach (var tile in definition.Tiles)
            {
                ValidateLimit(context, tile.Width, 1, "tile source width in pixels", source);
                ValidateLimit(context, tile.Height, 1, "tile source height in pixels", source);
                ValidateLimit(context, tile.SourceX, 0, "tile source X in pixels", source);
                ValidateLimit(context, tile.SourceY, 0, "tile source Y in pixels", source);

                if ((tile.Flags & ~AllTileFlags) != 0)
                {
                    context.Error(
                        ValidationCodes.UndefinedEnum,
                        "A tileset tile carries a flag that the tile flag enum does not define.",
                        source);
                }
            }

            ValidateAutotiles(context, definition, source);
        }

        foreach (var map in context.Maps.All)
        {
            var definition = map.Definition;
            var source = ValidationSources.Map(definition.Id);

            if (definition.Id.IsEmpty)
            {
                context.Error(
                    ValidationCodes.MissingId,
                    "A map definition must carry a non-empty identity.",
                    source);
            }

            if (definition.Name.IsEmpty)
            {
                context.Error(
                    ValidationCodes.MissingName,
                    "A map definition must reference a non-empty name key.",
                    source);
            }

            if (definition.Zone.IsEmpty)
            {
                context.Error(
                    ValidationCodes.MissingId,
                    "A map must belong to a non-empty zone identity.",
                    source);
            }

    
            foreach (var spawn in definition.Spawns)
            {
                ValidateEnum(context, spawn.Kind, ValidationSources.Spawn(definition.Id, spawn.Id), "spawn kind");
                ValidateEnum(context, spawn.Facing, ValidationSources.Spawn(definition.Id, spawn.Id), "spawn facing");
            }

            foreach (var warp in definition.Warps)
            {
                ValidateEnum(context, warp.Target.Facing, ValidationSources.Warp(definition.Id, warp.From), "warp facing");
            }

            foreach (var placement in definition.Npcs)
            {
                ValidateLimit(
                    context,
                    placement.RespawnSeconds,
                    NpcPlacement.InheritedRespawnSeconds,
                    "placement respawn delay in seconds",
                    ValidationSources.NpcPlacement(definition.Id, placement.Position));
            }
        }
    }

    /// <summary>Validates the autotile rules of one tileset.</summary>
    private static void ValidateAutotiles(
        ValidationContext context,
        TilesetDefinition definition,
        string source)
    {
        if (definition.Autotiles.IsDefaultOrEmpty)
        {
            return;
        }

        var tileIndices = new HashSet<int>(definition.Tiles.Length);
        foreach (var tile in definition.Tiles)
        {
            tileIndices.Add(tile.Index);
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var autotile in definition.Autotiles)
        {
            if (string.IsNullOrWhiteSpace(autotile.Name))
            {
                context.Error(
                    ValidationCodes.InvalidAutotile,
                    "An autotile rule requires a non-empty name.",
                    source);
            }
            else if (!names.Add(autotile.Name))
            {
                context.Error(
                    ValidationCodes.InvalidAutotile,
                    FormattableString.Invariant(
                        $"Two autotile rules of the tileset share the name '{autotile.Name}'."),
                    source);
            }

            if (!AutotileRules.IsDefined(autotile.Layout))
            {
                context.Error(
                    ValidationCodes.UndefinedEnum,
                    FormattableString.Invariant(
                        $"The autotile layout value '{autotile.Layout}' is not defined by its enum."),
                    source);
                continue;
            }

            var expected = AutotileRules.TileCount(autotile.Layout);
            if (autotile.Tiles.Length != expected)
            {
                context.Error(
                    ValidationCodes.InvalidAutotile,
                    FormattableString.Invariant(
                        $"The {autotile.Layout} autotile '{autotile.Name}' needs {expected} tiles, but it has {autotile.Tiles.Length}."),
                    source);
            }

            foreach (var tileIndex in autotile.Tiles)
            {
                if (!tileIndices.Contains(tileIndex))
                {
                    context.Error(
                        ValidationCodes.MissingAutotileTile,
                        FormattableString.Invariant(
                            $"The autotile '{autotile.Name}' references tile index {tileIndex}, which the tileset does not define."),
                        source);
                }
            }
        }
    }

    /// <summary>Re-checks that one catalog holds no duplicate identity.</summary>
    private static void ValidateUniqueIds<T>(
        ValidationContext context,
        Catalogs.DefinitionCatalog<T> catalog,
        string kind)
        where T : Definition<T>
    {
        if (catalog.Count < 2)
        {
            return;
        }

        var seen = new HashSet<Guid>(catalog.Count);
        foreach (var definition in catalog.All)
        {
            if (!seen.Add(definition.Id.Value))
            {
                context.Error(
                    ValidationCodes.DuplicateId,
                    FormattableString.Invariant($"Two {kind} definitions share the identity '{definition.Id.Value:D}'."),
                    Source(kind, definition.Id));
            }
        }
    }

    /// <summary>Validates the look choices a class offers.</summary>
    private static void ValidateLooks(ValidationContext context, ClassDefinition definition, string source)
    {
        var ids = new HashSet<Guid>();
        foreach (var look in definition.Looks)
        {
            if (look is null)
            {
                context.Error(ValidationCodes.InvalidLook, "A class cannot offer a null look.", source);
                continue;
            }

            if (!ids.Add(look.Id.Value))
            {
                context.Error(
                    ValidationCodes.InvalidLook,
                    FormattableString.Invariant(
                        $"The look identity '{look.Id.Value:D}' is offered more than once by the class."),
                    source);
            }

            if (look.Layers.IsEmpty)
            {
                context.Error(
                    ValidationCodes.InvalidLook,
                    FormattableString.Invariant(
                        $"The look '{look.Id.Value:D}' has no layers, so it would draw nothing."),
                    source);
            }

            if (look.Name.IsEmpty)
            {
                context.Error(
                    ValidationCodes.MissingName,
                    FormattableString.Invariant(
                        $"The look '{look.Id.Value:D}' must reference a non-empty name key."),
                    source);
            }

            foreach (var layer in look.Layers)
            {
                ValidateEnum(context, layer.Role, source, "look layer role");
            }
        }
    }

    /// <summary>Validates the identity and name every definition shares.</summary>
    private static void ValidateCommon<T>(ValidationContext context, T definition, string kind)
        where T : Definition<T>
    {
        var source = Source(kind, definition.Id);

        if (definition.Id.IsEmpty)
        {
            context.Error(
                ValidationCodes.MissingId,
                FormattableString.Invariant($"A {kind} definition must carry a non-empty identity."),
                source);
        }

        if (definition.Name.IsEmpty)
        {
            context.Error(
                ValidationCodes.MissingName,
                FormattableString.Invariant($"A {kind} definition must reference a non-empty name key."),
                source);
        }
    }

    /// <summary>Reports an enum field whose value the enum does not define.</summary>
    private static void ValidateEnum<TEnum>(ValidationContext context, TEnum value, string source, string field)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            context.Error(
                ValidationCodes.UndefinedEnum,
                FormattableString.Invariant($"The {field} value '{value}' is not defined by its enum."),
                source);
        }
    }

    /// <summary>Reports a numeric limit below its minimum.</summary>
    private static void ValidateLimit(ValidationContext context, int value, int minimum, string field, string source)
    {
        if (value < minimum)
        {
            context.Error(
                ValidationCodes.InvalidLimit,
                FormattableString.Invariant($"The {field} must be at least {minimum}, but it is {value}."),
                source);
        }
    }

    /// <summary>Formats the source of a definition.</summary>
    private static string Source<T>(string kind, ContentId<T> id) =>
        ValidationSources.Definition(kind, id.Value);
}
