using CryBits.Contracts.Modules;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Ai;

/// <summary>
/// The point a server-driven entity is walking toward in a straight line.
/// </summary>
/// <remarks>Server only: clients see the resulting position and heading.</remarks>
/// <param name="Waypoint">The point to walk to.</param>
/// <param name="Active">Whether there is anywhere to walk to.</param>
[Component("rpg.path_follow")]
public readonly record struct PathFollow(WorldPosition Waypoint, bool Active) : IPlaceBound<PathFollow>
{
    /// <inheritdoc />
    public static PathFollow AtNewPlace(PathFollow value) => Empty;

    /// <summary>Gets the value of an entity with nowhere to go.</summary>
    public static PathFollow Empty => default;
}
