using CryBits.Core.Ids;
using CryBits.Rendering.Assets;
using CryBits.Rendering.Skia;
using CryBits.Rendering.Tests.Assets;

namespace CryBits.Rendering.Tests.Skia;

/// <summary>Skia image upload and revision activation without a window.</summary>
public sealed class SkiaImageCacheTests
{
    private static readonly AssetId SpriteId = new(new Guid("00000000-0000-0000-0000-000000000121"));
    private static readonly ContentRevision RevisionA = new(new Guid("00000000-0000-0000-0000-000000000122"));
    private static readonly ContentRevision RevisionB = new(new Guid("00000000-0000-0000-0000-000000000123"));

    [Fact]
    public void Get_UploadsOnceAndReusesTheImage()
    {
        var source = new FakeImageSource();
        source.Images[SpriteId] = new AssetImage(4, 4, AssetImageFormat.Rgba8888, new byte[64]);
        var factory = new RecordingSkiaImageFactory();
        using var cache = new SkiaImageCache(source, factory);

        ISkiaImageHandle? first = cache.Get(SpriteId);
        ISkiaImageHandle? second = cache.Get(SpriteId);

        Assert.Same(first, second);
        Assert.Single(factory.Created);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void Get_MissingAssetReturnsNullWithoutUploading()
    {
        var factory = new RecordingSkiaImageFactory();
        using var cache = new SkiaImageCache(new FakeImageSource(), factory);

        Assert.Null(cache.Get(SpriteId));
        Assert.Empty(factory.Created);
    }

    [Fact]
    public void Activate_NewRevisionDisposesAndReuploads()
    {
        var source = new FakeImageSource();
        source.Images[SpriteId] = new AssetImage(2, 2, AssetImageFormat.Rgba8888, new byte[16]);
        var factory = new RecordingSkiaImageFactory();
        using var cache = new SkiaImageCache(source, factory);
        cache.Activate(RevisionA);
        RecordingSkiaImage first = (RecordingSkiaImage)cache.Get(SpriteId)!;
        RecordingSkiaImage white = (RecordingSkiaImage)cache.GetWhite();

        cache.Activate(RevisionB);

        Assert.True(first.IsDisposed);
        Assert.True(white.IsDisposed);
        RecordingSkiaImage second = (RecordingSkiaImage)cache.Get(SpriteId)!;
        Assert.NotSame(first, second);
        Assert.Equal(3, factory.Created.Count);
    }

    [Fact]
    public void Activate_SameRevisionKeepsUploads()
    {
        var source = new FakeImageSource();
        source.Images[SpriteId] = new AssetImage(2, 2, AssetImageFormat.Rgba8888, new byte[16]);
        var factory = new RecordingSkiaImageFactory();
        using var cache = new SkiaImageCache(source, factory);
        cache.Activate(RevisionA);
        RecordingSkiaImage image = (RecordingSkiaImage)cache.Get(SpriteId)!;

        cache.Activate(RevisionA);

        Assert.False(image.IsDisposed);
        Assert.Single(factory.Created);
    }

    [Fact]
    public void Dispose_ReleasesEveryUploadAndRejectsFurtherUse()
    {
        var source = new FakeImageSource();
        source.Images[SpriteId] = new AssetImage(2, 2, AssetImageFormat.Rgba8888, new byte[16]);
        var cache = new SkiaImageCache(source, new RecordingSkiaImageFactory());
        RecordingSkiaImage image = (RecordingSkiaImage)cache.Get(SpriteId)!;

        cache.Dispose();

        Assert.True(image.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => cache.Get(SpriteId));
    }
}
