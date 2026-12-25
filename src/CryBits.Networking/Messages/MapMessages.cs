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
