using CryBits.Contracts.Modules;
using CryBits.Core.Collections;

namespace CryBits.Gameplay.Shared.Characters;

/// <summary>What events changed about how a player's name is shown, for everyone to see.</summary>
/// <param name="Title">The key of the words under the name, or empty for none.</param>
/// <param name="Color">The colour as <c>0xFFRRGGBB</c>, or zero for the usual one.</param>
[Component("rpg.name_style", SeenBy = Audience.Everyone)]
public readonly record struct NameStyle(FixedString64 Title, uint Color)
{
    /// <summary>The character variable that remembers the title.</summary>
    public const string TitleVariable = "rpg.title";

    /// <summary>The character variable that remembers the colour.</summary>
    public const string ColorVariable = "rpg.name_color";
}
