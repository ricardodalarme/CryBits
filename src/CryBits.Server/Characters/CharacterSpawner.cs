using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.Models;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Server.Characters;

/// <summary>
/// Materializes one authenticated character into a zone world.
/// </summary>
/// <remarks>
/// The spawn producer is the one place that turns a validated <see cref="CharacterSpawnRequest"/> into a
/// simulated entity. It assigns every component the character snapshot extraction and replication require,
/// reconciles the zone spatial index, restores the durable party membership, and returns the zone-local
/// handle to the session actor.
/// </remarks>
public interface ICharacterSpawner
{
    /// <summary>Spawns one validated character in a zone.</summary>
    /// <param name="zone">The zone that owns the world.</param>
    /// <param name="content">The live content snapshot the zone is simulated against.</param>
    /// <param name="spawn">The validated spawn request.</param>
    /// <returns>The zone-local handle, or a missing-state failure when the character cannot be materialized.</returns>
    Result<EntityHandle> Spawn(ZoneState zone, ContentSnapshot content, CharacterSpawnRequest spawn);
}

/// <summary>
/// The production character spawn producer over the simulation world and the world-scoped party registry.
/// </summary>
/// <remarks>
/// <para>
/// The durable placement is used when it belongs to the zone the session entered. When the character's
/// saved zone differs from the entry zone, or its map is not part of the live content for that zone, the
/// character enters at its class start map and tile instead. The class definition must exist in the live
/// content: a missing class is an explicit failure, never a defaulted component.
/// </para>
/// <para>
/// Every required player component is added before the entity becomes visible to any query, and the spatial
/// index is reconciled as collidable because players block their tile. A failure while building the entity
/// destroys it again, so a refused spawn never leaves a half-built player in the world.
/// </para>
/// <para>
/// Durable party membership is restored into the shared world-scoped registry when the registry does not
/// already know the character. The durable party identity is projected deterministically onto the
/// simulation's 64-bit party identity and every member character identity onto its durable entity key, so
/// the same roster always produces the same in-memory aggregate across restarts.
/// </para>
/// </remarks>
public sealed class CharacterSpawner : ICharacterSpawner
{
    private readonly PartyRegistry? _parties;
    private readonly ILogger<CharacterSpawner> _logger;

