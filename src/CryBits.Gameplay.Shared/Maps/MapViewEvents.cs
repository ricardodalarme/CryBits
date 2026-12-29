using System.Collections.Immutable;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Maps;

/// <summary>What one mark on the minimap and map stands for.</summary>
public enum MapMarkKind : byte
{
    /// <summary>Another member of the player's party; the subject is the character.</summary>
    Party = 1,

    /// <summary>A friendly character worth finding; the subject is the kind of NPC.</summary>
    Character = 2,

    /// <summary>Where the player last died; the subject is empty.</summary>
    Death = 3,

    /// <summary>A note the player wrote; the text is the note.</summary>
    Note = 4,
}

/// <summary>One mark, at a world position on the map the event names.</summary>
/// <param name="Kind">What the mark stands for.</param>
/// <param name="Subject">The subject identity, or empty.</param>
/// <param name="X">The world x position.</param>
/// <param name="Y">The world y position.</param>
/// <param name="Text">The note text, or empty.</param>
public readonly record struct MapMark(MapMarkKind Kind, Guid Subject, int X, int Y, string Text);

/// <summary>One chunk of what the receiving character has explored, as <c>ExploredCells</c> writes it.</summary>
/// <param name="X">The chunk's x index.</param>
/// <param name="Y">The chunk's y index.</param>
/// <param name="Cells">The explored bits as hex text.</param>
public readonly record struct ExploredChunk(int X, int Y, string Cells);

/// <summary>Every mark the receiving player may know on the map they stand on. It replaces the earlier marks.</summary>
/// <param name="Map">The map the marks belong to.</param>
/// <param name="Marks">The marks.</param>
/// <param name="Tick">The authoritative tick the marks were assembled at.</param>
[Event("rpg.map_marks")]
public readonly partial record struct MapMarks(Guid Map, ImmutableArray<MapMark> Marks, ulong Tick)
{
    /// <summary>The most marks one event carries.</summary>
    public const int MaxMarks = 128;
}

/// <summary>Chunks of a map the receiving character has explored that changed.</summary>
/// <param name="Map">The map the chunks belong to.</param>
/// <param name="Chunks">The changed chunks.</param>
[Event("rpg.map_explored")]
public readonly partial record struct MapExplored(Guid Map, ImmutableArray<ExploredChunk> Chunks)
{
    /// <summary>The most chunks one event carries.</summary>
    public const int MaxChunks = 32;
}
