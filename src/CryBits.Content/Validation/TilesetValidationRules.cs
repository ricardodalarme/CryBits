using CryBits.Content.Definitions.Tilesets;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for tileset autotiles.</summary>
internal static class TilesetValidationRules
{
    /// <summary>Validates the autotile rules of one tileset.</summary>
    internal static void ValidateAutotiles(ValidationContext context, TilesetDefinition definition, string source)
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
}
