using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Views;

namespace CryBits.Rendering.Scenes;

/// <summary>A character drawn alone: the camera and the commands.</summary>
/// <param name="DrawList">The layers, in draw order.</param>
/// <param name="Camera">A view centred on the body.</param>
public readonly record struct PortraitFrame(DrawList DrawList, CameraView Camera);

/// <summary>
/// Draws one character that is in no world, such as on the character screen, composed from the same layers
/// the world draws: look, worn equipment and facing down, standing.
/// </summary>
public static class PortraitBuilder
{
    /// <summary>Composes the picture of a character.</summary>
    /// <param name="assets">The asset catalog.</param>
    /// <param name="definitions">The content definitions.</param>
    /// <param name="classId">The class of the character.</param>
    /// <param name="lookId">The chosen look, or empty for the class sprite.</param>
    /// <param name="equipment">The worn items, indexed by equipment slot; empty entries are free slots.</param>
    /// <param name="artSize">The width and height of the picture in art pixels, which is also its size in pixels.</param>
    /// <param name="worldUnitsPerPixel">How many world units one art pixel covers.</param>
    /// <returns>The picture, or <see langword="null"/> when the content cannot draw the character.</returns>
    public static PortraitFrame? Build(
        AssetCatalog assets,
        DefinitionSet definitions,
        Guid classId,
        Guid lookId,
        IReadOnlyList<Guid> equipment,
        int artSize,
        int worldUnitsPerPixel
    )
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(equipment);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(artSize);
        var id = new ContentId<ClassDefinition>(classId);
        if (!definitions.Classes.TryGet(id, out var characterClass))
        {
            return null;
        }

        var entity = ReplicaEntity.Standing(
            id,
            characterClass.Sprite,
            new ContentId<LookDefinition>(lookId),
            equipment
        );

        var layers = CharacterLookResolver.ResolveLayers(
            entity,
            assets,
            definitions,
            cue: null,
            tick: 0,
            new WorldPosition(0, 0),
            worldUnitsPerPixel
        );
        if (layers.Length == 0)
        {
            return null;
        }

        var body = Array.Find(layers, static layer => layer.Role == LookLayerRole.Body);
        var centred = body.Sheet.IsEmpty ? layers[0].Destination : body.Destination;
        var half = artSize * worldUnitsPerPixel / 2;
        var camera = new CameraView(
            (int)(centred.X + (centred.Width / 2)) - half,
            (int)(centred.Y + (centred.Height / 2)) - half,
            1,
            worldUnitsPerPixel,
            artSize,
            artSize
        );

        var builder = new DrawListBuilder();
        builder.Add(new SetCamera(camera));
        foreach (var layer in layers)
        {
            builder.Add(
                new DrawSprite(
                    layer.Sheet,
                    layer.Destination,
                    layer.Source,
                    SceneLayers.Characters,
                    0,
                    layer.Tint,
                    layer.Mirrored ? SpriteFlip.Horizontal : SpriteFlip.None
                )
            );
        }

        return new PortraitFrame(builder.Build(), camera);
    }
}
