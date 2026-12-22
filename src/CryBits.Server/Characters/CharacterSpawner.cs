using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Characters;

/// <summary>
/// Materializes one authenticated character into a zone world.
/// </summary>
/// <remarks>
/// The spawn producer is the one place that turns a validated <see cref="CharacterSpawnRequest"/> into a
/// simulated entity. It is called only by the authoritative tick, assigns every component the character
/// snapshot extraction and replication require, reconciles the zone spatial index, restores the durable
/// party membership, and returns the zone-local handle to the session actor.
/// </remarks>
public interface ICharacterSpawner
{
    /// <summary>Spawns one validated character in a zone.</summary>
    /// <param name="zone">The zone that owns the world.</param>
    /// <param name="content">The pinned content snapshot the zone is simulated against.</param>
    /// <param name="spawn">The validated spawn request.</param>
    /// <param name="tick">The authoritative tick the spawn happens on.</param>
    /// <returns>The zone-local handle, or a stable failure when the character cannot be materialized.</returns>
    Result<EntityHandle> Spawn(ZoneState zone, ContentSnapshot content, CharacterSpawnRequest spawn, Tick tick = default);
}

/// <summary>
/// The production character spawn producer over the simulation world and the world-scoped party registry.
/// </summary>
/// <remarks>
/// <para>
/// The durable placement is used when it belongs to the zone the session entered and its map is part of
/// the pinned content. When the character's saved zone differs from the entry zone, or its map is not part
/// of the live content for that zone, the character enters at its class start map and tile instead. The
/// class definition and map must exist in the pinned content: a missing class or map is an explicit
/// failure, never a defaulted component.
/// </para>
/// <para>
/// Spawn reads both authored collision and the zone's dynamic tile occupancy before creating the entity.
/// The preferred tile is used when free; otherwise the fixed cardinal neighbours are tried in order, so
/// two characters with the same class start never stack on one tile. When no tile is free the spawn fails
/// with <see cref="CharacterErrors.NoSpawnTile"/> and leaves no entity behind.
/// </para>
/// <para>
/// Every required player component is added before the entity becomes visible to any query, and the
/// spatial index is reconciled as collidable because players block their tile. Any failure after the
/// entity exists destroys it again and removes its spatial entry, so a refused spawn never leaves a
/// half-built player in the world.
/// </para>
/// <para>
/// Durable party membership is restored into the shared world-scoped registry when the registry does not
/// already know the character. The durable party identity is projected deterministically onto the lower
/// 63 bits of a 64-bit FNV-1a hash so the simulation's monotonically allocated party ids remain far from
/// <c>ulong.MaxValue</c>, and every member character identity is projected onto its durable entity key.
/// A party that cannot be restored fails the spawn: entering without the authoritative roster would
/// silently drop party membership. Non-entering members start offline; only the entering character is
/// marked online.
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
        CharacterSpawnRequest spawn,
        Tick tick = default)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(spawn);

        if (!content.Definitions.Classes.TryGet(spawn.State.ClassId, out ClassDefinition? classDefinition))
        {
            return Result<EntityHandle>.Fail(
                CharacterErrors.ContentNotReadyError(
                    "The character class is not part of the pinned content revision."));
        }

        if (ContainsKey(zone, spawn.Key))
        {
            return Result<EntityHandle>.Fail(
                CharacterErrors.AlreadyOnlineError("The character entity key is already live in the zone."));
        }

        if (!TryResolvePosition(zone, content, spawn, classDefinition, out Position position, out Error positionError))
        {
            return Result<EntityHandle>.Fail(positionError);
        }

        var collision = new MapCatalogCollision(
            content.Maps,
            (map, tile, ignore) =>
                zone.Spatial.FindBlockingEntity(map, tile) is { } occupant && occupant != ignore);

        if (!TryFindFreeTile(collision, position.Map, position.Tile, out TilePosition tile))
        {
            return Result<EntityHandle>.Fail(
                CharacterErrors.NoSpawnTileError(
                    $"No free spawn tile is available for map {position.Map} near {position.Tile}."));
        }

        if (tile != position.Tile)
        {
            position = position with { Tile = tile, World = tile.ToWorldCenter() };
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
                Rollback(zone, handle, indexed: false);
                return Result<EntityHandle>.Fail(
                    CharacterErrors.MissingStateError("player components"));
            }

            zone.Spatial.Add(handle, position, collidable: true);
            indexed = true;

            Result party = RestoreParty(spawn, tick);
            if (party.IsFailure)
            {
                Rollback(zone, handle, indexed);
                return Result<EntityHandle>.Fail(party.Error);
            }

            return Result<EntityHandle>.Ok(handle);
        }
        catch (Exception exception) when (exception is KeyNotFoundException or ArgumentException or InvalidOperationException)
        {
            Rollback(zone, handle, indexed);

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
            && MapBelongs(content, zone.Id, position.Map))
        {
            return true;
        }

        if (!MapBelongs(content, zone.Id, classDefinition.StartMap))
        {
            error = CharacterErrors.ContentNotReadyError(
                "The class start map is not part of the zone's pinned content revision.");
            return false;
        }

        position = new Position(
            classDefinition.StartMap,
            classDefinition.StartPosition,
            classDefinition.StartPosition.ToWorldCenter(),
            classDefinition.StartDirection);
        return true;
    }

    private static bool MapBelongs(ContentSnapshot content, ZoneId zone, MapId map) =>
        !map.IsEmpty
        && content.Maps.TryGet(map, out var contentMap)
        && contentMap.Definition.Zone == zone;

    private static bool TryFindFreeTile(
        MapCatalogCollision collision,
        MapId map,
        TilePosition preferred,
        out TilePosition tile)
    {
        if (!collision.IsBlocked(map, preferred, EntityHandle.None))
        {
            tile = preferred;
            return true;
        }

        for (var index = 0; index < 4; index++)
        {
            var delta = CardinalAt(index).Delta();
            var x = (long)preferred.X + delta.X;
            var y = (long)preferred.Y + delta.Y;

            if (x is < int.MinValue or > int.MaxValue || y is < int.MinValue or > int.MaxValue)
            {
                continue;
            }

            var candidate = new TilePosition((int)x, (int)y);
            if (!collision.IsBlocked(map, candidate, EntityHandle.None))
            {
                tile = candidate;
                return true;
            }
        }

        tile = preferred;
        return false;
    }

    private static Direction CardinalAt(int index) => index switch
    {
        0 => Direction.Up,
        1 => Direction.Right,
        2 => Direction.Down,
        _ => Direction.Left,
    };

    private static bool ContainsKey(ZoneState zone, EntityKey key)
    {
        foreach (var existing in zone.World.Entities.Alive())
        {
            if (zone.World.Entities.Key(existing).Equals(key))
            {
                return true;
            }
        }

        return false;
    }

    private static void Rollback(ZoneState zone, EntityHandle handle, bool indexed)
    {
        if (indexed)
        {
            try
            {
                zone.Spatial.Remove(handle);
            }
            catch (InvalidOperationException)
            {
                // The index already dropped the handle; the extent is still checked for the entity below.
            }
        }

        if (!handle.IsNone)
        {
            _ = zone.World.Destroy(handle);
        }
    }

    private Result RestoreParty(CharacterSpawnRequest spawn, Tick tick)
    {
        PartyRecord? party = spawn.Party;
        if (party is null)
        {
            return Result.Ok();
        }

        if (_parties is null)
        {
            return Result.Fail(
                CharacterErrors.PartyRestoreFailedError(
                    "No world party registry is composed to restore the durable membership."));
        }

        var projected = new PartyId(ProjectPartyId(party.Id));
        if (_parties.TryGetPartyId(spawn.Key, out PartyId existing))
        {
            return existing.Equals(projected)
                ? Result.Ok()
                : Result.Fail(
                    CharacterErrors.PartyRestoreFailedError(
                        "The character already belongs to a different party in the world registry."));
        }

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

        if (!_parties.Restore(projected, leader, members[..count]))
        {
            return Result.Fail(
                CharacterErrors.PartyRestoreFailedError(
                    "The world party registry refused the restored roster."));
        }

        for (var index = 0; index < count; index++)
        {
            if (!members[index].Equals(spawn.Key))
            {
                _ = _parties.SetOffline(members[index], tick);
            }
        }

        _ = _parties.SetOnline(spawn.Key);
        return Result.Ok();
    }

    /// <summary>Projects a durable party GUID onto a safe, deterministic 63-bit simulation identity.</summary>
    /// <param name="partyId">The durable party identity.</param>
    /// <returns>A non-zero projection stable across processes and restarts.</returns>
    /// <remarks>
    /// The projection deliberately clears the top bit so the simulation registry's monotonic allocation
    /// counter cannot approach <see cref="ulong.MaxValue"/> because of a restored identity.
    /// </remarks>
    private static ulong ProjectPartyId(Guid partyId)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        const ulong safeMask = 0x7FFF_FFFF_FFFF_FFFFUL;

        Span<byte> bytes = stackalloc byte[16];
        _ = partyId.TryWriteBytes(bytes);

        var hash = offsetBasis;
        for (var index = 0; index < bytes.Length; index++)
        {
            hash = (hash ^ bytes[index]) * prime;
        }

        hash &= safeMask;
        return hash == 0 ? 1UL : hash;
    }
}
