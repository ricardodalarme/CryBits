using CryBits.Client.Interface;
using CryBits.Client.MonoGame;
using CryBits.Content.Catalogs;
using CryBits.Rendering.Scenes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.World;

/// <summary>Draws characters alone, once each, with the world's renderer.</summary>
internal sealed class PortraitRenderer(
    GraphicsDevice device,
    MonoGameRenderer renderer,
    ContentSnapshot content,
    int worldUnitsPerPixel
) : IDisposable
{
    private readonly Dictionary<string, RenderTarget2D?> _pictures = [];

    /// <summary>The picture of a character, or <see langword="null"/> when the content cannot draw it.</summary>
    public Texture2D? Picture(Portrait portrait)
    {
        var key = portrait.Key;
        if (_pictures.TryGetValue(key, out var known))
        {
            return known;
        }

        RenderTarget2D? target = null;
        if (
            PortraitBuilder.Build(
                content.Assets,
                content.Definitions,
                portrait.ClassId,
                portrait.LookId,
                portrait.Equipment.IsDefault ? [] : portrait.Equipment,
                portrait.Size,
                worldUnitsPerPixel
            ) is
            { } frame
        )
        {
            target = new RenderTarget2D(device, portrait.Size, portrait.Size);
            renderer.BeginFrame();
            device.SetRenderTarget(target);
            device.Clear(Color.Transparent);
            renderer.Draw(frame.DrawList, frame.Camera);
            renderer.BeginFrame();
        }

        _pictures.Add(key, target);
        return target;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var picture in _pictures.Values)
        {
            picture?.Dispose();
        }

        _pictures.Clear();
    }
}
