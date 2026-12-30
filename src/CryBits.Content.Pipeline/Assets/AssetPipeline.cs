using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Assets;

/// <summary>
/// Turns asset requests into one deterministic compiled assets section.
/// </summary>
/// <remarks>
/// <para>
/// Textures are decoded and packed in <see cref="AssetId"/> order into fixed 1024×1024 pages by a
/// shelf packer; fonts are rasterized per size into fixed 512×512 alpha pages; audio is normalized or
/// passed through. Atlas page identities are derived deterministically from the page index under a
/// fixed namespace, so no page identity depends on a clock or a random source.
/// </para>
/// <para>
/// The result is sorted by identity, page index, and font identity. Two compiles of the same asset
/// bytes and manifest therefore produce identical section bytes, page pixels, and hashes.
/// </para>
/// </remarks>
internal static class AssetPipeline
{
    /// <summary>The fixed width of a texture atlas page.</summary>
    public const int TexturePageWidth = AssetSectionCodec.TexturePageWidth;

    /// <summary>The fixed height of a texture atlas page.</summary>
    public const int TexturePageHeight = AssetSectionCodec.TexturePageHeight;

    private static readonly byte[] PageNamespace = Encoding.UTF8.GetBytes("crybits.atlas.page");

    /// <summary>Compiles every requested asset.</summary>
    /// <param name="requests">The asset requests in identity order.</param>
    /// <param name="textCodepoints">The codepoints used by authored text.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The compiled section.</returns>
    internal static AssetSection Compile(
        ImmutableArray<AssetRequest> requests,
        ImmutableArray<int> textCodepoints,
        CompileDiagnosticBag diagnostics
    )
    {
        if (requests.IsDefaultOrEmpty)
        {
            return AssetSection.Empty;
        }

        var assets = new List<CompiledAsset>(requests.Length);
        var pages = ImmutableArray.CreateBuilder<AtlasPage>();
        var fonts = ImmutableArray.CreateBuilder<CompiledFont>();
        var usedIds = new HashSet<AssetId>();

        CompileTextures(requests, assets, pages, usedIds, diagnostics);

        var pageIndex = pages.Count;
        foreach (var request in requests)
        {
            if (request.Kind != AssetKind.Font)
            {
                continue;
            }

            if (
                !TryGuard(
                    request.Id,
                    () => FontAtlasBuilder.Build(request, textCodepoints, pageIndex, diagnostics),
                    diagnostics,
                    out var result
                ) || result is null
            )
            {
                continue;
            }

            foreach (var page in result.Pages)
            {
                if (pages.Count > 0 && pages[^1].Index >= page.Index)
                {
                    diagnostics.Error(
                        CompileDiagnosticCodes.BundleFailed,
                        "The font atlas page indexes are not strictly ascending.",
                        CompileSources.CompiledAsset(request.Id.Value),
                        "Report this as a compiler defect."
                    );
                    continue;
                }

                pages.Add(page);
            }

            pageIndex = pages.Count;
            fonts.Add(result.Font);
            AddAsset(assets, usedIds, result.Descriptor, null, null, [], diagnostics);
        }

        foreach (var request in requests)
        {
            if (request.Kind is not (AssetKind.Sound or AssetKind.Music))
            {
                continue;
            }

            if (
                !TryGuard(
                    request.Id,
                    () =>
                        AudioProcessor.Process(
                            request.SourcePath,
                            request.Audio,
                            CompileSources.CompiledAsset(request.Id.Value),
                            diagnostics
                        ),
                    diagnostics,
                    out var processed
                ) || processed is not { } audio
            )
            {
                continue;
            }

            var descriptor = new AssetDescriptor(
                request.Id,
                request.Kind,
                ContentHash.From(audio.Bytes),
                0,
                0,
                request.PivotX,
                request.PivotY,
                0
            );
            AddAsset(assets, usedIds, descriptor, null, audio.Metadata, audio.Bytes, diagnostics);
        }

        assets.Sort(static (left, right) => left.Id.CompareTo(right.Id));
        fonts.Sort(static (left, right) => left.Font.CompareTo(right.Font));

        var pageRecords = pages.ToArray();
        Array.Sort(pageRecords, static (left, right) => left.Index.CompareTo(right.Index));

        return new AssetSection([.. assets], [.. pageRecords], fonts.ToImmutable());
    }

