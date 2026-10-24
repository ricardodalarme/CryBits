using CryBits.Core.Ids;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Rendering.Assets;

/// <summary>
/// Supplies decoded asset bitmaps for the active content revision.
/// </summary>
/// <remarks>
/// The source is revision-scoped by its implementation: when the host activates a new content
/// revision it creates or re-points the source, and the renderer drops its uploads. Keeping the
/// revision out of this interface lets a bundle-backed source, a workspace-backed editor source, and
/// a test source share one contract.
/// </remarks>
public interface IAssetImageSource
{
    /// <summary>Gets the decoded image of one asset.</summary>
    /// <param name="id">The asset identity.</param>
    /// <param name="image">The decoded image, or <see langword="null"/> when the asset is absent.</param>
    /// <returns><see langword="true"/> when the asset can be drawn.</returns>
    bool TryGet(AssetId id, [NotNullWhen(true)] out AssetImage? image);
}
