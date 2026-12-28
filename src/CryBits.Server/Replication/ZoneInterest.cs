using CryBits.Content.Catalogs;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Replication;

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
/// The engine is a pure query layer over the zone's <see cref="ZoneSpatialIndex"/>. It never mutates
/// the world, the index, or the content catalog, and it does not assign aliases; that is
/// <see cref="ObserverInterest"/>'s job. It does own the zone's effective
/// <see cref="InterestPolicy"/>, so two zones can declare different radii.
/// </para>
/// <para>
/// When the engine is created from a <see cref="ZoneState"/> it reads the content revision from the
/// zone's pinned snapshot, which is the only authority for what the zone is simulating. A zone
/// created from loose parts has a fixed revision.
/// </para>
/// <para>
/// The engine is not thread-safe. It is read from the tick thread that owns the zone.
/// </para>
/// </remarks>
public sealed class ZoneInterest
{
    private readonly ZoneState? _zoneState;
    private readonly Dictionary<EntityKey, EntityHandle> _keyIndex = [];
    private bool _keyIndexBuilt;

    /// <summary>Creates the interest engine of one zone from loose parts.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="world">The world the zone owns; used to read durable keys and positions.</param>
    /// <param name="spatial">The spatial index of the same zone.</param>
    /// <param name="policy">The zone's interest policy; <see cref="InterestPolicy.Default"/> when omitted.</param>
    /// <exception cref="ArgumentException"><paramref name="zone"/> is empty.</exception>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <remarks>
    /// A zone created this way has no pinned content snapshot, so its content revision is the empty
    /// revision and never changes. Use <see cref="ZoneInterest(ZoneState, InterestPolicy?)"/> when the
    /// revision trigger is required.
    /// </remarks>
    public ZoneInterest(ZoneId zone, World world, ZoneSpatialIndex spatial, InterestPolicy? policy = null)
    {
        if (zone.IsEmpty)
        {
            throw new ArgumentException("A zone identity must not be empty.", nameof(zone));
        }

        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(spatial);

        Zone = zone;
        World = world;
        Spatial = spatial;
        ContentRevision = ContentRevision.Empty;
        Policy = policy ?? InterestPolicy.Default;
    }

    /// <summary>Creates the interest engine of a zone state.</summary>
    /// <param name="zone">The zone to observe.</param>
    /// <param name="policy">The zone's interest policy; <see cref="InterestPolicy.Default"/> when omitted.</param>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    public ZoneInterest(ZoneState zone, InterestPolicy? policy = null)
        : this((zone ?? throw new ArgumentNullException(nameof(zone))).Id, zone.World, zone.Spatial, policy)
    {
        _zoneState = zone;
    }

    /// <summary>The identity of the zone this engine queries.</summary>
    public ZoneId Zone { get; }

    /// <summary>The world the zone engine reads.</summary>
    internal World World { get; }

    /// <summary>The spatial index the zone engine reads.</summary>
    internal ZoneSpatialIndex Spatial { get; }

    /// <summary>The policy applied to observers of this zone.</summary>
    public InterestPolicy Policy { get; private set; }

    /// <summary>The content revision the zone is currently simulating.</summary>
    /// <remarks>
    /// The value is read from the zone's pinned snapshot at query time, so a revision activation is
    /// observed without the caller pushing it. A zone created without a <see cref="ZoneState"/> has a
    /// fixed empty revision.
    /// </remarks>
    public ContentRevision ContentRevision => _zoneState?.Content.Revision ?? field;

    /// <summary>The pinned content of the zone, or <see langword="null"/> for a zone created from loose parts.</summary>
    internal ContentSnapshot? PinnedContent => _zoneState?.Content;

    /// <summary>Replaces the zone's policy.</summary>
    /// <param name="policy">The new policy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="policy"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The zone owns the policy; observers that already exist are updated by
    /// <see cref="InterestManager.SetZonePolicy"/>. Registering an observer afterwards uses this
    /// policy, so two zones can run different radii in the same manager.
    /// </remarks>
    public void SetPolicy(InterestPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        Policy = policy;
    }

    /// <summary>Starts a query so the key index of the tick is rebuilt on first use.</summary>
    /// <remarks>
    /// The index is lazy: a query without party members never walks the world. The manager calls this
    /// once per observer query, which also makes a stale index impossible.
    /// </remarks>
    public void BeginQuery() => _keyIndexBuilt = false;

    /// <summary>Computes the base chunk square around an observer position.</summary>
    /// <param name="position">The observer's authoritative placement.</param>
    /// <param name="radiusChunks">The Chebyshev radius, in chunks.</param>
    /// <param name="destination">The buffer that receives the chunks, ascending on Y then X.</param>
    /// <returns>The number of chunks written.</returns>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is too small.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="radiusChunks"/> is negative.</exception>
    /// <exception cref="OverflowException">The square does not fit in <see cref="int"/>.</exception>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public int ComputeVisibleChunks(in Position position, int radiusChunks, Span<ChunkCoord> destination) =>
        InterestChunks.Fill(ChunkCoord.FromTile(position.Tile), radiusChunks, destination);

