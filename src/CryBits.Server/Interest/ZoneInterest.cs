using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Zones;
using SimulationWorld = CryBits.Simulation.Ecs.World;

namespace CryBits.Server.Interest;

/// <summary>
/// The chunk interest engine of exactly one zone.
/// </summary>
/// <remarks>
/// <para>
/// A zone owns one spatial index and one chunk coordinate space, so an area of interest is always
/// resolved inside a zone. There is no global chunk grid: two zones may hold entities on the same
/// chunk coordinate without ever observing each other.
/// </para>
/// <para>
/// The engine is a pure query layer over the zone's <see cref="ZoneSpatialIndex"/>. It never
/// mutates the world, the index, or the content catalog, and it does not assign aliases; that is
/// <see cref="ObserverInterest"/>'s job.
/// </para>
/// <para>
/// The engine is not thread-safe. It is read from the tick thread that owns the zone.
/// </para>
/// </remarks>
public sealed class ZoneInterest
{
    private readonly SimulationWorld _world;
    private readonly ZoneSpatialIndex _spatial;

    /// <summary>Creates the interest engine of one zone.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="world">The world the zone owns; used to read durable keys and positions.</param>
    /// <param name="spatial">The spatial index of the same zone.</param>
    /// <exception cref="ArgumentException"><paramref name="zone"/> is empty.</exception>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public ZoneInterest(ZoneId zone, SimulationWorld world, ZoneSpatialIndex spatial)
    {
        if (zone.IsEmpty)
        {
            throw new ArgumentException("A zone identity must not be empty.", nameof(zone));
        }

        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(spatial);

        Zone = zone;
        _world = world;
        _spatial = spatial;
    }

    /// <summary>Creates the interest engine of a zone state.</summary>
    /// <param name="zone">The zone to observe.</param>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    public ZoneInterest(ZoneState zone)
        : this(
            (zone ?? throw new ArgumentNullException(nameof(zone))).Id,
            zone.World,
            zone.Spatial)
    {
    }

    /// <summary>The identity of the zone this engine queries.</summary>
    public ZoneId Zone { get; }

    /// <summary>Computes the base chunk square around an observer position.</summary>
    /// <param name="position">The observer's authoritative placement.</param>
    /// <param name="radiusChunks">The Chebyshev radius, in chunks.</param>
    /// <param name="destination">The buffer that receives the chunks, ascending on Y then X.</param>
    /// <returns>The number of chunks written.</returns>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is too small.</exception>
    public int ComputeVisibleChunks(in Position position, int radiusChunks, Span<ChunkCoord> destination) =>
        InterestChunks.Fill(ChunkCoord.FromTile(position.Tile), radiusChunks, destination);

    /// <summary>Computes the party extension ring around an observer position.</summary>
    /// <param name="position">The observer's authoritative placement.</param>
    /// <param name="radiusChunks">The base Chebyshev radius, in chunks.</param>
    /// <param name="extensionChunks">The extra chunks beyond the base radius.</param>
    /// <param name="destination">The buffer that receives the ring, ascending on Y then X.</param>
    /// <returns>The number of chunks written.</returns>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is too small.</exception>
    public int ComputePartyChunks(
        in Position position,
        int radiusChunks,
        int extensionChunks,
        Span<ChunkCoord> destination) =>
        InterestChunks.FillRing(
            ChunkCoord.FromTile(position.Tile),
            radiusChunks,
            checked(radiusChunks + extensionChunks),
            destination);

    /// <summary>Collects the live entities of one map that fall in a set of chunks.</summary>
    /// <param name="map">The map to query; chunks of every other map are excluded.</param>
    /// <param name="chunks">The chunks to query, in any order.</param>
    /// <param name="results">
    /// The list that receives the handles. Its previous content is replaced. The result is ascending
    /// by entity index regardless of chunk order or insertion history.
    /// </param>
    /// <returns>The number of handles written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="results"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// An entity whose handle is no longer alive is skipped: a dead handle in the spatial index is
    /// an invariant failure reported by <see cref="ZoneSpatialIndex.Validate"/>, and replication must
    /// not encode it.
    /// </remarks>
    public int QueryChunks(MapId map, ReadOnlySpan<ChunkCoord> chunks, List<EntityHandle> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        results.Clear();

        for (var i = 0; i < chunks.Length; i++)
        {
            var handles = _spatial.QueryChunk(map, chunks[i]);
            for (var j = 0; j < handles.Length; j++)
            {
                if (_world.Entities.IsAlive(handles[j]))
                {
                    results.Add(handles[j]);
                }
            }
        }

        results.Sort();
        return results.Count;
    }

    /// <summary>Gets the chunk currently holding an entity.</summary>
    /// <param name="handle">The entity handle.</param>
    /// <param name="chunk">The containing chunk when the entity is placed.</param>
    /// <returns><see langword="true"/> when the entity is alive and owns a position.</returns>
    public bool TryGetChunk(EntityHandle handle, out ChunkCoord chunk)
    {
        if (_world.Components.TryGet<Position>(out var positions) && positions.Has(handle))
        {
            chunk = ChunkCoord.FromTile(positions.Read(handle).Tile);
            return true;
        }

        chunk = default;
        return false;
    }

    /// <summary>Gets the durable key of an entity.</summary>
    /// <param name="handle">The entity handle.</param>
    /// <param name="key">The durable key when the entity is alive.</param>
    /// <returns><see langword="true"/> when the entity is alive.</returns>
    public bool TryGetKey(EntityHandle handle, out EntityKey key)
    {
        if (_world.Entities.IsAlive(handle))
        {
            key = _world.Entities.Key(handle);
            return true;
        }

        key = EntityKey.Empty;
        return false;
    }
}
