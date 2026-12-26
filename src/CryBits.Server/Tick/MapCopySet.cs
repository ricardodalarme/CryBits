using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Server.Characters;
using CryBits.Server.Options;
using CryBits.Server.Sessions;
using CryBits.Server.World;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;
using System.Buffers;
using CryBits.Simulation.Game;

namespace CryBits.Server.Ticking;

/// <summary>
/// Private copies of maps. A copy is a zone that runs one map for one party or player. The simulation only
/// asks to go to a map; this class picks the copy, sends out who no longer belongs to it, and closes it once
/// nobody is left. Copies live in memory only: after a restart a character saved inside one returns to its
/// entrance. Everything here runs on the tick thread, between ticks.
/// </summary>
public sealed class MapCopySet
{
    private readonly ISessionManager _sessions;
    private readonly IWorldRuntime _world;
    private readonly IContentReadiness _content;
    private readonly MapCopyDirectory _directory;
    private readonly CharacterLocations _locations;
    private readonly PartyRegistry? _parties;
    private readonly OutboundSends _sends;
    private readonly ILogger _logger;

    internal MapCopySet(
        ISessionManager sessions,
        IWorldRuntime world,
        IContentReadiness content,
        IZoneLayout layout,
        ZoneDirectory zones,
        CharacterLocations locations,
        PartyRegistry? parties,
        ServerOptions options,
        OutboundSends sends,
        ILogger logger)
    {
        _sessions = sessions;
        _world = world;
        _content = content;
        _locations = locations;
        _parties = parties;
        _directory = new MapCopyDirectory(
            zones.Game, layout, world.FindZone, parties is null ? null : new PartyMapCopyGroups(parties),
            new TickRate(options.TickRate), options.MaxMapCopies);
        _sends = sends;
        _logger = logger;
    }

    private Dictionary<SessionId, SpawnedCharacter> _spawned => _locations.Spawned;

    private Dictionary<EntityKey, SpawnedCharacter> _lingering => _locations.Lingering;

    internal MapCopyDirectory OpenCopies => _directory;

    internal bool IsCopy(ZoneId zone) => _directory.IsCopy(zone);

    /// <summary>Gets how many map copies are open.</summary>
    public int MapCopyCount => _directory.Count;

    internal void LogOpened(MapId map, ZoneId? zone) =>
        _logger.LogInformation("Opened copy {ZoneId} of map {MapId}; {Count} open.", zone, map, _directory.Count);

    /// <summary>The place a character goes when it cannot stay in a copy: its door, or the class start.</summary>
    private static bool TryFindWayOut(
        ContentSnapshot content,
        MapId map,
        ContentId<CryBits.Content.Definitions.ClassDefinition> characterClass,
        out MapId target,
        out TilePosition tile)
    {
        if (MapEntrance.TryFind(content.Maps, map, out target, out tile))
        {
            return true;
        }

        if (!content.Definitions.Classes.TryGet(characterClass, out var definition))
        {
            return false;
        }

        (target, tile) = (definition.StartMap, definition.StartPosition);
        return true;
    }

    /// <summary>
    /// Moves a character that is entering the world into the copy it left, or out to the entrance when that
    /// copy no longer exists, such as after a restart.
    /// </summary>
    internal ZoneState PlaceInCopy(
        ZoneState zone,
        ContentSnapshot content,
        ref CharacterSpawnRequest spawn)
    {
        var saved = spawn.Components.Position;
        if (!content.Maps.TryGet(saved.Map, out var map) || map.Definition.Copy.IsShared)
        {
            return zone;
        }

        if (_directory.Find(map.Definition, spawn.Key) is { } copy)
        {
            return copy;
        }

        if (!TryFindWayOut(content, saved.Map, spawn.Components.Profile.Class, out var target, out var tile)
            || !content.Maps.TryGet(target, out var outside)
            || _world.FindZone(outside.Definition.Zone) is not { } shared)
        {
            return zone;
        }

        spawn = spawn with
        {
            Components = spawn.Components with { Position = new Position(target, tile.ToWorldCenter(), saved.Facing) },
        };
        return shared;
    }

