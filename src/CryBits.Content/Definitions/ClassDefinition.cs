using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>
/// A playable archetype with base attributes, starting equipment, and a spawn point.
/// </summary>
public sealed record ClassDefinition : Definition<ClassDefinition>
{
    private readonly AssetId? _femaleSprite;
    private readonly ImmutableArray<ItemStackDefinition> _startingItems = [];

    /// <summary>The asset used to render the male avatar, and the default avatar for both genders.</summary>
    public required AssetId Sprite { get; init; }

    /// <summary>
    /// The asset used to render the female avatar, or <see langword="null"/> to reuse
    /// <see cref="Sprite"/> for female characters.
    /// </summary>
    /// <exception cref="ArgumentException">The value is an empty <see cref="AssetId"/>.</exception>
    public AssetId? FemaleSprite
    {
        get => _femaleSprite;
        init
        {
            if (value is { IsEmpty: true })
            {
                throw new ArgumentException(
                    "An optional female sprite reference must be null or a non-empty asset identity.",
                    nameof(FemaleSprite));
            }

            _femaleSprite = value;
        }
    }

    /// <summary>The genders that may select this class.</summary>
    public required Gender AllowedGenders { get; init; }

    /// <summary>The attributes the class starts with.</summary>
    public required StatBlock BaseStats { get; init; }

    /// <summary>The vital pool the class starts with.</summary>
    public required Vitals BaseVitals { get; init; }

    /// <summary>The items a new character of this class receives.</summary>
    public ImmutableArray<ItemStackDefinition> StartingItems
    {
        get => _startingItems;
        init => _startingItems = ContentArrays.Normalize(value);
    }

    /// <summary>The map a new character of this class spawns on.</summary>
    public required MapId StartMap { get; init; }

    /// <summary>The tile a new character of this class spawns on.</summary>
    public required TilePosition StartPosition { get; init; }

    /// <summary>The direction a new character of this class faces on spawn.</summary>
    public required Direction StartDirection { get; init; }
}
