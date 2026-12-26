using CryBits.Core.Ids;
using CryBits.Rendering.Assets;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.Game;

/// <summary>Item pictures for the interface.</summary>
internal sealed partial class CryBitsGame
{
    private readonly Dictionary<AssetId, Texture2D?> _icons = [];

    private Texture2D? Icon(AssetId id)
    {
        if (!_icons.TryGetValue(id, out var texture))
        {
            if (_graph.Game.TryGet(id, out var image) && image.Format == AssetImageFormat.Rgba8888)
            {
                texture = new Texture2D(GraphicsDevice, image.Width, image.Height);
                texture.SetData(image.Pixels.ToArray());
            }

            _icons[id] = texture;
        }

        return texture;
    }

    protected override void UnloadContent()
    {
        foreach (var texture in _icons.Values)
        {
            texture?.Dispose();
        }

        _sound.Dispose();
        _world.Dispose();
        base.UnloadContent();
    }
}
