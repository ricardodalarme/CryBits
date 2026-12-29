using CryBits.Core.Ids;
using CryBits.Rendering.Assets;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.Interface;

/// <summary>Item pictures for the interface, decoded once and kept until the window closes.</summary>
internal sealed class InterfaceIconCache : IDisposable
{
    private readonly Dictionary<AssetId, Texture2D?> _icons = [];
    private readonly GraphicsDevice _device;
    private readonly Func<AssetId, AssetImage?> _image;

    /// <summary>Creates the cache.</summary>
    /// <param name="device">The graphics device the pictures belong to.</param>
    /// <param name="image">Finds an image in the game, or <see langword="null"/> when it has none.</param>
    public InterfaceIconCache(GraphicsDevice device, Func<AssetId, AssetImage?> image)
    {
        _device = device;
        _image = image;
    }

    /// <summary>The picture of one asset, or <see langword="null"/> when it cannot be drawn as an icon.</summary>
    /// <param name="id">The asset.</param>
    public Texture2D? Icon(AssetId id)
    {
        if (!_icons.TryGetValue(id, out var texture))
        {
            if (_image(id) is { Format: AssetImageFormat.Rgba8888 } image)
            {
                texture = new Texture2D(_device, image.Width, image.Height);
                texture.SetData(image.Pixels.ToArray());
            }

            _icons[id] = texture;
        }

        return texture;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var texture in _icons.Values)
        {
            texture?.Dispose();
        }

        _icons.Clear();
    }
}