    /// <summary>Sends out every character in a party's copy that is no longer in that party.</summary>
    internal void ExpelFromCopies()
    {
        if (_directory.Count == 0 || _parties is null || _content.Snapshot is not { } content)
        {
            return;
        }

        foreach (var pair in _spawned)
        {
            if (ShouldLeave(pair.Value) && SendOut(content, pair.Value))
            {
                // A party of one breaks up, so whoever stayed did not leave it.
                if (_parties.TryGetParty(new PartyId(_directory.GroupOfCopy(pair.Value.Zone)), out _))
                {
                    Notify(pair.Key, content, "rpg.copy.left_party", "You left the party, so you were sent outside.");
                }
                else
                {
                    Notify(pair.Key, content, "rpg.copy.party_ended", "Your party broke up, so you were sent outside.");
                }
            }
        }

        foreach (var character in _lingering.Values)
        {
            if (ShouldLeave(character))
            {
                _ = SendOut(content, character);
            }
        }
    }

    private bool ShouldLeave(SpawnedCharacter character) => _directory.HasLeft(character.Zone, character.Key);

    private bool SendOut(ContentSnapshot content, SpawnedCharacter character)
    {
        if (_world.FindZone(character.Zone) is not { } zone
            || !zone.World.Entities.IsAlive(character.Handle)
            || !zone.World.Has<ZoneTransfer>(character.Handle)
            || !zone.World.Has<PlayerProfile>(character.Handle)
            || !TryFindWayOut(
                content,
                zone.CopyOf,
                zone.World.Read<PlayerProfile>(character.Handle).Class,
                out var target,
                out var tile)
            || !content.Maps.TryGet(target, out var outside))
        {
            return false;
        }

        var leaving = new ZoneTransfer(outside.Definition.Zone, target, tile, TransferState.Committed);
        if (zone.World.Read<ZoneTransfer>(character.Handle) == leaving)
        {
            return false;
        }

        using var write = zone.World.Write<ZoneTransfer>(character.Handle);
        write.Value = leaving;
        return true;
    }

    // Closes the copies that nobody is in any more.
    internal void CloseEmptyCopies(Tick tick)
    {
        if (_directory.Count == 0)
        {
            return;
        }

        foreach (var (id, map) in _directory.CloseEmpty(tick, IsOccupied))
        {
            LogClosed(id, map);
        }
    }

    private bool IsOccupied(ZoneId zone)
    {
        foreach (var character in _spawned.Values)
        {
            if (character.Zone == zone)
            {
                return true;
            }
        }

        foreach (var character in _lingering.Values)
        {
            if (character.Zone == zone)
            {
                return true;
            }
        }

        return false;
    }

    internal void CloseCopy(ZoneId id) => _ = _directory.Close(id);

    private void LogClosed(ZoneId id, MapId map) =>
        _logger.LogInformation("Closed copy {ZoneId} of map {MapId}; {Count} open.", id, map, _directory.Count);

    /// <summary>Tells one player something, in the chat, in the game's language when the key is translated.</summary>
    internal void Notify(SessionId session, ContentSnapshot content, string key, string fallback)
    {
        if (!_sessions.TryGetFrames(session, out var frames))
        {
            return;
        }

        var text = content.Localization.TryGet(new LocalizationKey(key), out var localized) ? localized : fallback;
        var payload = new ArrayBufferWriter<byte>(128);
        if (!MessageRegistry.TryWrite(MessageIds.ServerNotice, new ServerNotice(text), payload))
        {
            return;
        }

        var send = frames.SendAsync(MessageIds.ServerNotice, MessageChannel.Control, payload.WrittenMemory);
        if (!send.IsCompletedSuccessfully)
        {
            _ = _sends.ObserveAsync(send.AsTask(), session);
        }
    }

    private readonly record struct CopyKey(MapId Map, PartyId Party, EntityKey Player);

    private sealed class MapCopy(CopyKey key, int resetSeconds)
    {
        public CopyKey Key { get; } = key;

        public int ResetSeconds { get; } = resetSeconds;

        public long? EmptySinceTick { get; set; }
    }
}
