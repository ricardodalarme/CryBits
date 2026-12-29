using CryBits.Content.Definitions.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Maps;

/// <summary>One copy of an event on a map.</summary>
/// <remarks>
/// The <see cref="Key"/> names this copy for as long as it exists: what a player did to it is remembered
/// under it, so moving the copy keeps that memory and removing it forgets it.
/// </remarks>
public sealed record EventPlacement
{
    /// <summary>The most tiles one side of a placement can cover.</summary>
    public const int MaxTiles = 32;

    /// <summary>The most events one map can hold.</summary>
    public const int MaxPerMap = 128;

    /// <summary>Initializes a placement.</summary>
    public EventPlacement(
        Guid key,
        ContentId<EventDefinition> @event,
        TilePosition position,
        int width = 1,
        int height = 1
    )
    {
        if (key == Guid.Empty)
        {
            throw new ArgumentException("An event placement needs a key.", nameof(key));
        }

        if (width is < 1 or > MaxTiles || height is < 1 or > MaxTiles)
        {
            throw new ArgumentOutOfRangeException(
                nameof(width),
                width,
                $"An event covers 1 to {MaxTiles} tiles on each side."
            );
        }

        Key = key;
        Event = @event;
        Position = position;
        Width = width;
        Height = height;
    }

    /// <summary>The identity of this copy.</summary>
    public Guid Key { get; }

    /// <summary>The event it is a copy of.</summary>
    public ContentId<EventDefinition> Event { get; }

    /// <summary>The top left tile it covers.</summary>
    public TilePosition Position { get; }

    /// <summary>How many tiles it covers across.</summary>
    public int Width { get; }

    /// <summary>How many tiles it covers down.</summary>
    public int Height { get; }
}
