using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Rendering.Views;

/// <summary>A player's public identity.</summary>
/// <param name="Name">The character name.</param>
/// <param name="Class">The class definition.</param>
/// <param name="Mark">The staff role mark shown before the name, or empty for none.</param>
/// <param name="Color">The name colour as <c>0xFFRRGGBB</c>, or zero for the usual one.</param>
/// <param name="StaffFlags">The staff role flags of the character.</param>
public readonly record struct ProfileView(
    string Name,
    ContentId<ClassDefinition> Class,
    string Mark = "",
    uint Color = 0,
    byte StaffFlags = 0
)
{
    /// <summary>The name as players read it, with the staff role mark before it when one is set.</summary>
    public string DisplayName => string.IsNullOrEmpty(Mark) ? Name : Mark + " " + Name;
}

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
    ImmutableArray<int> CustomStats = default
);