    private static void CompileTextures(
        ImmutableArray<AssetRequest> requests,
        List<CompiledAsset> assets,
        ImmutableArray<AtlasPage>.Builder pages,
        HashSet<AssetId> usedIds,
        CompileDiagnosticBag diagnostics
    )
    {
        var loaded = new List<(AssetRequest Request, LoadedTexture Texture)>();
        foreach (var request in requests)
        {
            if (!IsTexture(request.Kind))
            {
                continue;
            }

            if (
                !TryGuard(
                    request.Id,
                    () =>
                        TextureLoader.Load(
                            request.SourcePath,
                            CompileSources.CompiledAsset(request.Id.Value),
                            diagnostics
                        ),
                    diagnostics,
                    out var texture
                ) || texture is not { } value
            )
            {
                continue;
            }

            if (value.Width > TexturePageWidth || value.Height > TexturePageHeight)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.AtlasOverflow,
                    FormattableString.Invariant(
                        $"The texture is {value.Width}x{value.Height}, larger than a {TexturePageWidth}x{TexturePageHeight} atlas page."
                    ),
                    CompileSources.CompiledAsset(request.Id.Value),
                    "Split the texture into sheets that fit inside one page."
                );
                continue;
            }

            if (!ValidateFrames(request, value, diagnostics))
            {
                continue;
            }

