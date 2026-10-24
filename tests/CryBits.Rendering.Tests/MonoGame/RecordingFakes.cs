using CryBits.Core.Ids;
using CryBits.Rendering.Assets;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.MonoGame;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Rendering.Tests.MonoGame;

/// <summary>A recorded sprite draw.</summary>
internal sealed record RecordedDraw(
    ITextureHandle Texture,
    RectF Destination,
    RectF? Source,
    Rgba Tint,
    SpriteFlip Flip);

/// <summary>An in-memory sprite batch that records the command mapping.</summary>
internal sealed class RecordingSpriteBatch : ISpriteBatch
{
    public List<SpriteBatchSettings> Begins { get; } = [];

    public List<RecordedDraw> Draws { get; } = [];

    public int Ends { get; private set; }

    public bool IsOpen { get; private set; }

    public void Begin(SpriteBatchSettings settings)
    {
        if (IsOpen)
        {
            throw new InvalidOperationException("The batch is already open.");
        }

        Begins.Add(settings);
        IsOpen = true;
    }

    public void End()
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("The batch is not open.");
        }

        Ends++;
        IsOpen = false;
    }

    public void Draw(ITextureHandle texture, RectF destination, RectF? source, Rgba tint, SpriteFlip flip)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("The batch is not open.");
        }

        Draws.Add(new RecordedDraw(texture, destination, source, tint, flip));
    }
}

/// <summary>A texture handle that records disposal.</summary>
internal sealed class RecordingTexture : ITextureHandle
{
    public RecordingTexture(int width, int height)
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

/// <summary>A texture factory that records every upload.</summary>
internal sealed class RecordingTextureFactory : ITextureFactory
{
    public List<RecordingTexture> Created { get; } = [];

    public ITextureHandle Create(AssetImage image)
    {
        var texture = new RecordingTexture(image.Width, image.Height);
        Created.Add(texture);
        return texture;
    }
}

/// <summary>A decoded image source backed by a dictionary.</summary>
internal sealed class FakeImageSource : IAssetImageSource
{
    public Dictionary<AssetId, AssetImage> Images { get; } = [];

    public bool TryGet(AssetId id, [NotNullWhen(true)] out AssetImage? image) => Images.TryGetValue(id, out image);
}

/// <summary>A texture cache that knows a fixed set of assets.</summary>
internal sealed class FakeTextureCache : ITextureCache
{
    private readonly Dictionary<AssetId, RecordingTexture> _textures = [];

    public ContentRevision ActiveRevision { get; private set; } = ContentRevision.Empty;

    public RecordingTexture White { get; } = new(1, 1);

    public bool IsDisposed { get; private set; }

    public ContentRevision Revision => ActiveRevision;

    public RecordingTexture Add(AssetId id, int width, int height)
    {
        var texture = new RecordingTexture(width, height);
        _textures.Add(id, texture);
        return texture;
    }

    public ITextureHandle? Get(AssetId id) => _textures.TryGetValue(id, out RecordingTexture? texture) ? texture : null;

    public ITextureHandle GetWhite() => White;

    public void Activate(ContentRevision revision) => ActiveRevision = revision;

    public void Dispose() => IsDisposed = true;
}

/// <summary>A graphics state that counts frame-boundary resets.</summary>
internal sealed class RecordingGraphicsState : IGraphicsState
{
    public int RenderTargetResets { get; private set; }

    public void ResetRenderTarget() => RenderTargetResets++;
}
