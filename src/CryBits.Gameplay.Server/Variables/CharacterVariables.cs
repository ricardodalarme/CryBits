using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Server.Variables;

/// <summary>Restores the variable state of a character that enters the world.</summary>
public static class CharacterVariables
{
    /// <summary>Clears the old owner and restores its saved variable section.</summary>
    /// <param name="variables">The world variable store, or <see langword="null"/> when variables are off.</param>
    /// <param name="character">The character identity.</param>
    /// <param name="section">The saved variable section text, or <see langword="null"/> when none was saved.</param>
    /// <param name="warn">Reports an unreadable saved section.</param>
    public static void Restore(VariableStore? variables, EntityKey character, string? section, Action<string> warn)
    {
        ArgumentNullException.ThrowIfNull(warn);
        if (variables is null)
        {
            return;
        }

        variables.ClearOwner(VariableScope.Character, character.Value);
        if (section is not null && !variables.TryRestoreCharacterSection(character, section))
        {
            warn(
                "The saved variables of character "
                    + character.Value.ToString("D")
                    + " could not all be read. What was read is used, the saved data is kept as it is, and changes made to variables in this session are not saved."
            );
        }
    }
}
