using CryBits.Content.Assets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Math;

namespace CryBits.Content.Validation;

/// <summary>Reference rules for map definitions and chunk layers.</summary>
internal static class MapReferenceValidationRules
{
    internal static void ValidateMap(ValidationContext context, MapContent map)
    {
        var definition = map.Definition;
        var source = ValidationSources.Map(definition.Id);

        ValidateChunkLayers(context, map);

        if (MapLayer.Problem(definition.Layers) is { } layerProblem)
        {
            context.Error(ValidationCodes.InvalidMapLayers, layerProblem, ValidationSources.Map(definition.Id));
        }

        if (definition.AssetPalette is not [{ IsEmpty: true }, ..])
        {
            context.Error(
                ValidationCodes.InvalidPaletteSlotZero,
                "Slot 0 of a map palette is the empty, see-through cell.",
                ValidationSources.Map(definition.Id)
            );
        }

        foreach (var asset in definition.AssetPalette)
        {
            // An empty palette slot is the model's "nothing here" cell, not a broken reference.
            if (!asset.IsEmpty)
            {
                ReferenceRules.ValidateAsset(context, asset, source, "asset palette entry");
            }
        }

        if (definition.Environment.Music is { } music)
        {
            ReferenceRules.ValidateAsset(context, music, source, "music");
        }

        if (definition.Environment.FogTexture is { } fog)
        {
            ReferenceRules.ValidateAsset(context, fog, source, "fog texture");
        }

        if (definition.Environment.AmbientSound is { } ambient)
        {
            ReferenceRules.ValidateAsset(context, ambient, source, "ambient sound");
        }

        if (definition.Environment.StepSound is { } step)
        {
            ReferenceRules.ValidateAsset(context, step, source, "step sound");
        }

        if (definition.Minimap.Picture is { } minimapPicture)
        {
            ReferenceRules.ValidateAsset(context, minimapPicture, source, "minimap picture");
            if (context.Assets.TryGet(minimapPicture, out var minimapAsset) && minimapAsset.Kind != AssetKind.Texture)
            {
                context.Error(
                    ValidationCodes.InvalidDescriptor,
                    FormattableString.Invariant(
                        $"The minimap picture asset '{minimapPicture.Value:D}' must be a texture."
                    ),
                    source
                );
            }
        }

        if (definition.Environment.Weather is { } weather && !context.Definitions.Weathers.TryGet(weather, out _))
        {
            context.Error(ValidationCodes.InvalidDefinition, "The map names a weather that does not exist.", source);
        }

        foreach (var placement in definition.Npcs)
        {
            foreach (var other in placement.Others)
            {
                if (!context.TryGetNpc(other.Npc, out _))
                {
                    context.Error(
                        ValidationCodes.MissingNpc,
                        FormattableString.Invariant(
                            $"The NPC placement references the NPC '{other.Npc.Value:D}', which does not exist in the NPC catalog."
                        ),
                        ValidationSources.NpcPlacement(definition.Id, placement.Position)
                    );
                }
            }

            if (!context.TryGetNpc(placement.Npc, out _))
            {
                context.Error(
                    ValidationCodes.MissingNpc,
                    FormattableString.Invariant(
                        $"The NPC placement references the NPC '{placement.Npc.Value:D}', which does not exist in the NPC catalog."
                    ),
                    ValidationSources.NpcPlacement(definition.Id, placement.Position)
                );
            }
        }

        if (definition.Death.Respawn is { } respawn && !context.TryGetMap(respawn.Map, out _))
        {
            context.Error(
                ValidationCodes.MissingMap,
                FormattableString.Invariant(
                    $"The respawn map '{respawn.Map.Value:D}' does not exist in the map catalog."
                ),
                ValidationSources.Map(definition.Id)
            );
        }

        foreach (var warp in definition.Warps)
        {
            if (!context.TryGetMap(warp.Target.Map, out _))
            {
                context.Error(
                    ValidationCodes.MissingMap,
                    FormattableString.Invariant(
                        $"The warp destination map '{warp.Target.Map.Value:D}' does not exist in the map catalog."
                    ),
                    ValidationSources.Warp(definition.Id, warp.From)
                );
            }
        }
    }

    /// <summary>Validates every tile asset index against the map's map-scoped palette.</summary>
    /// <remarks>
    /// An index addresses the palette, not the asset catalog directly (ADR-025). Empty layers carry
    /// no tiles and are skipped. Each distinct out-of-range index is reported once per layer, so a
    /// uniformly broken layer produces one pointer instead of 1024 identical diagnostics.
    /// </remarks>
    private static void ValidateChunkLayers(ValidationContext context, MapContent map)
    {
        var definition = map.Definition;
        var paletteLength = definition.AssetPaletteLength;

        foreach (var coord in MapIteration.SortedChunkCoordinates(map))
        {
            foreach (var (id, tiles) in map.Chunks[coord].Tiles)
            {
                if (definition.FindLayer(id) is { } layer)
                {
                    ValidateLayer(context, map, coord, tiles, layer.Name, paletteLength);
                }
                else
                {
                    context.Error(
                        ValidationCodes.InvalidMapLayers,
                        FormattableString.Invariant($"Tiles are painted on layer {id}, which the map does not have."),
                        ValidationSources.Chunk(definition.Id, coord)
                    );
                }
            }
        }
    }

    private static void ValidateLayer(
        ValidationContext context,
        MapContent map,
        ChunkCoord coord,
        TileLayer layer,
        string layerName,
        int paletteLength
    )
    {
        var source = ValidationSources.Chunk(map.Definition.Id, coord);
        var reported = new HashSet<ushort>();

        foreach (var index in layer.AssetIndex)
        {
            if (map.Definition.IsValidAssetIndex(index) || !reported.Add(index))
            {
                continue;
            }

            context.Error(
                ValidationCodes.InvalidPaletteIndex,
                FormattableString.Invariant(
                    $"The '{layerName}' layer asset index {index} is outside the {paletteLength}-entry map asset palette."
                ),
                source
            );
        }
    }
}
