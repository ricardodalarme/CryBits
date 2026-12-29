using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Maps;

/// <summary>Tells each player what guides them on their map: explored fog, their party, landmarks and notes.</summary>
public sealed class MapViews
{
    // Marks only guide the way, so twice a second is enough.
    private const int MapMarkTicks = 15;

    private readonly IMapObservers _observers;
    private readonly PartyRegistry? _parties;
    private readonly MapNotesStore? _notes;
    private readonly ExploredStore? _explored;
    private readonly Dictionary<Guid, ulong> _mapMarks = [];
    private readonly Dictionary<Guid, ToldFog> _mapFog = [];
    private readonly List<MapMark> _markScratch = [];
    private readonly List<MapObserver> _observerScratch = [];

    /// <summary>Creates the map view producer.</summary>
    /// <param name="observers">The live observers of the host.</param>
    /// <param name="parties">The world-scoped party registry, or <see langword="null"/>.</param>
    /// <param name="notes">The per-character map notes store, or <see langword="null"/>.</param>
    /// <param name="explored">The per-character explored map fog store, or <see langword="null"/>.</param>
    public MapViews(
        IMapObservers observers,
        PartyRegistry? parties,
        MapNotesStore? notes = null,
        ExploredStore? explored = null
    )
    {
        _observers = observers ?? throw new ArgumentNullException(nameof(observers));
        _parties = parties;
        _notes = notes;
        _explored = explored;
    }

    /// <summary>
    /// Forgets what a session was told, when it leaves the world. A move to another zone is not leaving: the
    /// client still holds the marks, so a new place with none must say so.
    /// </summary>
    /// <param name="session">The observer's session identity value.</param>
    public void Forget(Guid session)
    {
        _ = _mapMarks.Remove(session);
        _ = _mapFog.Remove(session);
    }

    /// <summary>Updates the map marks and explored fog of every live observer.</summary>
    /// <param name="tick">The authoritative tick.</param>
    public void Update(Tick tick)
    {
        if (tick.Value % MapMarkTicks != 0 || _observers.Content is not { } content)
        {
            return;
        }

        _observers.Collect(_observerScratch);
        foreach (var entry in _observerScratch)
        {
            if (
                !_observers.TryFindZone(entry.Zone, out var world)
                || !world.Entities.IsAlive(entry.LocalPlayer)
                || !world.Has<Position>(entry.LocalPlayer)
            )
            {
                continue;
            }

            var map = world.Read<Position>(entry.LocalPlayer).Map;
            UpdateMapFog(entry, map, content, tick);
            _markScratch.Clear();
            AddNoteMarks(entry, map);
            AddDeathMark(entry, world, map);
            AddPartyMarks(entry, map, content);
            AddCharacterMarks(entry, world, map, content);

            var hash = Mix(0xcbf29ce484222325UL, (uint)map.Value.GetHashCode());
            foreach (var mark in _markScratch)
            {
                hash = Mix(hash, (ulong)mark.Kind);
                hash = Mix(hash, (uint)mark.Subject.GetHashCode());
                hash = Mix(hash, ((ulong)(uint)mark.X << 32) | (uint)mark.Y);
                hash = Mix(hash, (uint)mark.Text.GetHashCode(StringComparison.Ordinal));
            }

            var told = _mapMarks.TryGetValue(entry.Session, out var previous);
            if ((told && previous == hash) || (!told && _markScratch.Count == 0))
            {
                continue;
            }

            _mapMarks[entry.Session] = hash;
            _observers.Send(entry.Session, new MapMarks(map.Value, [.. _markScratch], (ulong)tick.Value), tick);
        }

        _markScratch.Clear();
    }

    // Notes go first, so a crowded map never hides what the player wrote.
    private void AddNoteMarks(MapObserver entry, MapId map)
    {
        if (_notes is null)
        {
            return;
        }

        foreach (var note in MapNotes.On(_notes, entry.Character, map))
        {
            _markScratch.Add(new MapMark(MapMarkKind.Note, Guid.Empty, note.Position.X, note.Position.Y, note.Text));
        }
    }

    private void AddDeathMark(MapObserver entry, World world, MapId map)
    {
        if (DeathPlace.TryGet(world, entry.LocalPlayer, out var deathMap, out var tile) && deathMap == map)
        {
            AddMark(MapMarkKind.Death, Guid.Empty, tile);
        }
    }

