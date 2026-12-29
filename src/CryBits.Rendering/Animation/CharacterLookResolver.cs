using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Views;

namespace CryBits.Rendering.Animation;

/// <summary>
/// One drawable layer of an entity's composed look.
/// </summary>
/// <param name="Sheet">The sprite sheet asset drawn by the layer.</param>
/// <param name="Role">The look role of the layer.</param>
/// <param name="Destination">The destination rectangle in draw-list space.</param>
/// <param name="Source">The source frame rectangle, or <see langword="null"/> for a whole texture.</param>
/// <param name="Tint">The colour multiplied into the layer.</param>
/// <param name="Order">The effective sort order for the entity's facing.</param>
/// <param name="Mirrored">Whether the frame is drawn flipped left to right.</param>
public readonly record struct ResolvedLookLayer(
    AssetId Sheet,
    LookLayerRole Role,
    RectF Destination,
    RectF? Source,
    Rgba Tint,
    int Order,
    bool Mirrored = false
);

/// <summary>
/// Resolves an entity's avatar into ordered layers, applying the chosen look and worn equipment.
/// </summary>
/// <remarks>
/// <para>
/// The server sends the look identity and what the character wears; this resolver reads the content
/// definitions to compose the layers. Equipment hides roles first and then adds its layers, so a
/// helmet can remove the hair layer and a sword can add a weapon layer. Layers are sorted by their
/// effective order for the entity's facing direction, with the authored order breaking ties.
/// </para>
/// <para>
/// A player without a resolvable look falls back to the appearance's sprite; an NPC has no look and
/// draws its definition sprite as a single body layer. When no layer resolves, the result is empty
/// and the caller draws nothing.
/// </para>
/// </remarks>
public static class CharacterLookResolver
{
    private const string SitPose = "sit";

    /// <summary>Resolves every drawable layer of an entity at a shared tick.</summary>
    /// <param name="entity">The entity to draw.</param>
    /// <param name="assets">The asset catalog used to resolve layer sheets.</param>
    /// <param name="definitions">The content definitions used for looks and equipment, or <see langword="null"/> for the sprite fallback.</param>
    /// <param name="cue">A transient event animation, when one is active for the entity.</param>
    /// <param name="tick">The shared animation clock tick.</param>
    /// <param name="shown">The world position the entity is drawn at.</param>
    /// <param name="worldUnitsPerPixel">How many world units one art pixel covers.</param>
    /// <returns>The layers in draw order.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="entity"/> or <paramref name="assets"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="worldUnitsPerPixel"/> is not positive.</exception>
    public static ResolvedLookLayer[] ResolveLayers(
        ReplicaEntity entity,
        AssetCatalog assets,
        DefinitionSet? definitions,
        CharacterAnimationCue? cue,
        ulong tick,
        WorldPosition shown,
        int worldUnitsPerPixel
    )
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(worldUnitsPerPixel);

        var layers = CollectLayers(entity, definitions);
        if (layers.Count == 0)
        {
            return [];
        }

        var facing = Facing(entity);
        layers.Sort(
            (left, right) =>
            {
                var comparison = left.Layer.OrderFor(facing).CompareTo(right.Layer.OrderFor(facing));
                return comparison != 0 ? comparison : left.Sequence.CompareTo(right.Sequence);
            }
        );

        // What held layers follow: the picture the body shows.
        AssetDescriptor? body = null;
        AnimationFrame pose = default;
        var row = 0;
        if (
            layers.Exists(static source => source.Layer.HeldAt != AnchorPoint.None)
            && assets.TryGet(BodySheet(entity, definitions), out body)
            && body is not null
        )
        {
            row = CharacterAnimationPlayer.DirectionIndex(SheetAnchors.DirectionsOf(body), entity);
            // Also finds the picture of a sheet that was never cut, which is a 3x4 walk.
            if (
                CharacterAnimationPlayer.ResolveFrame(
                    entity,
                    body,
                    cue,
                    tick,
                    shown,
                    worldUnitsPerPixel,
                    out var flippedBody
                ) is
                { } at
            )
            {
                pose = new AnimationFrame((int)at.X, (int)at.Y, (int)at.Width, (int)at.Height, 1, flippedBody);
            }
        }

