using CryBits.Content.Assets;
using CryBits.Core.Ids;

namespace CryBits.Audio;

/// <summary>
/// The decoded-bytes source of the active content revision.
/// </summary>
/// <remarks>
/// <para>
/// The source is revision-scoped by its implementation, exactly like the renderer's image source: when
/// the host activates a new revision it creates or re-points the source, then hands it to
/// <see cref="AudioEngine.LoadContent(ContentRevision, AssetCatalog, IAudioAssetSource)"/>. Keeping the revision out of this interface lets a bundle, a
/// workspace, and a test all share one contract.
/// </para>
/// <para>
/// The engine reads the bytes of every sound and music asset it decides to load. A source that cannot
/// produce one asset returns <see langword="false"/>; the engine reports a diagnostic and keeps the
/// mix alive instead of throwing.
/// </para>
/// </remarks>
public interface IAudioAssetSource
{
    /// <summary>Gets the encoded bytes of one asset.</summary>
    /// <param name="id">The asset identity.</param>
    /// <param name="bytes">The encoded audio bytes, or empty when the asset is absent.</param>
    /// <returns><see langword="true"/> when the asset can be decoded.</returns>
    bool TryGet(AssetId id, out ReadOnlyMemory<byte> bytes);
}
