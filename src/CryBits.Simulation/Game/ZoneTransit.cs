using CryBits.Content.Catalogs;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Game;

/// <summary>Where an entity asks to go.</summary>
/// <param name="Zone">The target zone.</param>
/// <param name="Map">The target map.</param>
public readonly record struct TravelRequest(ZoneId Zone, MapId Map);

/// <summary>What the game's rules say about moving between zones.</summary>
public interface IZoneTravel
{
    /// <summary>Reads the pending request of an entity.</summary>
    /// <param name="zone">The zone the entity is in.</param>
    /// <param name="handle">The entity.</param>
    /// <param name="request">The request.</param>
    /// <returns><see langword="false"/> when the entity asks to go nowhere.</returns>
    bool TryGetRequest(ZoneState zone, EntityHandle handle, out TravelRequest request);

    /// <summary>Decides where a request lands.</summary>
    /// <param name="source">The zone the entity is in.</param>
    /// <param name="handle">The entity.</param>
    /// <param name="content">The live content.</param>
    /// <param name="tick">The current tick.</param>
    /// <param name="destination">Where the entity arrives.</param>
    /// <param name="refusal">Why the request is not allowed.</param>
    /// <returns><see langword="false"/> when the request is not allowed.</returns>
    bool TryResolve(
        ZoneState source,
        EntityHandle handle,
        ContentSnapshot content,
        Tick tick,
        out Position destination,
        out string? refusal);

    /// <summary>Drops the pending request.</summary>
    /// <param name="source">The zone the entity is in.</param>
    /// <param name="handle">The entity.</param>
    void Clear(ZoneState source, EntityHandle handle);

    /// <summary>Resets what named entities or places of the zone that was left.</summary>
    /// <param name="target">The zone the entity arrives in.</param>
    /// <param name="handle">The entity in that zone.</param>
    /// <param name="content">The live content.</param>
    /// <param name="tick">The current tick.</param>
    void Arrive(ZoneState target, EntityHandle handle, ContentSnapshot content, Tick tick);
}

/// <summary>What became of one request to travel.</summary>
public enum TravelStatus
{
    /// <summary>The entity is in the target zone.</summary>
    Moved,

    /// <summary>The target is not running; the request stays pending.</summary>
    Waiting,

    /// <summary>The request is not allowed and was dropped.</summary>
    Refused,

    /// <summary>No copy of the map could be opened; the request was dropped.</summary>
    Full,

    /// <summary>The entity could not be carried over and stays where it was.</summary>
    Failed,
}

/// <summary>The outcome of <see cref="ZoneTransit.Travel"/>.</summary>
/// <param name="Status">What happened.</param>
/// <param name="Request">What was asked.</param>
/// <param name="Target">The zone the entity is now in, when it moved.</param>
/// <param name="Handle">The entity in that zone, when it moved.</param>
/// <param name="Destination">Where it arrived, when it moved.</param>
/// <param name="Reason">Why it was refused.</param>
/// <param name="Exception">Why it could not be carried over.</param>
/// <param name="OpenedCopy">Whether a map copy was opened for it.</param>
public readonly record struct TravelResult(
    TravelStatus Status,
    TravelRequest Request,
    ZoneState? Target = null,
    EntityHandle Handle = default,
    Position Destination = default,
    string? Reason = null,
    Exception? Exception = null,
    bool OpenedCopy = false);

/// <summary>Carries entities between zones: all of the entity arrives, or it stays where it was.</summary>
/// <param name="rules">The game's travel rules.</param>
/// <param name="copies">The open map copies.</param>
/// <param name="zones">Finds a running zone.</param>
public sealed class ZoneTransit(IZoneTravel rules, MapCopyDirectory copies, Func<ZoneId, ZoneState?> zones)
{
    /// <summary>Serves the pending request of one entity.</summary>
    /// <param name="source">The zone the entity is in.</param>
    /// <param name="handle">The entity.</param>
    /// <param name="key">The durable identity of the entity.</param>
    /// <param name="content">The live content.</param>
    /// <param name="tick">The current tick.</param>
    /// <returns>What happened.</returns>
    /// <exception cref="InvalidOperationException">The entity has no pending request.</exception>
    public TravelResult Travel(
        ZoneState source,
        EntityHandle handle,
        EntityKey key,
        ContentSnapshot content,
        Tick tick)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(content);
        if (!rules.TryGetRequest(source, handle, out var request))
        {
            throw new InvalidOperationException($"The entity {key} asks to go nowhere.");
        }

        if (!content.Maps.TryGet(request.Map, out var map) || map.Definition.Zone != request.Zone)
        {
            return Refuse("the map does not belong to that zone");
        }

        if (!rules.TryResolve(source, handle, content, tick, out var destination, out var refusal))
        {
            return Refuse(refusal);
        }

        if (!FreeMovementKernel.Fits(
                new MapWalls(new MapCatalogCollision(content.Maps), request.Map),
                destination.World,
                CharacterBody.Box))
        {
            return Refuse("the destination is blocked");
        }

        var copied = !map.Definition.Copy.IsShared;
        var opened = false;
        var target = copied ? copies.FindOrOpen(content, map.Definition, key, out opened) : zones(request.Zone);
        if (target is null && copied)
        {
            rules.Clear(source, handle);
            return new TravelResult(TravelStatus.Full, request);
        }

        if (target is null || ReferenceEquals(target, source))
        {
            return new TravelResult(TravelStatus.Waiting, request);
        }

        // Cleared before the copy, so the arriving entity asks for nothing.
        rules.Clear(source, handle);
        var structuralStart = target.World.Changes.StructuralChanges.Length;
        var revisionStart = target.World.Revision;
        EntityHandle arrived;
        try
        {
            arrived = source.World.CopyTo(handle, target.World);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new TravelResult(TravelStatus.Failed, request, Exception: exception, OpenedCopy: opened);
        }

        var indexed = false;
        try
        {
            using (var write = target.World.Write<Position>(arrived))
            {
                write.Value = destination;
            }

            rules.Arrive(target, arrived, content, tick);
            target.Spatial.Add(arrived, destination, collidable: false);
            indexed = true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (indexed)
            {
                target.Spatial.Remove(arrived);
            }

            target.World.RollbackSpawn(arrived, structuralStart, revisionStart);
            return new TravelResult(TravelStatus.Failed, request, Exception: exception, OpenedCopy: opened);
        }

        source.Spatial.Remove(handle);
        _ = source.World.Destroy(handle);
        return new TravelResult(TravelStatus.Moved, request, target, arrived, destination, OpenedCopy: opened);

        TravelResult Refuse(string? reason)
        {
            rules.Clear(source, handle);
            return new TravelResult(TravelStatus.Refused, request, Reason: reason);
        }
    }
}