        var resolved = new List<ResolvedLookLayer>(layers.Count);
        foreach (var source in layers)
        {
            if (
                !assets.TryGet(source.Layer.Sheet, out var descriptor)
                || descriptor is null
                || descriptor.Width <= 0
                || descriptor.Height <= 0
            )
            {
                continue;
            }

            var frame = CharacterAnimationPlayer.ResolveFrame(
                entity,
                descriptor,
                cue,
                tick,
                shown,
                worldUnitsPerPixel,
                out var mirrored
            );
            if (frame is null && descriptor.Kind == AssetKind.SpriteSheet)
            {
                // A sheet whose frame cannot be resolved must not draw as one oversized sprite.
                continue;
            }

            if (source.Layer.HeldAt != AnchorPoint.None)
            {
                if (body is not null && pose.Width > 0)
                {
                    resolved.Add(
                        Held(
                            source.Layer,
                            descriptor,
                            frame,
                            mirrored,
                            body,
                            pose,
                            row,
                            facing,
                            shown,
                            worldUnitsPerPixel
                        )
                    );
                }

                continue;
            }

            // A flipped picture stands on the same spot, so its pivot is counted from the other side.
            var pivotX = mirrored && frame is { } flipped ? (long)flipped.Width - descriptor.PivotX : descriptor.PivotX;
            var destination = new RectF(
                shown.X - (int)(pivotX * worldUnitsPerPixel),
                shown.Y - (int)((long)descriptor.PivotY * worldUnitsPerPixel),
                (int)((long)(frame?.Width ?? descriptor.Width) * worldUnitsPerPixel),
                (int)((long)(frame?.Height ?? descriptor.Height) * worldUnitsPerPixel)
            );
            var tint = TintOf(source.Layer);
            resolved.Add(
                new ResolvedLookLayer(
                    source.Layer.Sheet,
                    source.Layer.Role,
                    destination,
                    frame,
                    tint,
                    source.Layer.OrderFor(facing),
                    mirrored
                )
            );
        }

        if (Sits(entity, assets, definitions))
        {
            Lower(resolved, worldUnitsPerPixel);
        }

