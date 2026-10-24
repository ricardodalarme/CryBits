using CryBits.Core.Ids;
using CryBits.Rendering.Assets;

namespace CryBits.Rendering.Skia;

/// <summary>
/// The uploaded images of the active content revision.
/// </summary>
/// <remarks>
/// The cache mirrors the MonoGame texture cache: one upload per asset per revision, a shared white
/// image for fills, and a full dispose when the revision changes. It never reads an image back from
/// the GPU and never re-uploads a resident asset.
/// </remarks>
public interface ISkiaImageCache : IDisposable
{
    /// <summary>The revision whose assets are currently uploaded.</summary>
    ContentRevision Revision { get; }

    /// <summary>Gets an uploaded asset image, uploading it on the first request.</summary>
    /// <param name="id">The asset identity.</param>
    /// <returns>The image, or <see langword="null"/> when the asset is absent.</returns>
    ISkiaImageHandle? Get(AssetId id);

    /// <summary>Gets the one-pixel opaque white image used by solid fills.</summary>
    /// <returns>The identity image, uploaded once per revision.</returns>
    ISkiaImageHandle GetWhite();

    /// <summary>Activates a content revision, disposing every upload from the previous one.</summary>
    /// <param name="revision">The revision to activate.</param>
    void Activate(ContentRevision revision);
}
