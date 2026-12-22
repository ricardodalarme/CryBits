using CryBits.Core.Ids;
using CryBits.Rendering.Assets;
using CryBits.Rendering.MonoGame;
using CryBits.Rendering.Tests.Assets;

namespace CryBits.Rendering.Tests.MonoGame;

/// <summary>On-demand upload and revision activation without a graphics device.</summary>
public sealed class TextureCacheTests
{
    private static readonly AssetId SpriteId = new(new Guid("00000000-0000-0000-0000-0000000000f1"));
    private static readonly ContentRevision RevisionA = new(new Guid("00000000-0000-0000-0000-0000000000f2"));
    private static readonly ContentRevision RevisionB = new(new Guid("00000000-0000-0000-0000-0000000000f3"));

    [Fact]
    public void Get_UploadsOnceAndReusesTheTexture()
    {
        var source = new FakeImageSource();
        source.Images[SpriteId] = Image(4, 4);
        var factory = new RecordingTextureFactory();
        using var cache = new TextureCache(source, factory);

        ITextureHandle? first = cache.Get(SpriteId);
        ITextureHandle? second = cache.Get(SpriteId);

        Assert.Same(first, second);
        Assert.Single(factory.Created);
        Assert.Equal(1, cache.Count);
        Assert.Equal(4, first!.Width);
        Assert.Equal(4, first.Height);
    }

    [Fact]
    public void Get_MissingAssetReturnsNullWithoutUploading()
    {
        var factory = new RecordingTextureFactory();
        using var cache = new TextureCache(new FakeImageSource(), factory);

        Assert.Null(cache.Get(SpriteId));
        Assert.Empty(factory.Created);
    }

    [Fact]
    public void Activate_SameRevisionKeepsUploads()
    {
        var source = new FakeImageSource();
        source.Images[SpriteId] = Image(2, 2);
        var factory = new RecordingTextureFactory();
        using var cache = new TextureCache(source, factory);
        cache.Activate(RevisionA);
        RecordingTexture texture = (RecordingTexture)cache.Get(SpriteId)!;

        cache.Activate(RevisionA);

        Assert.False(texture.IsDisposed);
        Assert.Equal(1, cache.Count);
        Assert.Single(factory.Created);
    }

    [Fact]
    public void Activate_NewRevisionDisposesAndReuploads()
    {
        var source = new FakeImageSource();
        source.Images[SpriteId] = Image(2, 2);
        var factory = new RecordingTextureFactory();
        using var cache = new TextureCache(source, factory);
        cache.Activate(RevisionA);
        RecordingTexture first = (RecordingTexture)cache.Get(SpriteId)!;
        RecordingTexture firstWhite = (RecordingTexture)cache.GetWhite();

        cache.Activate(RevisionB);

        Assert.True(first.IsDisposed);
        Assert.True(firstWhite.IsDisposed);
        Assert.Equal(0, cache.Count);

        RecordingTexture second = (RecordingTexture)cache.Get(SpriteId)!;
        Assert.NotSame(first, second);
        Assert.Equal(3, factory.Created.Count);
    }

    [Fact]
    public void GetWhite_UploadsOncePerRevision()
    {
        var factory = new RecordingTextureFactory();
        using var cache = new TextureCache(new FakeImageSource(), factory);

        ITextureHandle first = cache.GetWhite();
        ITextureHandle second = cache.GetWhite();

        Assert.Same(first, second);
        Assert.Single(factory.Created);
        Assert.Equal(1, first.Width);
    }

    [Fact]
    public void Dispose_ReleasesEveryUpload()
    {
        var source = new FakeImageSource();
        source.Images[SpriteId] = Image(2, 2);
        var factory = new RecordingTextureFactory();
        var cache = new TextureCache(source, factory);
        RecordingTexture texture = (RecordingTexture)cache.Get(SpriteId)!;
        RecordingTexture white = (RecordingTexture)cache.GetWhite();

        cache.Dispose();

        Assert.True(texture.IsDisposed);
        Assert.True(white.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => cache.Get(SpriteId));
    }

    private static AssetImage Image(int width, int height) =>
        new(width, height, AssetImageFormat.Rgba8888, new byte[width * height * 4]);
}
