using CryBits.Contracts.Modules.Wire;

namespace CryBits.Contracts.Modules;

/// <summary>A player writes a note on a map, or takes one away.</summary>
/// <param name="Map">The map the note is on.</param>
/// <param name="X">Where, in world units.</param>
/// <param name="Y">Where, in world units.</param>
/// <param name="Text">What the note says; it may be empty.</param>
/// <param name="Remove">Whether to take the note at that exact place away.</param>
[Command("rpg.map_note")]
public readonly partial record struct SetMapNote(Guid Map, int X, int Y, string Text, bool Remove)
{
    /// <summary>The most notes one player keeps on one map.</summary>
    public const int MaxPerMap = 16;

    /// <summary>The most characters one note holds.</summary>
    public const int MaxTextLength = 40;
}
