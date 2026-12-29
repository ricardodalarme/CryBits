using System.Collections.Immutable;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Maps;

namespace CryBits.Client.Events;

/// <summary>The marks of the player's map arrived.</summary>
public sealed record MapMarksRaised : ClientEvent
{
    /// <summary>Creates an event with every mark of one map.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="map">The map.</param>
    /// <param name="marks">The marks, which replace the earlier ones.</param>
    /// <returns>The event.</returns>
    public static MapMarksRaised Create(ulong serverTick, MapId map, ImmutableArray<MapMark> marks) =>
        new()
        {
            ServerTick = serverTick,
            Map = map,
            Marks = marks,
        };

    /// <summary>The map.</summary>
    public MapId Map { get; init; }

    /// <summary>The marks, which replace the earlier ones.</summary>
    public ImmutableArray<MapMark> Marks { get; init; }
}
