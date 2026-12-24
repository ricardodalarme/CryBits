using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Authoring;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Maps;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Validation;

/// <summary>The snapshot and compiled maps produced by one compile pass.</summary>
/// <param name="Snapshot">The immutable snapshot handed to content validation.</param>
/// <param name="Maps">The compiled maps with their encoded chunk payloads.</param>
internal sealed record SnapshotCompilation(
    ContentSnapshot Snapshot,
    ImmutableArray<CompiledMap> Maps);

/// <summary>
/// Builds the immutable <see cref="ContentSnapshot"/> the validator and the bundle writers consume.
/// </summary>
/// <remarks>
/// <para>
/// The factory is where authoring fragments become a published catalog: definitions are deduplicated
/// by typed identity, maps are compiled and deduplicated by map identity, and the asset catalog is
/// assembled from the compiled descriptors. A duplicate identity is reported with its typed source and
/// the first occurrence wins, because the catalogs themselves reject duplicates.
/// </para>
/// <para>
/// Nothing here invents a revision or a schema version: both are supplied by the caller, which owns
/// publication identity.
/// </para>
/// </remarks>
internal static class ContentSnapshotFactory
{
    /// <summary>Builds the snapshot.</summary>
    /// <param name="authoring">The loaded authoring workspace.</param>
    /// <param name="assets">The compiled asset descriptors.</param>
    /// <param name="revision">The publication revision.</param>
    /// <param name="schemaVersion">The content schema version.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The snapshot, or <see langword="null"/> when it cannot be constructed.</returns>
    internal static SnapshotCompilation? Build(
        LoadedAuthoring authoring,
        ImmutableArray<AssetDescriptor> assets,
        ContentRevision revision,
        ContentSchemaVersion schemaVersion,
        CompileDiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(authoring);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var classes = BuildCatalog(authoring.Classes, "class", diagnostics);
        var items = BuildCatalog(authoring.Items, "item", diagnostics);
        var npcs = BuildCatalog(authoring.Npcs, "npc", diagnostics);
        var shops = BuildCatalog(authoring.Shops, "shop", diagnostics);
        var tilesets = BuildCatalog(authoring.Tilesets, "tileset", diagnostics);

        var maps = new List<CompiledMap>(authoring.Maps.Length);
        var mapIds = new HashSet<MapId>();
        foreach (var draft in authoring.Maps)
        {
            var compiled = MapCompiler.Compile(draft, diagnostics);
            if (compiled is null)
            {
                continue;
            }

            if (!mapIds.Add(compiled.Content.Definition.Id))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.DuplicateId,
                    FormattableString.Invariant(
                        $"The map identity '{compiled.Content.Definition.Id.Value:D}' is authored twice."),
                    CompileSources.Map(compiled.Content.Definition.Id.Value),
                    "Keep one map document per map identity.");
                continue;
            }

            maps.Add(compiled);
        }

        try
        {
            var snapshot = new ContentSnapshot(
                revision,
                schemaVersion,
                new DefinitionSet(classes, items, npcs, shops, tilesets)
                {
                    Dialogues = BuildCatalog(authoring.Dialogues, "dialogue", diagnostics),
                    Quests = BuildCatalog(authoring.Quests, "quest", diagnostics),
                    Stats = BuildCatalog(authoring.Stats, "stat", diagnostics),
                    Vitals = BuildCatalog(authoring.Vitals, "vital", diagnostics),
                    EquipmentSlots = BuildCatalog(authoring.EquipmentSlots, "equipment slot", diagnostics),
                    ItemCategories = BuildCatalog(authoring.ItemCategories, "item category", diagnostics),
                    DamageTypes = BuildCatalog(authoring.DamageTypes, "damage type", diagnostics),
                    Rarities = BuildCatalog(authoring.Rarities, "rarity", diagnostics),
                    Weathers = BuildCatalog(authoring.Weathers, "weather", diagnostics),
                    Variables = BuildCatalog(authoring.Variables, "variable", diagnostics),
                    Statuses = BuildCatalog(authoring.Statuses, "status", diagnostics),
                    Spells = BuildCatalog(authoring.Spells, "spell", diagnostics),
                    LootTables = BuildCatalog(authoring.LootTables, "loot table", diagnostics),
                    VisualEffects = BuildCatalog(authoring.VisualEffects, "visual effect", diagnostics),
                    Events = BuildCatalog(authoring.Events, "event", diagnostics),
                },
                new MapCatalog(maps.Select(static map => map.Content)),
                new AssetCatalog(assets),
                authoring.Rules,
                authoring.Localization);

            return new SnapshotCompilation(snapshot, [.. maps]);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidDocument,
                "The content snapshot cannot be constructed.",
                CompileSources.Document("definitions"),
                "Correct the duplicate or empty identity and recompile.");
            return null;
        }
    }

    /// <summary>Deduplicates a definition list and builds its catalog.</summary>
    private static DefinitionCatalog<T> BuildCatalog<T>(
        ImmutableArray<T> definitions,
        string kind,
        CompileDiagnosticBag diagnostics)
        where T : Definition<T>
    {
        if (definitions.IsDefaultOrEmpty)
        {
            return DefinitionCatalog<T>.Empty;
        }

        var unique = new List<T>(definitions.Length);
        var seen = new HashSet<ContentId<T>>(definitions.Length);
        foreach (var definition in definitions)
        {
            if (!seen.Add(definition.Id))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.DuplicateId,
                    FormattableString.Invariant(
                        $"Two {kind} definitions share the identity '{definition.Id.Value:D}'."),
                    $"{kind}/{definition.Id.Value:D}",
                    "Keep one definition per identity.");
                continue;
            }

            unique.Add(definition);
        }

        return new DefinitionCatalog<T>(unique);
    }
}
