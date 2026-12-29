using CryBits.Gameplay.Server.Services;

namespace CryBits.Gameplay.Server.Cutscenes;

/// <summary>Per-character saved store for seen and unfinished cutscenes.</summary>
public sealed class CutsceneHistoryStore() : CharacterSectionStore(SectionNameValue)
{
    /// <summary>The save section name for cutscene history.</summary>
    public const string SectionNameValue = "rpg.cutscene_history";
}
