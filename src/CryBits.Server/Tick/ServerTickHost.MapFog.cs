using CryBits.Content.Catalogs;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Simulation.Systems.Maps;

namespace CryBits.Server.Ticking;

public sealed partial class ServerTickHost
{
    private readonly Dictionary<SessionId, ToldFog> _mapFog = [];

    // Each player is told what their character has explored of the map they stand on: everything on arrival,
    // then the chunks that changed.
    private void UpdateMapFog(ServerObserverReplication entry, MapId map, ContentSnapshot content)
    {
        if (_variables is null || !content.Maps.TryGet(map, out var found) || found.Definition.Minimap is not { Enabled: true, Fog: true })
        {
            return;
        }

        var character = entry.CharacterKey;
        if (!_mapFog.TryGetValue(entry.Session, out var told) || told.Map != map || told.Character != character)
        {
            told = new ToldFog(map, character, []);
            _mapFog[entry.Session] = told;
        }

        var bounds = found.Definition.Bounds;
        var changed = new List<ExploredChunk>();
        for (var y = ChunkAt(bounds.Y); y <= ChunkAt(bounds.Y + bounds.Height - 1); y++)
        {
            for (var x = ChunkAt(bounds.X); x <= ChunkAt(bounds.X + bounds.Width - 1); x++)
            {
                var cells = Explored.Chunk(_variables, character, map, x, y);
                if (cells.Length > 0 && (!told.Chunks.TryGetValue((x, y), out var before) || before != cells))
                {
                    told.Chunks[(x, y)] = cells;
                    changed.Add(new ExploredChunk(x, y, cells));
                }
            }
        }

        foreach (var part in changed.Chunk(MapExplored.MaxChunks))
        {
            SendEvent(entry, entry.Emitter.EmitMapExploredAsync(new MapExplored(map.Value, [.. part])));
        }

        static int ChunkAt(int tile) => ExploredCells.ChunkOf(ExploredCells.CellOf(tile));
    }

    private sealed record ToldFog(MapId Map, EntityKey Character, Dictionary<(int X, int Y), string> Chunks);
}
