using CryBits.Content.Assets;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Editors.Modules.Tilesets;

/// <summary>One import request for an image asset.</summary>
/// <param name="Bytes">The image bytes. They are hashed, never copied by the importer.</param>
/// <param name="Kind">The asset kind to describe.</param>
/// <param name="PivotX">The horizontal pivot in pixels, relative to the image origin.</param>
/// <param name="PivotY">The vertical pivot in pixels, relative to the image origin.</param>
/// <param name="AtlasPage">The atlas page index, or zero when the asset is not atlased.</param>
/// <param name="Frames">The animation frames, or the default value when the asset is not animated.</param>
public sealed record AssetImportRequest(
    ReadOnlyMemory<byte> Bytes,
    AssetKind Kind = AssetKind.Texture,
    int PivotX = 0,
    int PivotY = 0,
    int AtlasPage = 0,
    ImmutableArray<AnimationFrame> Frames = default);

/// <summary>The result of one image import.</summary>
/// <param name="Descriptor">The content-addressed descriptor when the import succeeded.</param>
/// <param name="Hash">The content hash of the bytes, or <see cref="ContentHash.Empty"/> when empty.</param>
/// <param name="Format">The detected container format.</param>
/// <param name="Size">The decoded pixel dimensions.</param>
/// <param name="Issues">The reasons the import was rejected, empty on success.</param>
public sealed record AssetImportResult(
    AssetDescriptor? Descriptor,
    ContentHash Hash,
    ImageFileFormat Format,
    ImageSize Size,
    ImmutableArray<string> Issues)
{
    /// <summary>Whether a descriptor was produced.</summary>
    public bool Succeeded => Descriptor is not null;
}

/// <summary>
/// Imports PNG and JPEG bytes as content-addressed asset descriptors.
/// </summary>
/// <remarks>
/// <para>
/// The identity is derived from the bytes, never from a file name, a path, or a generated UUID:
/// identical bytes always yield the same <see cref="AssetId"/>, so importing the same image twice
/// cannot fork its identity and two editors that import the same file agree on the asset.
/// </para>
/// <para>
/// The importer validates only what the descriptor and the authoring model can decide from the payload:
/// a supported container, positive dimensions, a pivot inside the image, and frames that fit the sheet.
/// Reference integrity and palette rules stay with the content validator and the atlas validator.
/// </para>
/// </remarks>
public static class AssetImporter
{
    /// <summary>Derives the stable asset identity of a payload.</summary>
    /// <param name="bytes">The asset bytes.</param>
    /// <returns>The content-addressed identity.</returns>
    /// <remarks>
    /// The first sixteen digest bytes, read big-endian, form the identity. A payload whose digest would
    /// yield the empty identity is rejected rather than silently assigned <see cref="AssetId.Empty"/>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The payload has no usable content address.</exception>
    public static AssetId IdentityFor(ReadOnlySpan<byte> bytes)
    {
        Span<byte> digest = stackalloc byte[ContentHash.Size];
        ContentHash.From(bytes).WriteTo(digest);

        var identity = new AssetId(new Guid(digest[..16], bigEndian: true));
        if (identity.IsEmpty)
        {
            throw new InvalidOperationException(
                "The payload digest collapses to the empty asset identity; the asset cannot be content addressed.");
        }

        return identity;
    }

    /// <summary>Imports image bytes as an asset descriptor.</summary>
    /// <param name="request">The import request.</param>
    /// <returns>The descriptor or the reasons the import was rejected.</returns>
    public static AssetImportResult Import(AssetImportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var bytes = request.Bytes.Span;
        if (bytes.Length == 0)
        {
            return Reject(ContentHash.Empty, ImageFileFormat.Unknown, ImageSize.Empty, "The image payload is empty.");
        }

        if (!IsVisualKind(request.Kind))
        {
            return Reject(
                ContentHash.From(bytes),
                ImageFileFormat.Unknown,
                ImageSize.Empty,
                FormattableString.Invariant($"The {request.Kind} kind is not an image asset."));
        }

        var hash = ContentHash.From(bytes);
        if (!ImageHeaderReader.TryRead(bytes, out var format, out var size))
        {
            return Reject(
                hash,
                ImageFileFormat.Unknown,
                ImageSize.Empty,
                "The payload is not a PNG or JPEG image with positive dimensions.");
        }

        if (request.PivotX < 0 || request.PivotX > size.Width || request.PivotY < 0 || request.PivotY > size.Height)
        {
            return Reject(
                hash,
                format,
                size,
                FormattableString.Invariant(
                    $"The pivot {request.PivotX},{request.PivotY} is outside the {size.Width}x{size.Height} image."));
        }

        if (request.AtlasPage < 0)
        {
            return Reject(hash, format, size, "The atlas page must not be negative.");
        }

        try
        {
            var descriptor = new AssetDescriptor(
                IdentityFor(bytes),
                request.Kind,
                hash,
                size.Width,
                size.Height,
                request.PivotX,
                request.PivotY,
                request.AtlasPage,
                request.Frames);
            return new AssetImportResult(descriptor, hash, format, size, []);
        }
        catch (ArgumentException exception)
        {
            return Reject(hash, format, size, exception.Message);
        }
    }

    private static bool IsVisualKind(AssetKind kind) =>
        kind is AssetKind.Texture or AssetKind.SpriteSheet or AssetKind.Animation or AssetKind.UiAtlas;

    private static AssetImportResult Reject(
        ContentHash hash,
        ImageFileFormat format,
        ImageSize size,
        string issue) =>
        new(null, hash, format, size, [issue]);
}
