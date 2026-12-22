using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// A request to warp the acting entity to a tile on another map.
/// </summary>
/// <remarks>
/// <para>
/// A warp is normally a server decision or a map edge transition. A client-issued warp is authorized
/// and bounded by the movement rules, and is rejected unless the entity is actually allowed to travel
/// to the destination.
/// </para>
/// <para>
/// Because the destination is a map and a tile the client names, the server never trusts the values: it
/// authorizes the warp against the entity's position, the map's links, and the session's ownership of the
/// actor, and answers with <c>EntityWarpedEvent</c> or a <c>CommandRejectedEvent</c> carrying
/// <see cref="CommandRejectionReason.Unauthorized"/>,
/// <see cref="CommandRejectionReason.OutOfRangeTarget"/>, or a state reason. Teleporting without that
/// authorization is a server decision, not this command.
/// </para>
/// </remarks>
public readonly record struct WarpCommand
{
    /// <summary>Creates a warp request.</summary>
    /// <param name="actor">The entity that warps.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="map">The destination map; must not be empty.</param>
    /// <param name="position">The destination tile.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is
    /// <see cref="EntityHandle.None"/>, or <paramref name="map"/> is empty.
    /// </exception>
    public WarpCommand(EntityHandle actor, uint sequence, MapId map, TilePosition position)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.NonEmpty(map, nameof(map));

        Actor = actor;
        Sequence = sequence;
        Map = map;
        Position = position;
    }

    /// <summary>Gets the entity that warps.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the destination map.</summary>
    public MapId Map { get; }

    /// <summary>Gets the destination tile.</summary>
    public TilePosition Position { get; }
}
