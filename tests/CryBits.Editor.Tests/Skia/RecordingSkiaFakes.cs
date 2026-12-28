using CryBits.Core.Ids;
using CryBits.Editor.Skia;
using CryBits.Rendering.DrawLists;

namespace CryBits.Editor.Tests.Skia;

/// <summary>A recorded canvas operation.</summary>
internal abstract record RecordedCanvasOperation;

internal sealed record RecordedSave : RecordedCanvasOperation;

internal sealed record RecordedRestore : RecordedCanvasOperation;

internal sealed record RecordedClip(RectI Rect) : RecordedCanvasOperation;

internal sealed record RecordedRect(RectF Destination, Rgba Color) : RecordedCanvasOperation;

internal sealed record RecordedImage(
    ISkiaImageHandle Image,
    RectF Destination,
    RectF? Source,
    Rgba Tint,
    SpriteFlip Flip
) : RecordedCanvasOperation;

/// <summary>An in-memory canvas that records the command mapping.</summary>
internal sealed class RecordingSkiaCanvas : ISkiaCanvas
{
    public List<RecordedCanvasOperation> Operations { get; } = [];

    public void Save() => Operations.Add(new RecordedSave());

    public void Restore() => Operations.Add(new RecordedRestore());

    public void ClipRect(RectI rect) => Operations.Add(new RecordedClip(rect));

    public void DrawRect(RectF destination, Rgba color, bool additive = false) =>
        Operations.Add(new RecordedRect(destination, color));

    public void DrawImage(
        ISkiaImageHandle image,
        RectF destination,
        RectF? source,
        Rgba tint,
        SpriteFlip flip,
        bool additive = false,
        int rotation = 0
    ) => Operations.Add(new RecordedImage(image, destination, source, tint, flip));
}

/// <summary>A Skia image handle that records disposal.</summary>
internal sealed class RecordingSkiaImage : ISkiaImageHandle
{
    public RecordingSkiaImage(int width, int height)
    {
        Width = width;
        Height = height;
    }

    public int Width { get; }

    public int Height { get; }

    public int DisposeCount { get; private set; }

    public bool IsDisposed => DisposeCount != 0;

    public void Dispose() => DisposeCount++;
}

/// <summary>A Skia image factory that records every upload.</summary>
internal sealed class RecordingSkiaImageFactory : ISkiaImageFactory
{
    public List<RecordingSkiaImage> Created { get; } = [];

    public ISkiaImageHandle Create(CryBits.Rendering.Assets.AssetImage image)
    {
        var uploaded = new RecordingSkiaImage(image.Width, image.Height);
        Created.Add(uploaded);
        return uploaded;
    }
}

/// <summary>A Skia image cache that knows a fixed set of assets.</summary>
internal sealed class FakeSkiaImageCache : ISkiaImageCache
{
    private readonly Dictionary<AssetId, RecordingSkiaImage> _images = [];

    public ContentRevision ActiveRevision { get; private set; } = ContentRevision.Empty;

    public RecordingSkiaImage White { get; } = new(1, 1);

    public ContentRevision Revision => ActiveRevision;

    public RecordingSkiaImage Add(AssetId id, int width, int height)
    {
        var image = new RecordingSkiaImage(width, height);
        _images.Add(id, image);
        return image;
    }

    public ISkiaImageHandle? Get(AssetId id) => _images.TryGetValue(id, out var image) ? image : null;

    public ISkiaImageHandle GetWhite() => White;

    public void Activate(ContentRevision revision) => ActiveRevision = revision;

    public void Dispose() { }
}
