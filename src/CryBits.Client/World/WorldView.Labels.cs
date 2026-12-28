using System.Diagnostics.CodeAnalysis;
using CryBits.Client.Settings;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Assets;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Text;
using CryBits.Rendering.Views;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.World;

/// <summary>Name plates, health bars and floating numbers over the drawn world.</summary>
internal sealed partial class WorldView
{
    private static readonly AssetId FontPage = new(new Guid("6b1f4d52-0f0e-4f55-9a57-3c7f8a5b2d10"));

    private static (FontAtlas Font, AssetImage Page) LoadFont(GraphicsDevice device, Interface.InterfaceFiles files)
    {
        var file = files
            .Paths()
            .FirstOrDefault(static path =>
                path.StartsWith("FontCache/", StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(path).StartsWith("Font14", StringComparison.OrdinalIgnoreCase)
                && path.EndsWith("_Bold.fnt", StringComparison.OrdinalIgnoreCase)
            )
            ?? throw new InvalidDataException("The interface needs a bold 14 point font in its FontCache folder.");
        if (!files.TryRead(file, out var fnt))
        {
            throw new InvalidDataException($"The interface font '{file}' could not be read.");
        }

        var (atlas, page) = BitmapFont.Parse(System.Text.Encoding.UTF8.GetString(fnt), FontPage);
        var pagePath = "FontCache/" + page;
        if (!files.TryRead(pagePath, out var png))
        {
            throw new InvalidDataException($"The interface font page '{pagePath}' is missing.");
        }

        using var stream = new MemoryStream(png, writable: false);
        using var texture = Texture2D.FromStream(device, stream);
        var pixels = new byte[texture.Width * texture.Height * 4];
        texture.GetData(pixels);
        return (atlas, new AssetImage(texture.Width, texture.Height, AssetImageFormat.Rgba8888, pixels));
    }

    private void DrawLabels(CameraView camera, EntityKey player, int width, int height)
    {
        var ui = Display.InterfaceScale(width, height);
        var subjects = new List<LabelSubject>();
        foreach (var entity in _replica.Entities)
        {
            var at = Placement(entity);
            var screen = camera.WorldToScreenPixel(at);

            // Sprites hang from their pivot; items without one are centred icons.
            var above =
                entity.Appearance.HasSprite && _content.Assets.TryGet(entity.Appearance.Sprite, out var sprite)
                    ? sprite.PivotY
                    : 12;
            var top = (screen.Y - camera.PixelsFor(above * WorldUnits.PerTile / _content.Rules.TileSize)) / ui;
            // The camera stops at the map's edge, so a character in the top row keeps its name on screen.
            if (screen.Y >= 0)
            {
                top = Math.Max(top, _fontHeight * 2);
            }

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
            var style = entity.NameStyle;
            if (style.Color != 0)
            {
                color = new Rgba((byte)(style.Color >> 16), (byte)(style.Color >> 8), (byte)style.Color, 255);
            }
            else if (profile.Color != 0)
            {
                color = new Rgba((byte)(profile.Color >> 16), (byte)(profile.Color >> 8), (byte)profile.Color, 255);
            }

            return new LabelSubject(
                entity.Key,
                x,
                top,
                profile.DisplayName,
                color,
                health < 1 && !dead ? health : null,
                style.Title.Length > 0
                    ? Shortened(Localized(new CryBits.Content.Localization.LocalizationKey(style.Title)))
                    : string.Empty
            );
        }

        if (entity.Npc is { } npc && _content.Definitions.Npcs.TryGet(npc, out var definition))
        {
            if (dead)
            {
                return null;
            }

            var friendly = definition.Unattackable || definition.Behavior != NpcBehavior.Aggressive;
            return new LabelSubject(
                entity.Key,
                x,
                top,
                Localized(definition.Name),
                friendly ? new Rgba(255, 225, 120, 255) : new Rgba(255, 140, 130, 255),
                friendly && health >= 1 ? null : health,
                definition.Title is { } title ? Localized(title) : string.Empty,
                QuestMark?.Invoke(npc) ?? string.Empty
            );
        }

        return entity.GroundItem is { } ground && _content.Definitions.Items.TryGet(ground.Item, out var item)
            ? new LabelSubject(entity.Key, x, top, Localized(item.Name), new Rgba(215, 215, 215, 255), null)
            : null;
    }

    // A title longer than the check allows must not cover the screen.
    private static string Shortened(string title) =>
        title.Length <= TitleCommand.MaxLength
            ? title
            : string.Concat(title.AsSpan(0, TitleCommand.MaxLength - 3), "...");

    private string Localized(CryBits.Content.Localization.LocalizationKey key) =>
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
