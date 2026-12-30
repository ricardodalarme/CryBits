using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Editor.Rendering;
using CryBits.Rendering.Assets;

namespace CryBits.Editor.Panels.Maps.Thumbnails;

/// <summary>
/// Makes map pictures for the rows on screen, off the UI thread, and keeps them until the map or one of
/// its tileset pictures changes. Call on the UI thread.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "A SemaphoreSlim without a wait handle holds nothing to release.")]
public sealed class MapThumbnails
{
    /// <summary>How many pictures are kept; each is at most 19 KB.</summary>
    public const int Capacity = 256;

    private readonly IAssetImageSource _images;
    private readonly Func<int> _tileSize;
    private readonly Dictionary<MapId, (long Version, Bitmap Picture, long Used)> _cache = [];
    private readonly ConcurrentDictionary<(AssetId, long, int), SheetColors?> _sheets = new();
    private readonly SemaphoreSlim _one = new(1);
    private long _clock;

    internal MapThumbnails(IAssetImageSource images, Func<int> tileSize)
    {
        _images = images;
        _tileSize = tileSize;
    }

    /// <summary>How many pictures were drawn, for tests.</summary>
    public int Drawn { get; private set; }

    /// <summary>The picture kept for a map, even when it is out of date.</summary>
    public Bitmap? Kept(MapContent map) => _cache.GetValueOrDefault(map.Definition.Id).Picture;

    /// <summary>The picture of the map as it is now.</summary>
    public async Task<Bitmap?> GetAsync(MapContent map, CancellationToken ct)
    {
        var tileSize = _tileSize();
        var id = map.Definition.Id;
        var version = VersionOf(map, tileSize);
        if (_cache.TryGetValue(id, out var kept) && kept.Version == version)
        {
            _cache[id] = kept with { Used = ++_clock };
            return kept.Picture;
        }

        await _one.WaitAsync(ct).ConfigureAwait(true);
        try
        {
            ct.ThrowIfCancellationRequested();
            var picture = ToBitmap(
                await Task.Run(() => MapThumbnailRenderer.Render(map, asset => Sheet(asset, tileSize)), ct)
                    .ConfigureAwait(true)
            );
            Drawn++;
            Keep(id, version, picture);
            return picture;
        }
        finally
        {
            _one.Release();
        }
    }

    // Changes when the tiles, the size, or a tileset picture of the map change.
    private long VersionOf(MapContent map, int tileSize)
    {
        var bounds = map.Definition.Bounds;
        var version = (long)HashCode.Combine(bounds, tileSize);
        foreach (var asset in map.Definition.AssetPalette)
        {
            version = (version * 31) + asset.GetHashCode() + Stamp(asset);
        }

        foreach (var chunk in map.Chunks.Values)
        {
            version += HashCode.Combine(chunk.Coord, chunk.Hash);
        }

        return version;
    }

    private long Stamp(AssetId asset) =>
        _images is EditorAssetImageSource files && files.FileOf(asset) is { } path
            ? File.GetLastWriteTimeUtc(path).Ticks
            : 0;

    private SheetColors? Sheet(AssetId asset, int tileSize) =>
        _sheets.GetOrAdd((asset, Stamp(asset), tileSize), key =>
            _images.TryGet(key.Item1, out var image) ? new SheetColors(image, key.Item3) : null
        );

    private void Keep(MapId id, long version, Bitmap picture)
    {
        _cache[id] = (version, picture, ++_clock);
        if (_cache.Count > Capacity)
        {
            // The evicted picture may still be on screen, so the collector frees it.
            _cache.Remove(_cache.MinBy(static pair => pair.Value.Used).Key);
        }
    }

    private static WriteableBitmap ToBitmap(MapPicture picture)
    {
        var bitmap = new WriteableBitmap(
            new PixelSize(picture.Width, picture.Height),
            new Vector(96, 96),
            PixelFormat.Rgba8888,
            AlphaFormat.Premul
        );
        using var buffer = bitmap.Lock();
        for (var row = 0; row < picture.Height; row++)
        {
            var line = picture.Pixels.Slice(row * picture.Width * 4, picture.Width * 4).ToArray();
            Marshal.Copy(line, 0, buffer.Address + (row * buffer.RowBytes), line.Length);
        }

        return bitmap;
    }
}
