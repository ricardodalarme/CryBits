using CryBits.Content.Catalogs;
using CryBits.Contracts.Components;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Networking.Abstractions;
using CryBits.Server.Replication.Interest;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Replication;

/// <summary>Builds zones, entities, and observers for interest tests.</summary>
internal static class InterestTestKit
{
    /// <summary>The first zone identity.</summary>
    internal static readonly Guid ZoneAId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    /// <summary>The second zone identity.</summary>
    internal static readonly Guid ZoneBId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    /// <summary>The default map identity.</summary>
    internal static readonly MapId Map = new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));

    /// <summary>A second map of the same zone.</summary>
    internal static readonly MapId OtherMap = new(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"));

    /// <summary>The content revision used by revision-change tests.</summary>
    internal static readonly ContentRevision Revision = new(Guid.Parse("33333333-3333-3333-3333-333333333333"));

    /// <summary>A second content revision.</summary>
    internal static readonly ContentRevision NextRevision = new(Guid.Parse("44444444-4444-4444-4444-444444444444"));

    /// <summary>Creates a zone with the authoritative Position component registered.</summary>
    internal static ZoneState NewZone(Guid zoneId, ContentRevision? revision = null)
    {
        var content = revision is { } value ? ContentSnapshot.Empty.WithRevision(value) : ContentSnapshot.Empty;
        var zone = new ZoneState(new ZoneId(zoneId), content);
        zone.World.Components.Register<Position>(ComponentId.Position);
        zone.World.Components.Register<Appearance>(
            Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Appearance>()
        );
        return zone;
    }

    /// <summary>Advances the zone's pinned content revision.</summary>
    internal static void AdvanceContent(ZoneState zone, ContentRevision revision)
    {
        zone.BeginTick(new Tick(zone.Tick.Value + 1), ContentSnapshot.Empty.WithRevision(revision));
        zone.AbortTick();
    }

    /// <summary>Builds an authoritative placement on a tile.</summary>
    internal static Position Place(int x, int y, MapId? map = null)
    {
        var tile = new TilePosition(x, y);
        return new Position(map ?? Map, WorldPosition.FromTile(tile), Direction.None);
    }

    /// <summary>Creates an entity in the world without indexing it in the spatial index.</summary>
    internal static EntityHandle Create(ZoneState zone, int x, int y, MapId? map = null)
    {
        var handle = zone.World.Create(EntityKey.New());
        _ = zone.World.Add(handle, Place(x, y, map));
        _ = zone.World.Add(handle, default(Appearance));
        return handle;
    }

    /// <summary>Indexes a positioned entity in the zone's spatial index.</summary>
    internal static void Index(ZoneState zone, EntityHandle handle) =>
        zone.Spatial.Add(handle, zone.World.Components.Get<Position>().Read(handle), collidable: false);

    /// <summary>Creates an entity and indexes it in the zone's spatial index.</summary>
    internal static EntityHandle Spawn(ZoneState zone, int x, int y, MapId? map = null)
    {
        var handle = Create(zone, x, y, map);
        Index(zone, handle);
        return handle;
    }

    /// <summary>Removes an entity from the spatial index and destroys it.</summary>
    internal static void Despawn(ZoneState zone, EntityHandle handle)
    {
        zone.Spatial.Remove(handle);
        _ = zone.World.Destroy(handle);
    }

    /// <summary>Moves an entity through the world and the spatial index.</summary>
    internal static void Move(ZoneState zone, EntityHandle handle, int x, int y)
    {
        var positions = zone.World.Components.Get<Position>();
        var oldPosition = positions.Read(handle);
        var newPosition = Place(x, y, oldPosition.Map);

        zone.Spatial.Move(handle, oldPosition, newPosition, collidable: false);
        using var writer = zone.World.Write<Position>(handle);
        writer.Value = newPosition;
    }

    /// <summary>Returns the durable key of an entity.</summary>
    internal static EntityKey KeyOf(ZoneState zone, EntityHandle handle) => zone.World.Entities.Key(handle);

    /// <summary>Creates a session identity.</summary>
    internal static SessionId NewSession(string value = "00000000-0000-0000-0000-000000000001") =>
        new(Guid.Parse(value));

    /// <summary>Registers an observer at a tile.</summary>
    internal static ObserverInterest Observe(
        InterestManager manager,
        ZoneState zone,
        SessionId session,
        int x,
        int y,
        EntityHandle localPlayer,
        int aliasCapacity = InterestManager.DefaultAliasCapacity
    ) => manager.RegisterObserver(session, zone.Id, localPlayer, Place(x, y), aliasCapacity);

    /// <summary>Returns the handles reported by a query.</summary>
    internal static EntityHandle[] Query(InterestManager manager, SessionId session)
    {
        var results = new List<EntityHandle>();
        _ = manager.Query(session, results);
        return [.. results];
    }
}
