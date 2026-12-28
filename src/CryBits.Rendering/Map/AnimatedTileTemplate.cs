using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Map;

/// <summary>
/// The static parts of one animated map tile; its source rectangle is resolved each frame from the
/// asset's animation frames and the shared clock.
/// </summary>
/// <param name="Asset">The animated asset.</param>
/// <param name="Destination">The destination rectangle in draw-list space.</param>
/// <param name="Layer">The render layer.</param>
/// <param name="YSort">The Y sort value within the layer.</param>
/// <param name="Flip">The mirroring applied to the tile.</param>
public readonly record struct AnimatedTileTemplate(
    AssetId Asset,
    RectF Destination,
    int Layer,
    int YSort,
    SpriteFlip Flip
);
