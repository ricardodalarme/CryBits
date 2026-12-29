using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Events;

/// <summary>
/// The walls one player moves between: those of the map and the events that player sees as solid. The
/// server and the player's program build it from the same replicated views, so prediction agrees.
/// </summary>
public sealed class EventWalls : IWallGrid
{
    private readonly HashSet<TilePosition> _blocked = [];
    private MapWalls _walls;

    /// <summary>Whether an event is asking the player something, so they stand still.</summary>
    public bool Held { get; private set; }

    /// <summary>Takes the walls of a map, with nothing seen yet.</summary>
    /// <param name="walls">The map walls.</param>
    /// <param name="held">Whether an event is asking the player something.</param>
    public EventWalls Reset(MapWalls walls, bool held)
    {
        _walls = walls;
        _blocked.Clear();
        Held = held;
        return this;
    }

    /// <summary>Adds one event copy of the map the player sees; it blocks when its page says so.</summary>
    public void Add(ContentSnapshot content, int placement, int page)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (
            content.Maps.TryGet(_walls.Map, out var map)
            && placement < map.Definition.Events.Length
            && content.Definitions.Events.TryGet(map.Definition.Events[placement].Event, out var definition)
            && page < definition.Pages.Length
            && definition.Pages[page].Blocks
        )
        {
            Block(map.Definition.Events[placement]);
        }
    }

    /// <summary>Takes the map walls and what the player sees there.</summary>
    public EventWalls Set(MapWalls walls, ContentSnapshot content, in EventViews views)
    {
        Reset(walls, views.Prompt.IsOpen);
        if (views.Map == walls.Map)
        {
            for (var index = 0; index < views.Count; index++)
            {
                Add(content, views[index].Placement, views[index].Page);
            }
        }

        return this;
    }

    private void Block(EventPlacement placement)
    {
        for (var y = 0; y < placement.Height; y++)
        {
            for (var x = 0; x < placement.Width; x++)
            {
                _blocked.Add(new TilePosition(placement.Position.X + x, placement.Position.Y + y));
            }
        }
    }

    /// <inheritdoc />
    public bool IsSolid(TilePosition tile) => _blocked.Contains(tile) || _walls.IsSolid(tile);

    /// <inheritdoc />
    public FloorTiles FloorsAt(TilePosition tile) => _walls.FloorsAt(tile);
}
