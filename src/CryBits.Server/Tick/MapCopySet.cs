using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Contracts.Characters;
using CryBits.Contracts.Chat;
using CryBits.Contracts.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Server.Characters;
using CryBits.Server.Options;
using CryBits.Server.Sessions;
using CryBits.Server.World;
using CryBits.Simulation.Party;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;
using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;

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
    private readonly IServerZoneLayout _layout;
    private readonly ZoneDirectory _zones;
    private readonly CharacterLocations _locations;
    private readonly PartyRegistry? _parties;
    private readonly ServerOptions _options;
    private readonly OutboundSends _sends;
    private readonly ILogger _logger;

    internal MapCopySet(
        ISessionManager sessions,
        IWorldRuntime world,
        IContentReadiness content,
        IServerZoneLayout layout,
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
        _layout = layout;
        _zones = zones;
        _locations = locations;
        _parties = parties;
        _options = options;
        _sends = sends;
        _logger = logger;
    }

    private Dictionary<SessionId, SpawnedCharacter> _spawned => _locations.Spawned;

    private Dictionary<EntityKey, SpawnedCharacter> _lingering => _locations.Lingering;

    private readonly Dictionary<CopyKey, ZoneId> _copyZones = [];

    private readonly SortedDictionary<ZoneId, MapCopy> _copies = [];

    private readonly List<ZoneId> _closingCopies = [];

    private ulong _copySequence;

    internal bool IsCopy(ZoneId zone) => _copies.ContainsKey(zone);

    /// <summary>The number of map copies that are open.</summary>
    public int MapCopyCount => _copies.Count;

    /// <summary>Who a character's copy of a map belongs to: its party, or the character alone.</summary>
    private CopyKey CopyOwner(MapDefinition map, EntityKey character) =>
        map.Copy.Kind == MapCopies.Party && _parties is not null && _parties.TryGetPartyId(character, out var party)
            ? new CopyKey(map.Id, party, default)
            : new CopyKey(map.Id, default, character);

    private ZoneState? FindCopy(MapDefinition map, EntityKey character) =>
        _copyZones.TryGetValue(CopyOwner(map, character), out var id) ? _world.FindZone(id) : null;

    /// <summary>Finds the character's copy of a map or opens one; <see langword="null"/> when no more may open.</summary>
    internal ZoneState? FindOrOpenCopy(ContentSnapshot content, MapDefinition map, EntityKey character)
    {
        if (FindCopy(map, character) is { } open)
        {
            return open;
        }

        if (_copies.Count >= _options.MaxMapCopies)
        {
            _logger.LogWarning(
                "No copy of map {MapId} opened for {EntityKey}: all {Count} copies are in use.",
                map.Id,
                character,
                _copies.Count);
            return null;
        }

        var id = CopyZoneId(map.Id, ++_copySequence);
        if (_layout.CreateCopy(id, map.Id) is not { } definition)
        {
            return null;
        }

        var plan = _zones.Add(definition, content);

        var key = CopyOwner(map, character);
        _copyZones[key] = id;
        _copies[id] = new MapCopy(key, map.Copy.EffectiveResetSeconds);
        _logger.LogInformation("Opened copy {ZoneId} of map {MapId}; {Count} open.", id, map.Id, _copies.Count);
        return plan.Zone;
    }

    private static ZoneId CopyZoneId(MapId map, ulong sequence)
    {
        Span<byte> source = stackalloc byte[24];
        _ = map.Value.TryWriteBytes(source);
        BinaryPrimitives.WriteUInt64LittleEndian(source[16..], sequence);

        Span<byte> hash = stackalloc byte[32];
        _ = SHA256.HashData(source, hash);
        return new ZoneId(new Guid(hash[..16]));
    }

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

        if (FindCopy(map.Definition, spawn.Key) is { } copy)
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
        if (_copies.Count == 0 || _parties is null || _content.Snapshot is not { } content)
        {
            return;
        }

        foreach (var pair in _spawned)
        {
            if (ShouldLeave(pair.Value) && SendOut(content, pair.Value))
            {
                // A party of one breaks up, so whoever stayed did not leave it.
                if (_parties.TryGetParty(_copies[pair.Value.Zone].Key.Party, out _))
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

    private bool ShouldLeave(SpawnedCharacter character) =>
        _copies.TryGetValue(character.Zone, out var copy)
        && !copy.Key.Party.Equals(default(PartyId))
        && !(_parties!.TryGetPartyId(character.Key, out var party) && party == copy.Key.Party);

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

    /// <summary>
    /// Closes every copy that has been empty for its map's wait, or whose party no longer exists. Items a
    /// player left on its ground return to that player at their next login.
    /// </summary>
    internal void CloseEmptyCopies(Tick tick)
    {
        if (_copies.Count == 0)
        {
            return;
        }

        foreach (var (id, copy) in _copies)
        {
            if (IsOccupied(id))
            {
                copy.EmptySinceTick = null;
                continue;
            }

            copy.EmptySinceTick ??= tick.Value;
            var abandoned = !copy.Key.Party.Equals(default(PartyId))
                && _parties?.TryGetParty(copy.Key.Party, out _) != true;
            if (abandoned || tick.Value - copy.EmptySinceTick >= (long)copy.ResetSeconds * _options.TickRate)
            {
                _closingCopies.Add(id);
            }
        }

        foreach (var id in _closingCopies)
        {
            CloseCopy(id);
        }

        _closingCopies.Clear();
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

    internal void CloseCopy(ZoneId id)
    {
        if (!_copies.Remove(id, out var copy))
        {
            return;
        }

        _ = _copyZones.Remove(copy.Key);
        _zones.Close(id);
        _logger.LogInformation("Closed copy {ZoneId} of map {MapId}; {Count} open.", id, copy.Key.Map, _copies.Count);
    }

    /// <summary>Tells one player something, in the chat, in the game's language when the key is translated.</summary>
    internal void Notify(SessionId session, ContentSnapshot content, string key, string fallback)
    {
        if (!_sessions.TryGetFrames(session, out var frames))
        {
            return;
        }

        var text = content.Localization.TryGet(new LocalizationKey(key), out var localized) ? localized : fallback;
        var payload = new ArrayBufferWriter<byte>(128);
        if (!MessageRegistry.TryWrite(MessageIds.ChatMessage, new ChatMessage(0, ChatChannel.System, text, 0), payload))
        {
            return;
        }

        var send = frames.SendAsync(MessageIds.ChatMessage, MessageChannel.Control, payload.WrittenMemory);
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
