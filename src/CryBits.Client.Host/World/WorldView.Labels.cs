using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Presentation.Views;
using CryBits.Rendering.Assets;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Text;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.Host.World;

/// <summary>Name plates, health bars and floating numbers over the drawn world.</summary>
internal sealed partial class WorldView
{
    private static readonly AssetId FontPage = new(new Guid("6b1f4d52-0f0e-4f55-9a57-3c7f8a5b2d10"));

    private static (FontAtlas Font, AssetImage Page) LoadFont(GraphicsDevice device, string folder)
    {
        var file = Directory.GetFiles(folder, "Font14*_Bold.fnt").FirstOrDefault()
            ?? throw new InvalidDataException($"The interface needs a bold 14 point font in {folder}.");
        var (atlas, page) = BitmapFont.Parse(File.ReadAllText(file), FontPage);

        using FileStream stream = File.OpenRead(Path.Combine(folder, page));
        using Texture2D texture = Texture2D.FromStream(device, stream);
        var pixels = new byte[texture.Width * texture.Height * 4];
        texture.GetData(pixels);
        return (atlas, new AssetImage(texture.Width, texture.Height, AssetImageFormat.Rgba8888, pixels));
    }

    private void DrawLabels(CameraView camera, EntityKey player, int width, int height)
    {
        var ui = Display.InterfaceScale(width, height);
        var subjects = new List<LabelSubject>();
        foreach (ReplicaEntity entity in _replica.Entities)
        {
            WorldPosition at = Placement(entity);
            var screen = camera.WorldToScreenPixel(at);

            // Sprites hang from their pivot; items without one are centred icons.
            var above = entity.Appearance.HasSprite && _content.Assets.TryGet(entity.Appearance.Sprite, out var sprite)
                ? sprite.PivotY
                : 12;
            var top = (screen.Y - (above * camera.ZoomNumerator / _content.Rules.TileSize)) / ui;
            if (Describe(entity, player, screen.X / ui, top) is { } subject)
            {
                subjects.Add(subject);
            }
        }

        // The overlay works in interface units, so its text is as large as the interface's.
        _renderer.Draw(_labels.Build(subjects), new CameraView(0, 0, ui, 1, width, height));
    }

    private LabelSubject? Describe(ReplicaEntity entity, EntityKey player, int x, int top)
    {
        var dead = entity.Vitals.MaxHp > 0 && entity.Vitals.Hp <= 0;
        double? health = entity.Vitals.MaxHp > 0 ? (double)entity.Vitals.Hp / entity.Vitals.MaxHp : null;
        if (entity.Profile is { } profile)
        {
            var color = entity.Key == player ? new Rgba(160, 255, 160, 255) : new Rgba(255, 255, 255, 255);
            return new LabelSubject(entity.Key, x, top, profile.Name, color, health < 1 && !dead ? health : null);
        }

        if (entity.Npc is { } npc && _content.Definitions.Npcs.TryGet(npc, out var definition))
        {
            if (dead)
            {
                return null;
            }

            var friendly = definition.Behavior != NpcBehavior.Aggressive;
            return new LabelSubject(
                entity.Key,
                x,
                top,
                Localized(definition.Name),
                friendly ? new Rgba(255, 225, 120, 255) : new Rgba(255, 140, 130, 255),
                friendly && health >= 1 ? null : health);
        }

        return entity.GroundItem is { } ground && _content.Definitions.Items.TryGet(ground.Item, out var item)
            ? new LabelSubject(entity.Key, x, top, Localized(item.Name), new Rgba(215, 215, 215, 255), null)
            : null;
    }

    private string Localized(Content.Localization.LocalizationKey key) =>
        _content.Localization.TryGet(key, out var text) ? text : key.Value;

    private sealed class WithFontPage(IAssetImageSource inner, AssetImage page) : IAssetImageSource
    {
        public bool TryGet(AssetId id, [NotNullWhen(true)] out AssetImage? image)
        {
            if (id == FontPage)
            {
                image = page;
                return true;
            }

            return inner.TryGet(id, out image);
        }
    }
}
