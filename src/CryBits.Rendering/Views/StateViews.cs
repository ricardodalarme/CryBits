using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Rendering.Views;

/// <summary>A player's public identity.</summary>
/// <param name="Name">The character name.</param>
/// <param name="Class">The class definition.</param>
public readonly record struct ProfileView(string Name, ContentId<ClassDefinition> Class);

/// <summary>The owner's experience, level and attributes.</summary>
/// <param name="Experience">The accumulated experience.</param>
/// <param name="Level">The level.</param>
/// <param name="StatPoints">The unspent stat points.</param>
/// <param name="Strength">The strength attribute.</param>
/// <param name="Endurance">The endurance attribute.</param>
/// <param name="Intelligence">The intelligence attribute.</param>
/// <param name="Agility">The agility attribute.</param>
/// <param name="Will">The will attribute.</param>
/// <param name="CustomStats">
/// The effective values of the game's content-defined stats, in catalog order, or empty when the game
/// defines none.
/// </param>
public readonly record struct ProgressionView(
    long Experience,
    int Level,
    int StatPoints,
    int Strength,
    int Endurance,
    int Intelligence,
    int Agility,
    int Will,
    ImmutableArray<int> CustomStats = default);

/// <summary>An item lying on the ground.</summary>
/// <param name="Item">The item definition.</param>
/// <param name="Amount">The stack size.</param>
public readonly record struct GroundItemView(ContentId<ItemDefinition> Item, int Amount);