    /// <summary>Computes the party extension ring around an observer position.</summary>
    /// <param name="position">The observer's authoritative placement.</param>
    /// <param name="radiusChunks">The base Chebyshev radius, in chunks.</param>
    /// <param name="extensionChunks">The extra chunks beyond the base radius.</param>
    /// <param name="destination">The buffer that receives the ring, ascending on Y then X.</param>
    /// <returns>The number of chunks written; zero when the extension is zero.</returns>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is too small.</exception>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public int ComputePartyChunks(
        in Position position,
        int radiusChunks,
        int extensionChunks,
        Span<ChunkCoord> destination
    ) =>
        InterestChunks.FillRing(
            ChunkCoord.FromTile(position.Tile),
            radiusChunks,
            checked(radiusChunks + extensionChunks),
            destination
        );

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
    /// An entity whose handle is no longer alive is skipped: a dead handle in the spatial index is an
    /// invariant failure reported by <see cref="ZoneSpatialIndex.Validate"/>, and replication must not
    /// encode it.
    /// </remarks>
    public int QueryChunks(MapId map, ReadOnlySpan<ChunkCoord> chunks, ICollection<EntityHandle> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        results.Clear();

        for (var i = 0; i < chunks.Length; i++)
        {
            var handles = Spatial.QueryChunk(map, chunks[i]);
            for (var j = 0; j < handles.Length; j++)
            {
                if (World.Entities.IsAlive(handles[j]))
                {
                    results.Add(handles[j]);
                }
            }
        }

        SortAscending(results);
        return results.Count;
    }
#pragma warning restore CA1822
#pragma warning restore CA1822

    private static void SortAscending(ICollection<EntityHandle> results)
    {
        if (results is List<EntityHandle> list)
        {
            list.Sort();
            return;
        }

        var sorted = results.Order().ToArray();
        results.Clear();
        foreach (var handle in sorted)
        {
            results.Add(handle);
        }
    }

    /// <summary>Resolves a durable entity key to the handle of this zone.</summary>
    /// <param name="key">The durable key.</param>
    /// <param name="handle">The live handle when the key belongs to this zone.</param>
    /// <returns><see langword="true"/> when the key is present in this zone.</returns>
    /// <remarks>
    /// Resolution is zone-scoped: a key that belongs to another zone, or to no zone, resolves to
    /// nothing. The key index is built lazily on the first resolution of a query and walks the live
    /// entities in ascending slot order, so duplicate keys keep the first slot deterministically.
    /// </remarks>
    public bool TryResolveHandle(EntityKey key, out EntityHandle handle)
    {
        if (!_keyIndexBuilt)
        {
            BuildKeyIndex();
        }

        return _keyIndex.TryGetValue(key, out handle);
    }

    /// <summary>Gets the chunk currently holding an entity.</summary>
    /// <param name="handle">The entity handle.</param>
    /// <param name="chunk">The containing chunk when the entity is placed.</param>
    /// <returns><see langword="true"/> when the entity is alive and owns a position.</returns>
    public bool TryGetChunk(EntityHandle handle, out ChunkCoord chunk)
    {
        if (TryGetPosition(handle, out var position))
        {
            chunk = ChunkCoord.FromTile(position.Tile);
            return true;
        }

        chunk = default;
        return false;
    }

    /// <summary>Gets the authoritative placement of an entity.</summary>
    /// <param name="handle">The entity handle.</param>
    /// <param name="position">The placement when the entity is alive and owns a position.</param>
    /// <returns><see langword="true"/> when the entity is alive and owns a position.</returns>
    public bool TryGetPosition(EntityHandle handle, out Position position)
    {
        if (
            World.Entities.IsAlive(handle)
            && World.Components.TryGet<Position>(out var positions)
            && positions.Has(handle)
        )
        {
            position = positions.Read(handle);
            return true;
        }

        position = default;
        return false;
    }

    /// <summary>Gets the durable key of an entity.</summary>
    /// <param name="handle">The entity handle.</param>
    /// <param name="key">The durable key when the entity is alive.</param>
    /// <returns><see langword="true"/> when the entity is alive.</returns>
    public bool TryGetKey(EntityHandle handle, out EntityKey key)
    {
        if (World.Entities.IsAlive(handle))
        {
            key = World.Entities.Key(handle);
            return true;
        }

        key = EntityKey.Empty;
        return false;
    }

    /// <summary>Builds the reusable key index of the current query.</summary>
    private void BuildKeyIndex()
    {
        _keyIndex.Clear();
        foreach (var handle in World.Entities.Alive())
        {
            _ = _keyIndex.TryAdd(World.Entities.Key(handle), handle);
        }

        _keyIndexBuilt = true;
    }
}
