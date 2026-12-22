using CryBits.Core.Ids;
using CryBits.Rendering.Assets;

namespace CryBits.Rendering.MonoGame;

/// <summary>
/// The <see cref="ITextureHandle"/> view a renderer draws from.
/// </summary>
/// <remarks>
/// The cache activates exactly one content revision at a time. Activating a different revision disposes
/// every upload and clears the identity texture, so a newer catalog can never be drawn with older
/// pixels. Asking for an asset the current source cannot decode returns <see langword="null"/> and the
/// renderer skips it rather than creating a placeholder.
/// </remarks>
public interface ITextureCache : IDisposable
{
    /// <summary>The revision whose assets are currently uploaded.</summary>
    ContentRevision Revision { get; }

    /// <summary>Gets an uploaded asset texture, uploading it on the first request.</summary>
    /// <param name="id">The asset identity.</param>
    /// <returns>The texture, or <see langword="null"/> when the asset is absent from the revision.</returns>
    ITextureHandle? Get(AssetId id);

    /// <summary>Gets the one-pixel opaque white texture used by solid fills.</summary>
    /// <returns>The identity texture, uploaded once per revision.</returns>
    ITextureHandle GetWhite();

    /// <summary>Activates a content revision, disposing every upload from the previous one.</summary>
    /// <param name="revision">The revision to activate.</param>
    void Activate(ContentRevision revision);
}