    /// <summary>Creates the spawn producer.</summary>
    /// <param name="parties">The world-scoped party registry, or <see langword="null"/> when the host has no parties.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    public CharacterSpawner(
        PartyRegistry? parties = null,
        ILogger<CharacterSpawner>? logger = null)
    {
        _parties = parties;
        _logger = logger ?? NullLogger<CharacterSpawner>.Instance;
    }

    /// <inheritdoc />
    public Result<EntityHandle> Spawn(
        ZoneState zone,
        ContentSnapshot content,
        CharacterSpawnRequest spawn)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(spawn);

        if (!content.Definitions.Classes.TryGet(spawn.State.ClassId, out ClassDefinition? classDefinition))
        {
            return Result<EntityHandle>.Fail(
                CharacterErrors.ContentNotReadyError(
                    "The character class is not part of the live content revision."));
        }

        if (!TryResolvePosition(zone, content, spawn, classDefinition, out Position position, out Error error))
        {
            return Result<EntityHandle>.Fail(error);
        }

        PlayerSpawnComponents components = spawn.Components;
        Movement movement = position.Equals(components.Position)
            ? components.Movement
            : new Movement(
                position.World,
                position.Tile,
                position.Facing,
                components.Movement.Mode,
                components.Movement.SpeedUnitsPerTick,
                Moving: false);
        var appearance = new Appearance(classDefinition.Sprite, Palette: 0, Gender: 0, Hair: 0, Body: 0);

        EntityHandle handle = EntityHandle.None;
        var indexed = false;

        try
        {
            handle = zone.World.Create(spawn.Key);
            var complete =
                zone.World.Add(handle, position)
                & zone.World.Add(handle, movement)
                & zone.World.Add(handle, components.Profile)
                & zone.World.Add(handle, components.Vitals)
                & zone.World.Add(handle, appearance)
                & zone.World.Add(handle, components.Progression)
                & zone.World.Add(handle, components.Inventory)
                & zone.World.Add(handle, components.Equipment)
                & zone.World.Add(handle, components.Hotbar);

            if (!complete)
            {
                zone.World.Destroy(handle);
                return Result<EntityHandle>.Fail(
                    CharacterErrors.MissingStateError("player components"));
            }

            zone.Spatial.Add(handle, position, collidable: true);
            indexed = true;
            RestoreParty(spawn);
            return Result<EntityHandle>.Ok(handle);
        }
        catch (Exception exception) when (exception is KeyNotFoundException or ArgumentException or InvalidOperationException)
        {
            if (indexed)
            {
                zone.Spatial.Remove(handle);
            }

            if (!handle.IsNone)
            {
                _ = zone.World.Destroy(handle);
            }

            _logger.LogWarning(
                exception,
                "The character {CharacterId} could not be spawned in zone {ZoneId}.",
                spawn.CharacterId,
                zone.Id);
            return Result<EntityHandle>.Fail(
                CharacterErrors.MissingStateError("player world registration"));
        }
    }

    private static bool TryResolvePosition(
        ZoneState zone,
        ContentSnapshot content,
        CharacterSpawnRequest spawn,
        ClassDefinition classDefinition,
        out Position position,
        out Error error)
    {
        position = spawn.Components.Position;
        error = default;

        if (spawn.State.Zone == zone.Id
            && MapBelongs(content, zone.Id, position.Map, allowMissingCatalog: true))
        {
            return true;
        }

        if (classDefinition.StartMap.IsEmpty
            || !MapBelongs(content, zone.Id, classDefinition.StartMap, allowMissingCatalog: true))
        {
            error = CharacterErrors.ContentNotReadyError(
                "The class start map is not part of the zone's live content revision.");
            return false;
        }

        position = new Position(
            classDefinition.StartMap,
            classDefinition.StartPosition,
            classDefinition.StartPosition.ToWorldCenter(),
            classDefinition.StartDirection);
        return true;
    }

    private static bool MapBelongs(
        ContentSnapshot content,
        ZoneId zone,
        MapId map,
        bool allowMissingCatalog)
    {
        if (map.IsEmpty)
        {
            return false;
        }

        if (content.Maps.Count == 0)
        {
            return allowMissingCatalog;
        }

        return content.Maps.TryGet(map, out var contentMap) && contentMap.Definition.Zone == zone;
    }

    private void RestoreParty(CharacterSpawnRequest spawn)
    {
        if (_parties is null)
        {
            return;
        }

        PartyRecord? party = spawn.Party;
        if (party is not null)
        {
            var partyId = new PartyId(ProjectPartyId(party.Id));
            var leader = new EntityKey(party.LeaderCharacterId);
            Span<EntityKey> members = stackalloc EntityKey[PartyRegistry.MaxMembers];
            var count = 0;

            foreach (var memberId in party.MemberCharacterIds)
            {
                if (count < members.Length)
                {
                    members[count++] = new EntityKey(memberId);
                }
            }

            if (!_parties.TryGetPartyId(spawn.Key, out _))
            {
                var restored = _parties.Restore(partyId, leader, members[..count]);
                if (!restored && !_parties.TryGetPartyId(spawn.Key, out _))
                {
                    _logger.LogWarning(
                        "The party {PartyId} of character {CharacterId} could not be restored into the world party registry.",
                        party.Id,
                        spawn.CharacterId);
                }
            }
        }

        _ = _parties.SetOnline(spawn.Key);
    }

    /// <summary>Projects a durable party GUID onto the simulation's deterministic 64-bit identity.</summary>
    /// <param name="partyId">The durable party identity.</param>
    /// <returns>A non-zero projection that is stable across processes.</returns>
    private static ulong ProjectPartyId(Guid partyId)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;

        Span<byte> bytes = stackalloc byte[16];
        _ = partyId.TryWriteBytes(bytes);

        var hash = offsetBasis;
        for (var index = 0; index < bytes.Length; index++)
        {
            hash = (hash ^ bytes[index]) * prime;
        }

        return hash == 0 ? 1UL : hash;
    }
}
