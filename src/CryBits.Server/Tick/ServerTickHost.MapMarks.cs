using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Systems.Common;
using CryBits.Simulation.Systems.Death;
using CryBits.Simulation.Systems.Maps;
using System.Collections.Immutable;

namespace CryBits.Server.Ticking;

public sealed partial class ServerTickHost
{
    // Marks only guide the way, so twice a second is enough.
    private const int MapMarkTicks = 15;

    private readonly Dictionary<SessionId, ulong> _mapMarks = [];
    private readonly List<MapMark> _markScratch = [];

    // Each player is told where their party, the friendly characters they can see and their own death are
    // on their map, and only when that changed. Monsters are never listed.
    private void UpdateMapMarks(Tick tick)
    {
        if (tick.Value % MapMarkTicks != 0 || _content.Snapshot is not { } content)
        {
            return;
        }

        foreach (var entry in _observers.Values)
        {
            if (entry.Observer is null
                || entry.CharacterKey.IsEmpty
                || _world.FindZone(entry.Zone) is not { } zone
                || !zone.World.Entities.IsAlive(entry.LocalPlayer)
                || !zone.World.Has<Position>(entry.LocalPlayer))
            {
                continue;
            }

            MapId map = zone.World.Read<Position>(entry.LocalPlayer).Map;
            UpdateMapFog(entry, map, content);
            _markScratch.Clear();
            AddNoteMarks(entry, map);
            AddDeathMark(entry, map);
            AddPartyMarks(entry, map, content);
            AddCharacterMarks(entry, zone.World, map, content);

            ulong hash = Mix(0xcbf29ce484222325UL, (ulong)(uint)map.Value.GetHashCode());
            foreach (MapMark mark in _markScratch)
            {
                hash = Mix(hash, (ulong)mark.Kind);
                hash = Mix(hash, (ulong)(uint)mark.Subject.GetHashCode());
                hash = Mix(hash, ((ulong)(uint)mark.X << 32) | (uint)mark.Y);
                hash = Mix(hash, (ulong)(uint)mark.Text.GetHashCode(StringComparison.Ordinal));
            }

            var told = _mapMarks.TryGetValue(entry.Session, out var previous);
            if ((told && previous == hash) || (!told && _markScratch.Count == 0))
            {
                continue;
            }

            _mapMarks[entry.Session] = hash;
            var message = new MapMarks(map.Value, [.. _markScratch], (ulong)tick.Value);
            SendEvent(entry, entry.Emitter.EmitMapMarksAsync(message));
        }

        _markScratch.Clear();
    }

    // Notes go first, so a crowded map never hides what the player wrote.
    private void AddNoteMarks(ServerObserverReplication entry, MapId map)
    {
        if (_variables is null)
        {
            return;
        }

        foreach (var note in MapNotes.On(_variables, entry.CharacterKey, map))
        {
            _markScratch.Add(new MapMark(
                MapMarkKind.Note, Guid.Empty, note.Position.X, note.Position.Y, note.Text));
        }
    }

    private void AddDeathMark(ServerObserverReplication entry, MapId map)
    {
        if (_variables is not null
            && DeathPlace.TryGet(_variables, entry.CharacterKey, out var deathMap, out var tile)
            && deathMap == map)
        {
            AddMark(MapMarkKind.Death, Guid.Empty, tile);
        }
    }

    private void AddPartyMarks(ServerObserverReplication entry, MapId map, ContentSnapshot content)
    {
        if (_parties is null || !_parties.TryGetParty(entry.CharacterKey, out var view))
        {
            return;
        }

        for (var index = 0; index < view.MemberCount; index++)
        {
            var member = view.MemberAt(index);

            // Another copy of the same map is another place, so the zone has to match too.
            if (member == entry.CharacterKey
                || !TryFindObserver(member, out var other)
                || other.Zone != entry.Zone
                || _world.FindZone(other.Zone) is not { } zone
                || !zone.World.Entities.IsAlive(other.LocalPlayer)
                || !zone.World.Has<Position>(other.LocalPlayer)
                || IsInvisible(zone.World, other.LocalPlayer, content))
            {
                continue;
            }

            var position = zone.World.Read<Position>(other.LocalPlayer);
            if (position.Map == map)
            {
                AddMark(MapMarkKind.Party, member.Value, position.Tile);
            }
        }
    }

    private void AddCharacterMarks(ServerObserverReplication entry, Simulation.Ecs.World world, MapId map, ContentSnapshot content)
    {
        if (!world.Components.TryGet<NpcState>(out _))
        {
            return;
        }

        foreach (var handle in world.Query<NpcState, Position>())
        {
            var position = world.Read<Position>(handle);
            if (position.Map != map
                || !content.Definitions.Npcs.TryGet(world.Read<NpcState>(handle).Definition, out var npc)
                || !npc.IsLandmark
                || (world.Has<Contracts.Components.Vitals>(handle) && world.Read<Contracts.Components.Vitals>(handle).IsDead)
                || NpcSight.Apart(world, entry.LocalPlayer, handle)
                || IsUnderFog(entry.CharacterKey, map, position.Tile, content))
            {
                continue;
            }

            AddMark(MapMarkKind.Character, npc.Id.Value, position.Tile);
        }
    }

    private bool IsUnderFog(EntityKey character, MapId map, TilePosition tile, ContentSnapshot content) =>
        _variables is not null
        && content.Maps.TryGet(map, out var found)
        && found.Definition.Minimap is { Enabled: true, Fog: true }
        && !Explored.Has(_variables, character, map, tile);

    private static bool IsInvisible(Simulation.Ecs.World world, EntityHandle handle, ContentSnapshot content)
    {
        if (!world.Components.TryGet<ActiveStatuses>(out _) || !world.Has<ActiveStatuses>(handle))
        {
            return false;
        }

        var statuses = world.Read<ActiveStatuses>(handle);
        foreach (var status in statuses.Slots)
        {
            if (!status.IsEmpty
                && content.Definitions.Get<StatusDefinition>().TryGet(status.StatusId, out var definition)
                && (definition.Restrictions & StatusRestriction.Invisible) != 0)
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
            _markScratch.Add(new MapMark(
                kind,
                subject,
                (tile.X * WorldUnits.PerTile) + (WorldUnits.PerTile / 2),
                (tile.Y * WorldUnits.PerTile) + (WorldUnits.PerTile / 2),
                string.Empty));
        }
    }
}
