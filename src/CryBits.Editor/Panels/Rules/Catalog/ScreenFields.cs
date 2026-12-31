using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using static CryBits.Editor.Panels.Rules.Catalog.RuleInputs;

namespace CryBits.Editor.Panels.Rules.Catalog;

internal static class ScreenFields
{
    public static IReadOnlyList<RuleField> All() =>
        [
            new NumberRuleField(
                new("Tile size", r => r.TileSize, (r, v) => r with { TileSize = v }, FormUnit.Pixels)
            ).Range(GameRules.MinTileSize, GameRules.MaxTileSize),
            new FlagRuleField(
                new(
                    "Mark nearby monsters on the minimap",
                    r => r.Map.ShowEnemies ? 1 : 0,
                    (r, v) => r with { Map = new MapRules(Flag(v)) }
                )
            ),
        ];
}
