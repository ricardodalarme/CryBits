using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;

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
        // Every built-in type has an identity and a name; only the rules of its own fields are listed here.
        foreach (var type in ContentType.BuiltIn)
        {
            ValidateIdentities(context, type, [.. type.Items(context.Definitions).Cast<IDefinition>()]);
        }

        foreach (var definition in context.Definitions.Classes.All)
        {
            var source = Source("class", definition.Id);
            if (definition.AllowedGenders == 0 || (definition.AllowedGenders & ~Gender.Unisex) != 0)
            {
                context.Error(
                    ValidationCodes.UndefinedEnum,
                    "The allowed genders must combine the defined Male and Female values.",
                    source
                );
            }

            if (definition.StartDirection == Direction.None)
            {
                context.Error(
                    ValidationCodes.UndefinedEnum,
                    "The start direction cannot be None; choose Up, Right, Down or Left so directional areas know which way the character faces.",
                    source
                );
            }
            else
            {
                ValidateEnum(context, definition.StartDirection, source, "start direction");
            }

            ValidateLooks(context, definition, source);
        }

        foreach (var definition in context.Definitions.Items.All)
        {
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
                    source
                );
            }
        }

        foreach (var definition in context.Definitions.Npcs.All)
        {
            var source = Source("npc", definition.Id);
            ValidateEnum(context, definition.Behavior, source, "behavior");
            ValidateLimit(context, definition.AggroRangeTiles, 0, "aggro range in tiles", source);
            ValidateLimit(context, definition.MovementSpeed, 1, "movement speed", source);
            ValidateLimit(context, definition.RespawnSeconds, 0, "respawn delay in seconds", source);
        }

        foreach (var definition in context.Definitions.Get<QuestDefinition>().All)
        {
            if (definition.MinLevel < 0)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"The quest field 'minLevel' must not be negative, but it is {definition.MinLevel}."
                    ),
                    Source("quest", definition.Id)
                );
            }

            if (definition.Experience < 0)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"The quest field 'experience' must not be negative, but it is {definition.Experience}."
                    ),
                    Source("quest", definition.Id)
                );
            }
        }

        foreach (var definition in context.Definitions.Tilesets.All)
        {
            var source = Source("tileset", definition.Id);
            ValidateLimit(context, definition.TileWidth, 1, "tile width in pixels", source);
            ValidateLimit(context, definition.TileHeight, 1, "tile height in pixels", source);

            if (definition.HasDuplicateTileIndices())
            {
                context.Error(
                    ValidationCodes.DuplicateTilesetIndex,
                    "Two tiles of the tileset share the same tile index.",
                    source
                );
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
                        source
                    );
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
                context.Error(ValidationCodes.MissingId, "A map definition must carry a non-empty identity.", source);
            }

            if (definition.Name.IsEmpty)
            {
                context.Error(
                    ValidationCodes.MissingName,
                    "A map definition must reference a non-empty name key.",
                    source
                );
            }

            if (definition.Zone.IsEmpty)
            {
                context.Error(ValidationCodes.MissingId, "A map must belong to a non-empty zone identity.", source);
            }

            foreach (var spawn in definition.Spawns)
            {
                ValidateEnum(context, spawn.Kind, ValidationSources.Spawn(definition.Id, spawn.Id), "spawn kind");
                ValidateEnum(context, spawn.Facing, ValidationSources.Spawn(definition.Id, spawn.Id), "spawn facing");
            }

            foreach (var warp in definition.Warps)
            {
                ValidateEnum(
                    context,
                    warp.Target.Facing,
                    ValidationSources.Warp(definition.Id, warp.From),
                    "warp facing"
                );
            }

            foreach (var placement in definition.Npcs)
            {
                ValidateLimit(
                    context,
                    placement.RespawnSeconds,
                    NpcPlacement.InheritedRespawnSeconds,
                    "placement respawn delay in seconds",
                    ValidationSources.NpcPlacement(definition.Id, placement.Position)
                );
            }
        }
    }

    /// <summary>Validates the autotile rules of one tileset.</summary>
    private static void ValidateAutotiles(ValidationContext context, TilesetDefinition definition, string source)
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
                context.Error(ValidationCodes.InvalidAutotile, "An autotile rule requires a non-empty name.", source);
            }
            else if (!names.Add(autotile.Name))
            {
                context.Error(
                    ValidationCodes.InvalidAutotile,
                    FormattableString.Invariant($"Two autotile rules of the tileset share the name '{autotile.Name}'."),
                    source
                );
            }

            if (!AutotileRules.IsDefined(autotile.Layout))
            {
                context.Error(
                    ValidationCodes.UndefinedEnum,
                    FormattableString.Invariant(
                        $"The autotile layout value '{autotile.Layout}' is not defined by its enum."
                    ),
                    source
                );
                continue;
            }

            var expected = AutotileRules.TileCount(autotile.Layout);
            if (autotile.Tiles.Length != expected)
            {
                context.Error(
                    ValidationCodes.InvalidAutotile,
                    FormattableString.Invariant(
                        $"The {autotile.Layout} autotile '{autotile.Name}' needs {expected} tiles, but it has {autotile.Tiles.Length}."
                    ),
                    source
                );
            }

            foreach (var tileIndex in autotile.Tiles)
            {
                if (!tileIndices.Contains(tileIndex))
                {
                    context.Error(
                        ValidationCodes.MissingAutotileTile,
                        FormattableString.Invariant(
                            $"The autotile '{autotile.Name}' references tile index {tileIndex}, which the tileset does not define."
                        ),
                        source
                    );
                }
            }
        }
    }

    /// <summary>Checks the identity and name of every definition of one type.</summary>
    private static void ValidateIdentities(
        ValidationContext context,
        ContentType type,
        IReadOnlyList<IDefinition> definitions
    )
    {
        var kind = type.Name;
        var seen = new HashSet<Guid>(definitions.Count);
        foreach (var definition in definitions)
        {
            if (!seen.Add(definition.Identity))
            {
                context.Error(
                    ValidationCodes.DuplicateId,
                    FormattableString.Invariant(
                        $"Two {kind} definitions share the identity '{definition.Identity:D}'."
                    ),
                    ValidationSources.Definition(kind, definition.Identity)
                );
            }
        }

        // A conversation is named by its speaker; its own name is not shown to anyone.
        if (type.RecordType == typeof(DialogueDefinition))
        {
            return;
        }

        foreach (var definition in definitions)
        {
            var source = ValidationSources.Definition(kind, definition.Identity);
            if (definition.Identity == Guid.Empty)
            {
                context.Error(
                    ValidationCodes.MissingId,
                    FormattableString.Invariant($"A {kind} definition must carry a non-empty identity."),
                    source
                );
            }

            if (definition.Name.IsEmpty)
            {
                context.Error(
                    ValidationCodes.MissingName,
                    FormattableString.Invariant($"A {kind} definition must reference a non-empty name key."),
                    source
                );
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
                        $"The look identity '{look.Id.Value:D}' is offered more than once by the class."
                    ),
                    source
                );
            }

            if (look.Layers.IsEmpty)
            {
                context.Error(
                    ValidationCodes.InvalidLook,
                    FormattableString.Invariant(
                        $"The look '{look.Id.Value:D}' has no layers, so it would draw nothing."
                    ),
                    source
                );
            }

            if (look.Name.IsEmpty)
            {
                context.Error(
                    ValidationCodes.MissingName,
                    FormattableString.Invariant($"The look '{look.Id.Value:D}' must reference a non-empty name key."),
                    source
                );
            }

            foreach (var layer in look.Layers)
            {
                ValidateEnum(context, layer.Role, source, "look layer role");
            }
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
                source
            );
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
                source
            );
        }
    }

    /// <summary>Formats the source of a definition.</summary>
    private static string Source<T>(string kind, ContentId<T> id) => ValidationSources.Definition(kind, id.Value);
}
