using CryBits.Core.Math;

namespace CryBits.Presentation.Views;

/// <summary>
/// The presentation view of an entity placement.
/// </summary>
/// <remarks>
/// <para>
/// The tile and the sub-tile world position travel together, exactly as the authoritative snapshot
/// carries them, so the client never derives one from the other with a rounding rule of its own.
/// </para>
/// <para>
/// The view is immutable and integer-only. Remote entities interpolate between two samples in
/// <see cref="CryBits.Presentation.Interpolation.PositionInterpolator"/>; the local player is drawn
/// from its predicted state instead.
/// </para>
/// </remarks>
/// <param name="Tile">The tile the entity occupies.</param>
/// <param name="World">The sub-tile world position of the entity.</param>
/// <param name="Facing">The direction the entity faces, or <see cref="Direction.None"/> when unknown.</param>
public readonly record struct PositionView(TilePosition Tile, WorldPosition World, Direction Facing)
{
    /// <summary>The placeholder placement used before a position is replicated.</summary>
    public static readonly PositionView Zero = new(TilePosition.Zero, WorldPosition.Zero, Direction.None);
}
