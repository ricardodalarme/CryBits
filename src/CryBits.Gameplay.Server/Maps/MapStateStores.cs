using CryBits.Gameplay.Server.Services;

namespace CryBits.Gameplay.Server.Maps;

/// <summary>Per-character saved store for explored map fog chunks.</summary>
public sealed class ExploredStore() : CharacterSectionStore(SectionNameValue, MaxEntries)
{
    /// <summary>The save section name for explored chunks.</summary>
    public const string SectionNameValue = "rpg.explored";

    /// <summary>The maximum number of saved map fog chunks per character.</summary>
    public const int MaxEntries = 4096;
}
