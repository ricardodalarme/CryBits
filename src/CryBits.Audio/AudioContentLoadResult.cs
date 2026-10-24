using CryBits.Core.Ids;

namespace CryBits.Audio;

/// <summary>
/// What one content activation did to the audio bank.
/// </summary>
/// <param name="Revision">The revision that became active.</param>
/// <param name="Loaded">Assets decoded and loaded from the new revision.</param>
/// <param name="Reused">
/// Assets whose identity and content hash were unchanged; their handles, and therefore any playback,
/// survived the switch.
/// </param>
/// <param name="Unloaded">Handles freed because the asset was removed or its bytes changed.</param>
/// <param name="Missing">Audio assets of the revision whose bytes could not be loaded.</param>
public readonly record struct AudioContentLoadResult(
    ContentRevision Revision,
    int Loaded,
    int Reused,
    int Unloaded,
    int Missing)
{
    /// <summary>The number of audio assets the engine can now play.</summary>
    public int Available => Loaded + Reused;

    /// <summary>Returns whether the revision contributed no playable audio at all.</summary>
    public bool IsEmpty => Available == 0;
}
