using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Simulation.State;

/// <summary>
/// Per-character state that is saved in its own versioned <see cref="ModuleSaveSection"/> rather than in
/// the game maker's variable store.
/// </summary>
public interface ICharacterSaveState
{
    /// <summary>The <see cref="ModuleSaveSection.Name"/> this state is saved under.</summary>
    string SectionName { get; }

    /// <summary>
    /// Captures a character's saved section, or returns <see langword="null"/> when the character has no
    /// stored data for this feature.
    /// </summary>
    /// <param name="character">The character identity.</param>
    ModuleSaveSection? CaptureCharacterSection(EntityKey character);

    /// <summary>Restores a character's saved section from JSON.</summary>
    /// <param name="character">The character identity.</param>
    /// <param name="json">The serialized payload.</param>
    /// <returns>
    /// <see langword="false"/> when not all of it could be read. Implementations keep the stored payload as
    /// it was so data is never silently dropped.
    /// </returns>
    bool TryRestoreCharacterSection(EntityKey character, string json);

    /// <summary>Clears every stored entry for one character.</summary>
    /// <param name="characterId">The character identity value.</param>
    void ClearOwner(Guid characterId);
}
