using CryBits.Core.Ids;
using CryBits.Rendering.Assets;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Rendering.Tests.Assets;

/// <summary>A decoded image source backed by a dictionary.</summary>
internal sealed class FakeImageSource : IAssetImageSource
{
    public Dictionary<AssetId, AssetImage> Images { get; } = [];

    public bool TryGet(AssetId id, [NotNullWhen(true)] out AssetImage? image) =>
        Images.TryGetValue(id, out image);
}
