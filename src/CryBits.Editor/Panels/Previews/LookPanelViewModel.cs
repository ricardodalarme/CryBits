using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Math;
using CryBits.Editor.Rendering;
using CryBits.Rendering.Animation;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Views;

namespace CryBits.Editor.Panels.Previews;

/// <summary>
/// Characters standing as the game puts them together from their layers: the looks a class offers, or each
/// class wearing an item.
/// </summary>
internal sealed class LookPanelViewModel(EditorAssetImageSource images) : ScenePanelViewModel(images)
{
    // The room one character has, in art pixels.
    private const int Cell = 32;
    private const int Most = 4;

    private readonly List<RenderActor> _actors = [];

    public override string Title => "Look preview";

    public override bool IsAnimated => false;

    protected override bool Show(object? definition, ContentSnapshot draft)
    {
        _actors.Clear();
        var names = new List<string>();
        switch (definition)
        {
            case ClassDefinition hero:
                foreach (var look in hero.Looks.Take(Most))
                {
                    _actors.Add(RenderActor.Standing(hero.Id, hero.Sprite, look.Id, []));
                    names.Add(Name(draft, look.Id.Value, look.Name));
                }

                break;

            case ItemDefinition { Appearance: { } worn } item when worn.AddLayers.Length + worn.HideRoles.Length > 0:
                var equipment = Wearing(draft, item);
                foreach (var wearer in draft.Definitions.Classes.Items.Take(Most))
                {
                    var look = wearer.Looks.FirstOrDefault()?.Id ?? default;
                    _actors.Add(RenderActor.Standing(wearer.Id, wearer.Sprite, look, equipment));
                    names.Add(Name(draft, wearer.Id.Value, wearer.Name));
                }

                break;
        }

        Caption = string.Join(" · ", names);
        return _actors.Count > 0;
    }

    protected override (DrawList List, CameraView Camera)? Draw(int width, int height)
    {
        if (Game is not { } game || _actors.Count == 0)
        {
            return null;
        }

        var pixel = Math.Max(1, WorldUnits.PerTile / Math.Max(1, game.Rules.TileSize));
        var cell = Cell * pixel;
        // A whole number of screen pixels for each art pixel keeps them sharp.
        var zoom = Math.Max(1, Math.Min(width / (Cell * _actors.Count), height / Cell));
        var camera = new CameraView(
            (cell * _actors.Count / 2) - (width * pixel / zoom / 2),
            -(cell / 4) - (height * pixel / zoom / 2),
            zoom,
            pixel,
            width,
            height
        );
        var builder = new DrawListBuilder();
        builder.Add(new SetCamera(camera));
        for (var index = 0; index < _actors.Count; index++)
        {
            var feet = new WorldPosition((index * cell) + (cell / 2), 0);
            var layers = CharacterLookResolver.ResolveLayers(
                _actors[index],
                game.Assets,
                game.Definitions,
                cue: null,
                tick: 0,
                feet,
                pixel
            );
            for (var order = 0; order < layers.Length; order++)
            {
                var layer = layers[order];
                builder.Add(
                    new DrawSprite(
                        layer.Sheet,
                        layer.Destination,
                        layer.Source,
                        SceneLayers.Characters,
                        order,
                        layer.Tint,
                        layer.Mirrored ? SpriteFlip.Horizontal : SpriteFlip.None
                    )
                );
            }
        }

        return (builder.Build(), camera);
    }

    private static string Name(ContentSnapshot content, Guid id, Content.Localization.LocalizationKey name) =>
        Definitions.DefinitionLabel.For(id, name, content.Localization);

    // The item alone, in the slot it is worn in.
    private static Guid[] Wearing(ContentSnapshot content, ItemDefinition item)
    {
        var slot =
            item.EquipSlotId is { } custom
            && EquipmentSlotCatalog.TryRange(content.Definitions, custom, out var first, out _)
                ? first
                : (int)(item.EquipSlot ?? default);
        var worn = new Guid[slot + 1];
        worn[slot] = item.Id.Value;
        return worn;
    }
}
