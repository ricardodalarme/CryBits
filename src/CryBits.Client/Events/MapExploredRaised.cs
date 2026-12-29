using System.Collections.Immutable;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Maps;

namespace CryBits.Client.Events;

/// <summary>The server told what the character has explored of a map.</summary>
public sealed record MapExploredRaised : ClientEvent
{
    /// <summary>Creates a report of explored ground.</summary>
    public static MapExploredRaised Create(MapId map, ImmutableArray<ExploredChunk> chunks) =>
        new() { Map = map, Chunks = chunks };

    /// <summary>The map.</summary>
    public MapId Map { get; init; }

    /// <summary>The explored chunks.</summary>
    public ImmutableArray<ExploredChunk> Chunks { get; init; }
}
