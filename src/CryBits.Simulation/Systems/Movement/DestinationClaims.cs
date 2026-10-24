using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Simulation.Systems.Movement;

/// <summary>
/// The per-zone table of destination tiles that are already claimed by an in-flight move.
/// </summary>
/// <remarks>
/// <para>
/// The movement kernel validates a destination when a step starts, but two movers can start towards
/// the same empty tile on the same tick. The claim table closes that window: the first accepted start
/// owns the destination until the step completes, is cancelled, or the owner stops moving towards it.
/// </para>
/// <para>
/// The table is owned by one <see cref="MovementSystem"/>, which itself belongs to exactly one zone's
/// graph. It holds two indexes over the same claims so releasing a claim by owner is constant time and
/// does not depend on dictionary iteration order. It is never shared across zones and never static.
/// </para>
/// </remarks>
internal sealed class DestinationClaims
{
    private readonly Dictionary<ClaimKey, EntityHandle> _byTile = [];
    private readonly Dictionary<EntityHandle, ClaimKey> _byOwner = [];

    /// <summary>Gets the number of live claims.</summary>
    internal int Count => _byTile.Count;

    /// <summary>Tries to claim a destination tile for an entity.</summary>
    /// <param name="map">The map of the destination.</param>
    /// <param name="tile">The destination tile.</param>
    /// <param name="owner">The entity that would arrive on the tile.</param>
    /// <returns>
    /// <see langword="true"/> when the tile is free or already owned by <paramref name="owner"/>;
    /// <see langword="false"/> when another entity holds the claim.
    /// </returns>
    /// <remarks>
    /// A successful claim replaces the owner's previous claim, if any. A failed claim leaves the table
    /// unchanged, so a rejected move never releases the claim of a step already in flight.
    /// </remarks>
    internal bool TryClaim(MapId map, TilePosition tile, EntityHandle owner)
    {
        var key = new ClaimKey(map, tile);

        if (_byTile.TryGetValue(key, out var existing) && existing != owner)
        {
            return false;
        }

        if (_byOwner.TryGetValue(owner, out var previous) && previous != key)
        {
            _byTile.Remove(previous);
        }

        _byTile[key] = owner;
        _byOwner[owner] = key;
        return true;
    }

    /// <summary>Determines whether another entity has claimed a destination tile.</summary>
    /// <param name="map">The map of the destination.</param>
    /// <param name="tile">The destination tile.</param>
    /// <param name="owner">The entity that would arrive on the tile.</param>
    /// <returns><see langword="true"/> when a different entity holds the claim.</returns>
    internal bool IsClaimedByOther(MapId map, TilePosition tile, EntityHandle owner) =>
        _byTile.TryGetValue(new ClaimKey(map, tile), out var existing) && existing != owner;

    /// <summary>Releases the claim of an entity, if it has one.</summary>
    /// <param name="owner">The entity whose claim must be released.</param>
    internal void Release(EntityHandle owner)
    {
        if (_byOwner.Remove(owner, out var key))
        {
            _byTile.Remove(key);
        }
    }

    /// <summary>Gets the destination an entity has claimed.</summary>
    /// <param name="owner">The entity whose claim is queried.</param>
    /// <param name="map">The claimed map, when a claim exists.</param>
    /// <param name="tile">The claimed tile, when a claim exists.</param>
    /// <returns><see langword="true"/> when the entity holds a claim.</returns>
    internal bool TryGetClaim(EntityHandle owner, out MapId map, out TilePosition tile)
    {
        if (_byOwner.TryGetValue(owner, out var key))
        {
            map = key.Map;
            tile = key.Tile;
            return true;
        }

        map = MapId.Empty;
        tile = default;
        return false;
    }

    /// <summary>Copies the owners of the live claims into a caller-owned scratch list.</summary>
    /// <param name="owners">The list that receives the owners. Its previous content is replaced.</param>
    /// <remarks>
    /// The iteration order of the internal dictionaries is not part of the contract; callers use the
    /// result to test each owner against authoritative state, so the outcome is order independent.
    /// </remarks>
    internal void CopyOwners(List<EntityHandle> owners)
    {
        owners.Clear();
        foreach (var pair in _byOwner)
        {
            owners.Add(pair.Key);
        }
    }

    /// <summary>Drops every claim.</summary>
    internal void Clear()
    {
        _byTile.Clear();
        _byOwner.Clear();
    }

    /// <summary>The identity of one claimed destination tile.</summary>
    private readonly record struct ClaimKey(MapId Map, TilePosition Tile);
}