        return [.. resolved];
    }

    // A pose named "sit" that the body's picture does not draw is shown by sinking the character.
    private static bool Sits(ReplicaEntity entity, AssetCatalog assets, DefinitionSet? definitions) =>
        entity.Emote.Name == SitPose
        && entity.Movement is not { Moving: true }
        && assets.TryGet(BodySheet(entity, definitions), out var body)
        && body?.SpriteSheet is { } sheet
        && !sheet.TryGetAnimation(SitPose, out _);

    // Every layer moves down and loses what would go under the ground, so held things stay in the hands.
    private static void Lower(List<ResolvedLookLayer> layers, int worldUnitsPerPixel)
    {
        var ground = 0f;
        var height = 0f;
        foreach (var layer in layers)
        {
            if (layer.Role == LookLayerRole.Body)
            {
                ground = layer.Destination.Y + layer.Destination.Height;
                height = layer.Destination.Height;
            }
        }

        var drop = (int)height / worldUnitsPerPixel / 4 * worldUnitsPerPixel;
        for (var index = 0; index < layers.Count && drop > 0; index++)
        {
            var layer = layers[index];
            var at = layer.Destination;
            var lost = Math.Clamp(at.Y + drop + at.Height - ground, 0, at.Height);
            layers[index] = layer with
            {
                Destination = new RectF(at.X, at.Y + drop, at.Width, at.Height - lost),
                Source = layer.Source is { } source
                    ? new RectF(source.X, source.Y, source.Width, source.Height - (lost / worldUnitsPerPixel))
                    : null,
            };
        }
    }

    private static Rgba TintOf(LookLayer layer) =>
        layer.Tint is { } colour ? new Rgba(colour.R, colour.G, colour.B, colour.A) : Rgba.White;

    // A held layer's own grip, or its middle, lands on the body's hand or head.
    private static ResolvedLookLayer Held(
        LookLayer layer,
        AssetDescriptor asset,
        RectF? frame,
        bool mirrored,
        AssetDescriptor body,
        AnimationFrame pose,
        int row,
        Direction facing,
        WorldPosition shown,
        int worldUnitsPerPixel
    )
    {
        var width = (int)(frame?.Width ?? asset.Width);
        var height = (int)(frame?.Height ?? asset.Height);
        var grip = (X: width / 2, Y: height / 2);
        if (
            frame is { } source
            && asset.SpriteSheet?.AnchorOn(
                new AnimationFrame((int)source.X, (int)source.Y, width, height, 1, mirrored),
                layer.HeldAt
            )
                is { } own
        )
        {
            grip = own;
        }

        // A sheet with its own directions draws each side itself; one picture is flipped to face left.
        if (
            SheetAnchors.DirectionsOf(asset) == SpriteSheetDirections.One
            && SheetAnchors.FacesLeft(SheetAnchors.DirectionsOf(body), row)
        )
        {
            mirrored = !mirrored;
            grip.X = width - grip.X;
        }

        var (x, y) = SheetAnchors.On(body, pose, row, layer.HeldAt);
        var bodyPivot = pose.Mirrored ? pose.Width - body.PivotX : body.PivotX;
        var destination = new RectF(
            shown.X + ((x - bodyPivot - grip.X) * worldUnitsPerPixel),
            shown.Y + ((y - body.PivotY - grip.Y) * worldUnitsPerPixel),
            width * worldUnitsPerPixel,
            height * worldUnitsPerPixel
        );
        return new ResolvedLookLayer(
            layer.Sheet,
            layer.Role,
            destination,
            frame,
            TintOf(layer),
            layer.OrderFor(facing),
            mirrored
        );
    }

    /// <summary>The sheet that draws an entity's body, whose animation marks it obeys.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="definitions">The content definitions.</param>
    /// <returns>The sheet, or <see cref="AssetId.Empty"/> when nothing draws it.</returns>
    public static AssetId BodySheet(ReplicaEntity entity, DefinitionSet? definitions)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var layers = CollectLayers(entity, definitions);
        foreach (var source in layers)
        {
            if (source.Layer.Role == LookLayerRole.Body)
            {
                return source.Layer.Sheet;
            }
        }

        return layers.Count == 0 ? default : layers[0].Layer.Sheet;
    }

    private static List<LayerSource> CollectLayers(ReplicaEntity entity, DefinitionSet? definitions)
    {
        var layers = new List<LayerSource>();
        ClassDefinition? characterClass = null;
        if (
            definitions is not null
            && entity.Profile is { } profile
            && definitions.Classes.TryGet(profile.Class, out var found)
        )
        {
            characterClass = found;
        }

        LookDefinition? look = null;
        if (
            characterClass is not null
            && entity.Appearance.HasLook
            && characterClass.TryGetLook(entity.Appearance.Look.Value, out var foundLook)
        )
        {
            look = foundLook;
        }

        if (look is not null)
        {
            foreach (var layer in look.Layers)
            {
                layers.Add(new LayerSource(layer, layers.Count));
            }
        }
        else if (!entity.Appearance.Sprite.IsEmpty)
        {
            layers.Add(
                new LayerSource(
                    new LookLayer
                    {
                        Role = LookLayerRole.Body,
                        Sheet = entity.Appearance.Sprite,
                        Tint =
                            entity.Npc is { } kind
                            && definitions is not null
                            && definitions.Npcs.TryGet(kind, out var npc)
                            && npc.Tint != LookTint.White
                                ? npc.Tint
                                : null,
                    },
                    0
                )
            );
        }

        if (definitions is not null && entity.Equipment is { } equipment)
        {
            for (var slot = 0; slot < equipment.Slots.Length; slot++)
            {
                var worn = equipment[slot];
                if (
                    worn.IsEmpty
                    || !definitions.Items.TryGet(worn.Item, out var item)
                    || item.Appearance is not { } appearance
                )
                {
                    continue;
                }

                foreach (var hidden in appearance.HideRoles)
                {
                    layers.RemoveAll(candidate => candidate.Layer.Role == hidden);
                }

                EquipmentSlotDefinition? slotDefinition = null;
                if (
                    slot >= EquipmentSlotCatalog.BuiltInCapacity
                    && EquipmentSlotCatalog.TryGet(
                        definitions,
                        slot - EquipmentSlotCatalog.BuiltInCapacity,
                        out var foundSlot,
                        out _
                    )
                )
                {
                    slotDefinition = foundSlot;
                }

                foreach (var layer in appearance.AddLayers)
                {
                    var resolvedLayer =
                        slotDefinition is { } slotInfo && layer.Role == LookLayerRole.Extra
                            ? layer with
                            {
                                Role = slotInfo.LookRole,
                            }
                            : layer;
                    layers.Add(new LayerSource(resolvedLayer, layers.Count));
                }
            }
        }

        return layers;
    }

    private static Direction Facing(ReplicaEntity entity) =>
        entity.Position.Facing == Direction.None ? Direction.Down : entity.Position.Facing;

    private readonly record struct LayerSource(LookLayer Layer, int Sequence);
}