    private void AddPartyMarks(MapObserver entry, MapId map, ContentSnapshot content)
    {
        if (_parties is null || !_parties.TryGetParty(entry.Character, out var view))
        {
            return;
        }

        for (var index = 0; index < view.MemberCount; index++)
        {
            var member = view.MemberAt(index);

            // Another copy of the same map is another place, so the zone has to match too.
            if (
                member == entry.Character
                || !_observers.TryFind(member, out var other)
                || other.Zone != entry.Zone
                || !_observers.TryFindZone(other.Zone, out var world)
                || !world.Entities.IsAlive(other.LocalPlayer)
                || !world.Has<Position>(other.LocalPlayer)
                || IsInvisible(world, other.LocalPlayer, content)
            )
            {
                continue;
            }

            var position = world.Read<Position>(other.LocalPlayer);
            if (position.Map == map)
            {
                AddMark(MapMarkKind.Party, member.Value, position.Tile);
            }
        }
    }

    private void AddCharacterMarks(MapObserver entry, World world, MapId map, ContentSnapshot content)
    {
        if (!world.Components.TryGet<NpcState>(out _))
        {
            return;
        }

        foreach (var handle in world.Query<NpcState, Position>())
        {
            var position = world.Read<Position>(handle);
            if (
                position.Map != map
                || !content.Definitions.Npcs.TryGet(world.Read<NpcState>(handle).Definition, out var npc)
                || !npc.IsLandmark
                || (world.Has<VitalPools>(handle) && world.Read<VitalPools>(handle).IsDead)
                || NpcSight.Apart(world, entry.LocalPlayer, handle)
                || IsUnderFog(entry.Character, map, position.Tile, content)
            )
            {
                continue;
            }

            AddMark(MapMarkKind.Character, npc.Id.Value, position.Tile);
        }
    }

    private bool IsUnderFog(EntityKey character, MapId map, TilePosition tile, ContentSnapshot content) =>
        _explored is not null
        && content.Maps.TryGet(map, out var found)
        && found.Definition.Minimap is { Enabled: true, Fog: true }
        && !Explored.Has(_explored, character, map, tile);

    private static bool IsInvisible(World world, EntityHandle handle, ContentSnapshot content)
    {
        if (!world.Components.TryGet<ActiveStatuses>(out _) || !world.Has<ActiveStatuses>(handle))
        {
            return false;
        }

        var statuses = world.Read<ActiveStatuses>(handle);
        foreach (var status in statuses.Slots)
        {
            if (
                !status.IsEmpty
                && content.Definitions.Get<StatusDefinition>().TryGet(status.StatusId, out var definition)
                && (definition.Restrictions & StatusRestriction.Invisible) != 0
            )
            {
                return true;
            }
        }

        return false;
    }

    // Tile centres, so someone shuffling inside one tile does not send the list again.
    private void AddMark(MapMarkKind kind, Guid subject, TilePosition tile)
    {
        if (_markScratch.Count < MapMarks.MaxMarks)
        {
            _markScratch.Add(
                new MapMark(
                    kind,
                    subject,
                    (tile.X * WorldUnits.PerTile) + (WorldUnits.PerTile / 2),
                    (tile.Y * WorldUnits.PerTile) + (WorldUnits.PerTile / 2),
                    string.Empty
                )
            );
        }
    }

    // Each player is told what their character has explored of the map they stand on: everything on arrival,
    // then the chunks that changed.
    private void UpdateMapFog(MapObserver entry, MapId map, ContentSnapshot content, Tick tick)
    {
        if (
            _explored is null
            || !content.Maps.TryGet(map, out var found)
            || found.Definition.Minimap is not { Enabled: true, Fog: true }
        )
        {
            return;
        }

        var character = entry.Character;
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
                var cells = Explored.Chunk(_explored, character, map, x, y);
                if (cells.Length > 0 && (!told.Chunks.TryGetValue((x, y), out var before) || before != cells))
                {
                    told.Chunks[(x, y)] = cells;
                    changed.Add(new ExploredChunk(x, y, cells));
                }
            }
        }

        foreach (var part in changed.Chunk(MapExplored.MaxChunks))
        {
            _observers.Send(entry.Session, new MapExplored(map.Value, [.. part]), tick);
        }

        static int ChunkAt(int tile) => ExploredCells.ChunkOf(ExploredCells.CellOf(tile));
    }

    private static ulong Mix(ulong hash, ulong value) => unchecked((hash ^ value) * 1099511628211UL);

    private sealed record ToldFog(MapId Map, EntityKey Character, Dictionary<(int X, int Y), string> Chunks);
}
