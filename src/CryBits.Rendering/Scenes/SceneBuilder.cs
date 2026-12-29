using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Views;

namespace CryBits.Rendering.Scenes;

/// <summary>
/// Composes map chunks and replicated entities into one deterministic draw list.
/// </summary>
/// <remarks>
/// <para>
/// The frame order is fixed: the map ground layer, ground entities, characters, the map fringe layer,
/// then caller-supplied overlays. Each map layer is made of cached per-chunk lists, so a frame only
/// walks the chunks the camera can see and never rebuilds tile sprites.
/// </para>
/// <para>
/// Overlays are appended verbatim, structural commands included. A screen-space overlay can therefore
/// switch to an identity camera or add a clip after the world pass and affect only the commands that
/// follow it; it never changes the transform of the map or entity draws that were already emitted.
/// </para>
/// <para>
/// Entities are sorted by layer, then by world Y, then by durable <see cref="EntityKey"/>. The key
/// tiebreaker is what makes two entities standing on the same coordinate draw in the same order on
/// every run and every host, instead of depending on dictionary order or wire aliases.
/// </para>
/// <para>
/// The builder never reads the simulation, the protocol, or a clock. It consumes the presentation
/// replica and an optional placement function, so interpolation policy stays in the presentation layer
/// while the renderer stays a pure function of its inputs.
/// </para>
/// </remarks>
public sealed class SceneBuilder
{
    private readonly MapSceneBuilder _maps;
    private readonly AssetCatalog _assets;
    private readonly DefinitionSet? _definitions;

    /// <summary>Creates a scene builder.</summary>
    /// <param name="maps">The chunk cache to read static geometry from.</param>
    /// <param name="assets">The asset catalog used to resolve entity sprite dimensions.</param>
    /// <param name="definitions">
    /// The content definitions used to compose character looks and visible equipment, or
    /// <see langword="null"/> to draw the replicated appearance sprite only.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="maps"/> or <paramref name="assets"/> is <see langword="null"/>.
    /// </exception>
    public SceneBuilder(MapSceneBuilder maps, AssetCatalog assets, DefinitionSet? definitions = null)
    {
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(assets);

        _maps = maps;
        _assets = assets;
        _definitions = definitions;
    }

    /// <summary>Builds one frame.</summary>
    /// <param name="request">The frame inputs.</param>
    /// <returns>The composed, immutable frame.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="request"/> or its map is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">The request carries an uninitialized camera.</exception>
    public SceneFrame Build(SceneBuildRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Map);
        ValidateCamera(request.Camera);

        var builder = new DrawListBuilder();
        builder.Add(new SetCamera(request.Camera));

        var visible = request.Camera.VisibleWorld;
        var chunks = CollectChunks(request, visible);

        for (var index = 0; index < chunks.Count; index++)
        {
            builder.AddRange(StaticLayer(chunks[index], SceneLayers.Ground));
            AddAnimatedTiles(builder, request, chunks[index], SceneLayers.Ground);
        }

        AddEntities(builder, request, visible);

        for (var index = 0; index < chunks.Count; index++)
        {
            builder.AddRange(StaticLayer(chunks[index], SceneLayers.Fringe));
            AddAnimatedTiles(builder, request, chunks[index], SceneLayers.Fringe);
        }

        if (request.Overlays is { } overlays)
        {
            builder.AddRange(overlays);
        }

