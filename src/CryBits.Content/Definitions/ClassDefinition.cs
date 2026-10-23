using System.Collections.Immutable;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Definitions;

/// <summary>
/// A playable archetype with base attributes, starting equipment, and a spawn point.
/// </summary>
public sealed record ClassDefinition : Definition<ClassDefinition>
{
    /// <summary>The asset used to render the class avatar.</summary>
    public required AssetId Sprite { get; init; }

    /// <summary>The genders that may select this class.</summary>
    public required Gender AllowedGenders { get; init; }

    /// <summary>The attributes the class starts with.</summary>
    public required StatBlock BaseStats { get; init; }

    /// <summary>The vital pool the class starts with.</summary>
    public required Vitals BaseVitals { get; init; }

    /// <summary>The items a new character of this class receives.</summary>
    public ImmutableArray<ItemStackDefinition> StartingItems { get; init; } = [];

    /// <summary>The map a new character of this class spawns on.</summary>
    public required MapId StartMap { get; init; }

    /// <summary>The tile a new character of this class spawns on.</summary>
    public required TilePosition StartPosition { get; init; }

    /// <summary>The direction a new character of this class faces on spawn.</summary>
    public required Direction StartDirection { get; init; }
}
