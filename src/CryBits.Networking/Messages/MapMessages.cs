using CryBits.Contracts.Modules;
using System.Collections.Immutable;

namespace CryBits.Networking.Messages;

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

/// <summary>One mark, at a world position on the map the message names.</summary>
public readonly record struct MapMark(MapMarkKind Kind, Guid Subject, int X, int Y, string Text);

/// <summary>
/// Every mark the receiving player may know on the map they stand on. It replaces the marks sent before.
/// </summary>
[Message("rpg.map_marks")]
public readonly partial record struct MapMarks(Guid Map, ImmutableArray<MapMark> Marks, ulong Tick) : IBoundedMessage
{
    /// <summary>The most marks one message carries.</summary>
    public const int MaxMarks = 128;

    string? IBoundedMessage.Violation() =>
        Marks is { IsDefault: false, Length: > MaxMarks } ? "A map has more than 128 marks." : null;
}

/// <summary>One chunk of what the receiving character has explored, as <c>ExploredCells</c> writes it.</summary>
public readonly record struct ExploredChunk(int X, int Y, string Cells);

/// <summary>
/// Chunks of a map the receiving character has explored that changed. A chunk replaces what was sent for
/// its place; a first message of another map starts it over.
/// </summary>
[Message("rpg.map_explored")]
public readonly partial record struct MapExplored(Guid Map, ImmutableArray<ExploredChunk> Chunks) : IBoundedMessage
{
    /// <summary>The most chunks one message carries.</summary>
    public const int MaxChunks = 32;

    string? IBoundedMessage.Violation() =>
        Chunks is { IsDefault: false, Length: > MaxChunks } ? "A map message has more than 32 chunks." : null;
}
