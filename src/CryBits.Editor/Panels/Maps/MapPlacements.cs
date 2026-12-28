using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Maps;

/// <summary>Adds, moves and removes the spawns, NPCs and warps of the open map.</summary>
public sealed class MapPlacements
{
    private readonly MapDraft _draft;

    internal MapPlacements(MapDraft draft)
    {
        _draft = draft;
    }

    /// <summary>Removes the spawn authored on a tile and its mirror.</summary>
    /// <param name="tile">The tile that hosts the spawn.</param>
    /// <returns><see langword="true"/> when the spawn was removed.</returns>
    public bool RemoveSpawn(TilePosition tile)
    {
        if (_draft.Map is null || MapEditFactory.FindSpawn(_draft.Map.Definition, tile) is not { } spawn)
        {
            _draft.Report("No spawn is authored on that tile.");
            return false;
        }

        return _draft.ApplySequence(MapEditFactory.RemoveSpawn(_draft.Map, spawn));
    }

    /// <summary>Removes the NPC placement authored on a tile and its mirror.</summary>
    /// <param name="tile">The tile that hosts the placement.</param>
    /// <returns><see langword="true"/> when the placement was removed.</returns>
    public bool RemoveNpc(TilePosition tile)
    {
        if (_draft.Map is null || MapEditFactory.FindNpc(_draft.Map.Definition, tile) is not { } placement)
        {
            _draft.Report("No NPC placement is authored on that tile.");
            return false;
        }

        return _draft.ApplySequence(MapEditFactory.RemoveNpc(_draft.Map, placement));
    }

    /// <summary>Moves the NPC placement authored on one tile to another tile.</summary>
    /// <param name="from">The tile that currently hosts the placement.</param>
    /// <param name="to">The destination tile.</param>
    /// <returns><see langword="true"/> when the move was staged.</returns>
    public bool MoveNpc(TilePosition from, TilePosition to)
    {
        if (_draft.Map is null)
        {
            return false;
        }

        if (MapEditFactory.FindNpc(_draft.Map.Definition, from) is null)
        {
            _draft.Report("No NPC placement is authored on that tile.");
            return false;
        }

        if (!_draft.Map.Definition.Contains(to))
        {
            _draft.Report("The NPC destination is outside the map bounds.");
            return false;
        }

        if (
            MapEditFactory.FindNpc(_draft.Map.Definition, to) is not null
            || MapEditFactory.FindSpawn(_draft.Map.Definition, to) is not null
        )
        {
            _draft.Report("The destination tile already hosts a placement or spawn.");
            return false;
        }

        return _draft.ApplySequence(MapEditFactory.MoveNpc(_draft.Map, from, to));
    }

    /// <summary>Adds a warp edge and its tile mirror.</summary>
    /// <param name="from">The tile that triggers the warp.</param>
    /// <param name="target">The warp destination.</param>
    /// <returns><see langword="true"/> when the warp was staged.</returns>
    public bool AddWarp(TilePosition from, WarpTarget target)
    {
        if (_draft.Map is null)
        {
            return false;
        }

        if (!_draft.Map.Definition.Contains(from))
        {
            _draft.Report("The warp source is outside the map bounds.");
            return false;
        }

        if (MapEditFactory.FindWarp(_draft.Map.Definition, from) is not null)
        {
            _draft.Report("A warp already starts on that tile.");
            return false;
        }

        return _draft.ApplySequence(MapEditFactory.AddWarp(_draft.Map, new WarpEdge(from, target)));
    }

    /// <summary>Removes the warp that starts on a tile and its mirror.</summary>
    /// <param name="from">The tile that triggers the warp.</param>
    /// <returns><see langword="true"/> when the warp was removed.</returns>
    public bool RemoveWarp(TilePosition from)
    {
        if (_draft.Map is null || MapEditFactory.FindWarp(_draft.Map.Definition, from) is null)
        {
            _draft.Report("No warp starts on that tile.");
            return false;
        }

        return _draft.ApplySequence(MapEditFactory.RemoveWarp(_draft.Map, from));
    }

    /// <summary>Adds a named spawn and its tile mirror.</summary>
    /// <param name="tile">The global tile to spawn on.</param>
    /// <param name="kind">The spawn kind.</param>
    /// <param name="facing">The facing applied to the spawned actor.</param>
    /// <returns><see langword="true"/> when the spawn was staged.</returns>
    public bool PlaceSpawn(TilePosition tile, SpawnKind kind, Direction facing)
    {
        if (_draft.Map is null)
        {
            return false;
        }

        if (!_draft.Map.Definition.Contains(tile))
        {
            _draft.Report("The spawn tile is outside the map bounds.");
            return false;
        }

        if (MapEditFactory.FindSpawn(_draft.Map.Definition, tile) is not null)
        {
            _draft.Report("A spawn already exists on that tile.");
            return false;
        }

        if (MapEditFactory.FindNpc(_draft.Map.Definition, tile) is not null)
        {
            _draft.Report("An NPC placement hosts that tile; the spawn mirror would overwrite it.");
            return false;
        }

        if (kind == SpawnKind.Npc)
        {
            _draft.Report("Use the NPC tool to author an NPC spawn and its placement.");
            return false;
        }

        var spawn = new SpawnPoint(MapEditFactory.NextSpawnId(_draft.Map.Definition), tile, facing, kind);
        return _draft.ApplySequence(MapEditFactory.AddSpawn(_draft.Map, spawn));
    }

    /// <summary>Adds an NPC placement and its tile mirror.</summary>
    /// <param name="tile">The global tile to place the NPC on.</param>
    /// <param name="npc">The NPC definition to reference.</param>
    /// <param name="world">The exact world position inside the tile, or <see langword="null"/> for the tile center.</param>
    /// <returns><see langword="true"/> when the placement was staged.</returns>
    public bool PlaceNpc(TilePosition tile, ContentId<NpcDefinition> npc, WorldPosition? world = null)
    {
        if (_draft.Map is null)
        {
            return false;
        }

        if (!_draft.Map.Definition.Contains(tile))
        {
            _draft.Report("The NPC tile is outside the map bounds.");
            return false;
        }

        if (MapEditFactory.FindNpc(_draft.Map.Definition, tile) is not null)
        {
            _draft.Report("An NPC placement already exists on that tile.");
            return false;
        }

        if (MapEditFactory.FindSpawn(_draft.Map.Definition, tile) is not null)
        {
            _draft.Report("A spawn already hosts that tile; the NPC mirror would overwrite it.");
            return false;
        }

        return _draft.ApplySequence(MapEditFactory.AddNpc(_draft.Map, new NpcPlacement(npc, tile, world: world)));
    }
}