        return new SceneFrame(builder.Build(), request.Camera, request.Revision, chunks.Count);
    }

    /// <summary>Rejects a default or zero-sized camera before it reaches a backend.</summary>
    /// <param name="camera">The camera to validate.</param>
    /// <exception cref="ArgumentException">The camera has a non-positive zoom or viewport.</exception>
    private static void ValidateCamera(CameraView camera)
    {
        if (
            camera.ZoomNumerator <= 0
            || camera.ZoomDenominator <= 0
            || camera.ViewportWidth <= 0
            || camera.ViewportHeight <= 0
        )
        {
            throw new ArgumentException(
                "The scene camera must have a positive zoom and viewport; the default CameraView is not renderable.",
                nameof(camera)
            );
        }
    }

    /// <summary>Collects the visible chunk lists in manifest order.</summary>
    /// <param name="request">The frame inputs.</param>
    /// <param name="visible">The visible world rectangle.</param>
    /// <returns>The chunk draw lists that contribute to the frame.</returns>
    private List<MapChunkDrawList> CollectChunks(SceneBuildRequest request, WorldBounds visible)
    {
        var chunks = new List<MapChunkDrawList>(request.Map.Definition.Chunks.Count);
        foreach (var entry in request.Map.Definition.Chunks.All)
        {
            if (request.CullChunks && !IsVisible(entry.Coord, visible))
            {
                continue;
            }

            chunks.Add(_maps.GetChunk(request.Map, request.Revision, entry.Coord));
        }

        return chunks;
    }

    /// <summary>Gets the static commands of one chunk layer for this frame.</summary>
    /// <param name="chunk">The cached chunk templates.</param>
    /// <param name="layer">The map layer to read.</param>
    /// <returns>
    /// The layer list without animated tiles. When that list is empty and the layer has no animated
    /// tiles, the full layer list is used so a hand-built chunk with default init properties still
    /// draws its tiles.
    /// </returns>
    private static DrawList StaticLayer(MapChunkDrawList chunk, int layer)
    {
        var withoutAnimated = layer == SceneLayers.Ground ? chunk.GroundWithoutAnimated : chunk.FringeWithoutAnimated;
        if (!withoutAnimated.IsEmpty)
        {
            return withoutAnimated;
        }

        foreach (var tile in chunk.AnimatedTiles)
        {
            if (tile.Layer == layer)
            {
                return withoutAnimated;
            }
        }

        return layer == SceneLayers.Ground ? chunk.Ground : chunk.Fringe;
    }

    /// <summary>Adds the current frame of each animated tile on one layer.</summary>
    /// <param name="builder">The destination builder.</param>
    /// <param name="request">The frame inputs, including the shared animation tick.</param>
    /// <param name="chunk">The cached chunk templates.</param>
    /// <param name="layer">The render layer to add.</param>
    private void AddAnimatedTiles(DrawListBuilder builder, SceneBuildRequest request, MapChunkDrawList chunk, int layer)
    {
        foreach (var tile in chunk.AnimatedTiles)
        {
            if (
                tile.Layer != layer
                || !_assets.TryGet(tile.Asset, out var descriptor)
                || AnimationFrameResolver.Resolve(descriptor, request.AnimationTick) is not { } source
            )
            {
                continue;
            }

            builder.Add(
                new DrawSprite(tile.Asset, tile.Destination, source, tile.Layer, tile.YSort, Rgba.White, tile.Flip)
            );
        }
    }

    /// <summary>Adds ground entities and characters in deterministic layer/Y/key order.</summary>
    /// <param name="builder">The destination builder.</param>
    /// <param name="request">The frame inputs.</param>
    /// <param name="visible">The visible world rectangle.</param>
    private void AddEntities(DrawListBuilder builder, SceneBuildRequest request, WorldBounds visible)
    {
        var present = request.Actors ?? Enumerable.Empty<IRenderActor>();
        if (request.Hidden is { } hidden)
        {
            present = present.Where(entity => !hidden(entity));
        }

        if (request.Puppets is { } puppets)
        {
            present = present.Concat(puppets);
        }

        var worldUnitsPerPixel = Math.Max(1, _maps.ToWorldUnits(1));
        var draws = new List<EntityDraw>(request.Actors?.Count ?? 0);
        foreach (var entity in present)
        {
            var cue = request.AnimationCue?.Invoke(entity);

            // A slain creature stays in the snapshot until it respawns, but it is only visible while
            // its death clip plays; players keep their death frame.
            var corpse = entity.Kind == EntityKind.Npc && entity.IsDead;
            if (
                corpse
                && (
                    cue is not { Animation: CharacterAnimation.Death } deathCue
                    || !_assets.TryGet(entity.Appearance.Sprite, out var deathSheet)
                    || !CharacterAnimationSelector.IsCueActive(deathSheet, deathCue, request.AnimationTick)
                )
            )
            {
                continue;
            }

            if (!entity.Appearance.HasSprite)
            {
                continue;
            }

            var position = request.Placement is null ? entity.Position.World : request.Placement(entity);

            var layer =
                (request.Floor?.Invoke(entity) ?? entity.Position.Floor) != 0 ? SceneLayers.RaisedCharacters
                : entity.Kind is EntityKind.GroundItem or EntityKind.Effect ? SceneLayers.GroundEntities
                : SceneLayers.Characters;

            var layers = CharacterLookResolver.ResolveLayers(
                entity,
                _assets,
                _definitions,
                cue,
                request.AnimationTick,
                position,
                worldUnitsPerPixel
            );
            if (layers.Length == 0)
            {
                continue;
            }

            var tint = StatusTint(entity);
            var flash = request.Flash?.Invoke(entity) ?? 0;
            for (var index = 0; index < layers.Length; index++)
            {
                var resolved = layers[index];
                if (!Intersects(resolved.Destination, visible))
                {
                    continue;
                }

                draws.Add(
                    new EntityDraw(
                        layer,
                        position.Y,
                        entity.Key,
                        resolved.Sheet,
                        resolved.Destination,
                        resolved.Source,
                        Multiply(resolved.Tint, tint),
                        index,
                        resolved.Mirrored,
                        flash
                    )
                );
            }
        }

        if (draws.Count == 0)
        {
            return;
        }

        EntityDraw[] ordered = [.. draws];
        Array.Sort(ordered, static (left, right) =>
        {
            var comparison = left.Layer.CompareTo(right.Layer);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = left.YSort.CompareTo(right.YSort);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = left.Key.CompareTo(right.Key);
            return comparison != 0 ? comparison : left.SubOrder.CompareTo(right.SubOrder);
        });

        foreach (var draw in ordered)
        {
            builder.Add(
                new DrawSprite(
                    draw.Asset,
                    draw.Destination,
                    draw.Source,
                    draw.Layer,
                    draw.YSort,
                    draw.Tint,
                    draw.Mirrored ? SpriteFlip.Horizontal : SpriteFlip.None
                )
            );

            // Adding the picture to itself again brightens the character, whatever its colours.
            if (draw.Flash > 0)
            {
                builder.Add(
                    new DrawSprite(
                        draw.Asset,
                        draw.Destination,
                        draw.Source,
                        draw.Layer,
                        draw.YSort,
                        new Rgba(255, 255, 255, draw.Flash),
                        draw.Mirrored ? SpriteFlip.Horizontal : SpriteFlip.None
                    )
                    {
                        Additive = true,
                    }
                );
            }
        }
    }

    // The colour of the first status that has one, at half strength so the character stays readable.
    private Rgba StatusTint(IRenderActor entity)
    {
        if (entity.StatusIds.IsDefaultOrEmpty)
        {
            return Rgba.White;
        }

        foreach (var statusId in entity.StatusIds)
        {
            if (
                _definitions is not null
                && _definitions.Get<StatusDefinition>().TryGet(statusId, out var definition)
                && definition.Tint is { } tint
            )
            {
                static byte Half(byte value) => (byte)((value + 255) / 2);
                return new Rgba(Half(tint.R), Half(tint.G), Half(tint.B), 255);
            }
        }

        return Rgba.White;
    }

    private static Rgba Multiply(Rgba one, Rgba other) =>
        other == Rgba.White
            ? one
            : new Rgba(
                (byte)(one.R * other.R / 255),
                (byte)(one.G * other.G / 255),
                (byte)(one.B * other.B / 255),
                one.A
            );

    /// <summary>Returns whether a chunk rectangle overlaps the visible world.</summary>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="visible">The visible world rectangle.</param>
    /// <returns><see langword="true"/> when any part of the chunk is visible.</returns>
    private static bool IsVisible(ChunkCoord coord, WorldBounds visible)
    {
        var chunk = WorldBounds.FromTiles(coord.ToTileRect());
        return chunk.X < visible.Right
            && visible.X < chunk.Right
            && chunk.Y < visible.Bottom
            && visible.Y < chunk.Bottom;
    }

    /// <summary>Returns whether a draw rectangle overlaps the visible world.</summary>
    /// <param name="rect">The draw rectangle.</param>
    /// <param name="visible">The visible world rectangle.</param>
    /// <returns><see langword="true"/> when any part of the rectangle is visible.</returns>
    private static bool Intersects(RectF rect, WorldBounds visible) =>
        rect.X < visible.Right && visible.X < rect.Right && rect.Y < visible.Bottom && visible.Y < rect.Bottom;

    /// <summary>One sorted entity sprite.</summary>
    /// <param name="Layer">The render layer.</param>
    /// <param name="YSort">The world Y used for the sort.</param>
    /// <param name="Key">The durable identity used as the final tiebreaker.</param>
    /// <param name="Asset">The sprite asset.</param>
    /// <param name="Destination">The destination rectangle in draw-list space.</param>
    /// <param name="Source">The frame of a character sheet, or the whole image.</param>
    /// <param name="Flash">How strongly it flashes white.</param>
    /// <param name="Tint">The colour multiplied into the layer.</param>
    /// <param name="SubOrder">The layer order within one entity, breaking ties after the key.</param>
    /// <param name="Mirrored">Whether the picture is flipped left to right.</param>
    private readonly record struct EntityDraw(
        int Layer,
        int YSort,
        EntityKey Key,
        AssetId Asset,
        RectF Destination,
        RectF? Source,
        Rgba Tint,
        int SubOrder,
        bool Mirrored,
        byte Flash = 0
    );
}