            loaded.Add((request, value));
        }

        var items = new List<AtlasItem<int>>(loaded.Count);
        for (var i = 0; i < loaded.Count; i++)
        {
            items.Add(new AtlasItem<int>(i, loaded[i].Texture.Width, loaded[i].Texture.Height));
        }

        var placements = AtlasPacker.Pack(items, TexturePageWidth, TexturePageHeight);
        if (placements is null)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.BundleFailed,
                "The texture atlas cannot be packed into fixed pages.",
                CompileSources.Document("assets.json"),
                "Report this as a compiler defect."
            );
            return;
        }

        var pageCount = 0;
        foreach (var placement in placements.Value)
        {
            pageCount = Math.Max(pageCount, placement.Page + 1);
        }

        var buffers = new byte[pageCount][];
        for (var i = 0; i < pageCount; i++)
        {
            buffers[i] = new byte[TexturePageWidth * TexturePageHeight * 4];
        }

        var firstPage = pages.Count;
        for (var i = 0; i < loaded.Count; i++)
        {
            var placement = placements.Value[i];
            var texture = loaded[i].Texture;
            Blit(texture, buffers[placement.Page], placement.X, placement.Y);
        }

        for (var i = 0; i < pageCount; i++)
        {
            var pixels = ImmutableArray.Create(buffers[i]);
            pages.Add(
                new AtlasPage(
                    firstPage + i,
                    TexturePageWidth,
                    TexturePageHeight,
                    AtlasPageFormat.Rgba8888,
                    ContentHash.From(pixels.AsSpan()),
                    pixels
                )
            );
        }

        for (var i = 0; i < loaded.Count; i++)
        {
            var (request, texture) = loaded[i];
            var placement = placements.Value[i];
            var descriptor = new AssetDescriptor(
                request.Id,
                request.Kind,
                texture.SourceHash,
                texture.Width,
                texture.Height,
                request.PivotX,
                request.PivotY,
                firstPage + placement.Page,
                request.Frames,
                request.Sheet
            );

            AddAsset(
                assets,
                usedIds,
                descriptor,
                new TextureRect(placement.X, placement.Y, placement.Width, placement.Height),
                null,
                [],
                diagnostics
            );
        }

        for (var i = 0; i < pageCount; i++)
        {
            var page = pages[firstPage + i];
            var id = PageAssetId(page.Index);
            if (!usedIds.Add(id))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.DuplicateId,
                    FormattableString.Invariant(
                        $"The derived atlas page identity '{id.Value:D}' collides with an authored asset."
                    ),
                    CompileSources.CompiledAsset(id.Value),
                    "Rename the authored asset identity."
                );
                continue;
            }

            var descriptor = new AssetDescriptor(
                id,
                AssetKind.Texture,
                page.Hash,
                page.Width,
                page.Height,
                0,
                0,
                page.Index
            );

            assets.Add(new CompiledAsset(id, descriptor, null, null, []));
        }
    }

    /// <summary>Validates that every authored frame lies inside the decoded texture.</summary>
    /// <param name="request">The asset request.</param>
    /// <param name="texture">The decoded texture.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns><see langword="true"/> when every frame is inside the texture.</returns>
    private static bool ValidateFrames(AssetRequest request, LoadedTexture texture, CompileDiagnosticBag diagnostics)
    {
        if (request.Frames.IsDefaultOrEmpty)
        {
            return true;
        }

        for (var i = 0; i < request.Frames.Length; i++)
        {
            var frame = request.Frames[i];
            if (
                frame.X < 0
                || frame.Y < 0
                || frame.Width <= 0
                || frame.Height <= 0
                || frame.DurationTicks <= 0
                || (long)frame.X + frame.Width > texture.Width
                || (long)frame.Y + frame.Height > texture.Height
            )
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant(
                        $"The frame {i} at ({frame.X},{frame.Y}) with size {frame.Width}x{frame.Height} does not fit inside the {texture.Width}x{texture.Height} texture."
                    ),
                    CompileSources.CompiledAsset(request.Id.Value),
                    "Keep every frame inside the source texture and give it a positive size and duration."
                );
                return false;
            }
        }

        return true;
    }

    /// <summary>Runs one asset step and converts an unexpected failure into a diagnostic.</summary>
    /// <typeparam name="T">The step result type.</typeparam>
    /// <param name="id">The asset identity.</param>
    /// <param name="action">The step to run.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="value">The step result when it completed.</param>
    /// <returns><see langword="true"/> when the step completed without an unexpected exception.</returns>
    private static bool TryGuard<T>(
        AssetId id,
        Func<T> action,
        CompileDiagnosticBag diagnostics,
        [MaybeNullWhen(false)] out T value
    )
    {
        try
        {
            value = action();
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The asset '{id.Value:D}' cannot be compiled."),
                CompileSources.CompiledAsset(id.Value),
                "Correct the asset file or its manifest metadata and recompile."
            );
            value = default;
            return false;
        }
    }

    private static void AddAsset(
        List<CompiledAsset> assets,
        HashSet<AssetId> usedIds,
        AssetDescriptor descriptor,
        TextureRect? rect,
        AudioMetadata? audio,
        byte[] blob,
        CompileDiagnosticBag diagnostics
    )
    {
        if (!usedIds.Add(descriptor.Id))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.DuplicateId,
                FormattableString.Invariant($"The asset identity '{descriptor.Id.Value:D}' is declared twice."),
                CompileSources.CompiledAsset(descriptor.Id.Value),
                "Keep one manifest entry per asset identity."
            );
            return;
        }

        assets.Add(
            new CompiledAsset(
                descriptor.Id,
                descriptor,
                rect,
                audio,
                blob.Length == 0 ? [] : ImmutableArray.Create(blob)
            )
        );
    }

    private static bool IsTexture(AssetKind kind) =>
        kind is AssetKind.Texture or AssetKind.SpriteSheet or AssetKind.Animation or AssetKind.UiAtlas;

    private static void Blit(LoadedTexture texture, byte[] page, int x, int y)
    {
        var rowBytes = texture.Width * 4;
        for (var row = 0; row < texture.Height; row++)
        {
            texture
                .Rgba.AsSpan(row * rowBytes, rowBytes)
                .CopyTo(page.AsSpan((((y + row) * TexturePageWidth) + x) * 4, rowBytes));
        }
    }

    /// <summary>Derives the stable identity of an atlas page.</summary>
    /// <param name="index">The page index.</param>
    /// <returns>A name-based UUID under the fixed page namespace.</returns>
    /// <remarks>
    /// The identity is a name-based UUIDv5-style value: SHA-256 over the namespace text and page index,
    /// with the RFC version and variant bits set. It is deterministic and never a
    /// <c>Guid.NewGuid</c> value.
    /// </remarks>
    internal static AssetId PageAssetId(int index)
    {
        var name = Encoding.UTF8.GetBytes(
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"crybits.atlas.page/{index}")
        );
        var material = new byte[PageNamespace.Length + name.Length];
        PageNamespace.CopyTo(material, 0);
        name.CopyTo(material, PageNamespace.Length);

        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(material, digest);
        digest[6] = (byte)((digest[6] & 0x0F) | 0x50);
        digest[8] = (byte)((digest[8] & 0x3F) | 0x80);
        return new AssetId(new Guid(digest[..16], bigEndian: true));
    }
}
