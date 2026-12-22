using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Editors.Modules.Tilesets;

/// <summary>The kind of document that references an asset.</summary>
public enum AssetUsageKind
{
    /// <summary>A map asset palette entry.</summary>
    MapPalette = 0,

    /// <summary>The ambient music of a map.</summary>
    MapMusic = 1,

    /// <summary>The fog overlay texture of a map.</summary>
    MapFog = 2,

    /// <summary>The texture atlas of a tileset.</summary>
    TilesetTexture = 3,

    /// <summary>The icon of an item.</summary>
    ItemIcon = 4,

    /// <summary>The sprite of an NPC.</summary>
    NpcSprite = 5,

    /// <summary>The male sprite of a class.</summary>
    ClassSprite = 6,

    /// <summary>The female sprite of a class.</summary>
    ClassFemaleSprite = 7,
}

/// <summary>One document reference to one asset.</summary>
/// <param name="Asset">The referenced asset.</param>
/// <param name="Kind">The reference kind.</param>
/// <param name="Path">The referencing document.</param>
/// <param name="Description">A human-readable detail.</param>
public sealed record AssetUsage(AssetId Asset, AssetUsageKind Kind, DocumentPath Path, string Description);

/// <summary>
/// An immutable index of which draft documents reference which assets.
/// </summary>
/// <remarks>
/// <para>
/// The scan reads the draft snapshot, never the live catalogs, so it describes exactly the content the
/// author is about to publish. It covers the typed reference sites the schema has today: map palettes and
/// environment, tileset textures, item icons, NPC sprites, and class sprites.
/// </para>
/// <para>
/// UI documents are opaque payload bytes in the workspace model, so their asset references cannot be
/// discovered until W9-D introduces a typed HUD document. The index therefore cannot claim a HUD
/// reference; the lane report records that gap instead of guessing at encoded bytes.
/// </para>
/// </remarks>
public sealed class AssetUsageIndex
{
    private readonly ImmutableDictionary<AssetId, ImmutableArray<AssetUsage>> _byAsset;

    private AssetUsageIndex(ImmutableArray<AssetUsage> all)
    {
        All = all;
        var builder = ImmutableDictionary.CreateBuilder<AssetId, ImmutableArray<AssetUsage>>();
        foreach (var group in all.GroupBy(static usage => usage.Asset))
        {
            builder.Add(group.Key, [.. group]);
        }

        _byAsset = builder.ToImmutable();
    }

    /// <summary>Every reference in stable asset, document, and kind order.</summary>
    public ImmutableArray<AssetUsage> All { get; }

    /// <summary>Scans a draft snapshot.</summary>
    /// <param name="snapshot">The draft snapshot to scan.</param>
    /// <returns>The usage index.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is <see langword="null"/>.</exception>
    public static AssetUsageIndex Build(ContentSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var usages = ImmutableArray.CreateBuilder<AssetUsage>();
        ScanDefinitions(snapshot.Definitions, usages);
        ScanMaps(snapshot.Maps, usages);

        return new AssetUsageIndex(usages
            .ToImmutable()
            .Sort(static (left, right) =>
            {
                var result = left.Asset.CompareTo(right.Asset);
                if (result != 0)
                {
                    return result;
                }

                result = left.Path.CompareTo(right.Path);
                return result != 0 ? result : left.Kind.CompareTo(right.Kind);
            }));
    }

    /// <summary>Returns the references to one asset, in stable order.</summary>
    /// <param name="asset">The asset identity.</param>
    /// <returns>The references, or an empty array when nothing references the asset.</returns>
    public ImmutableArray<AssetUsage> UsageFor(AssetId asset) =>
        _byAsset.TryGetValue(asset, out var usages) ? usages : [];

    /// <summary>Returns <see langword="true"/> when at least one document references the asset.</summary>
    /// <param name="asset">The asset identity.</param>
    public bool IsReferenced(AssetId asset) => _byAsset.ContainsKey(asset);

    private static void ScanDefinitions(DefinitionSet definitions, ImmutableArray<AssetUsage>.Builder usages)
    {
        foreach (var item in definitions.Items.Items)
        {
            Add(usages, item.Icon, AssetUsageKind.ItemIcon, DocumentPath.Definition(item.Id), "Item icon");
        }

        foreach (var npc in definitions.Npcs.Items)
        {
            Add(usages, npc.Sprite, AssetUsageKind.NpcSprite, DocumentPath.Definition(npc.Id), "NPC sprite");
        }

        foreach (var archetype in definitions.Classes.Items)
        {
            Add(
                usages,
                archetype.Sprite,
                AssetUsageKind.ClassSprite,
                DocumentPath.Definition(archetype.Id),
                "Class sprite");

            if (archetype.FemaleSprite is { IsEmpty: false } female)
            {
                Add(
                    usages,
                    female,
                    AssetUsageKind.ClassFemaleSprite,
                    DocumentPath.Definition(archetype.Id),
                    "Class female sprite");
            }
        }

        foreach (var tileset in definitions.Tilesets.Items)
        {
            Add(
                usages,
                tileset.Texture,
                AssetUsageKind.TilesetTexture,
                DocumentPath.Definition(tileset.Id),
                "Tileset texture");
        }
    }

    private static void ScanMaps(MapCatalog maps, ImmutableArray<AssetUsage>.Builder usages)
    {
        foreach (var map in maps.Items.OrderBy(static map => map.Definition.Id))
        {
            MapDefinition definition = map.Definition;
            for (var index = 0; index < definition.AssetPalette.Length; index++)
            {
                Add(
                    usages,
                    definition.AssetPalette[index],
                    AssetUsageKind.MapPalette,
                    DocumentPath.Map(definition.Id),
                    FormattableString.Invariant($"Map palette slot {index}"));
            }

            if (definition.Environment.Music is { IsEmpty: false } music)
            {
                Add(usages, music, AssetUsageKind.MapMusic, DocumentPath.Map(definition.Id), "Map music");
            }

            if (definition.Environment.FogTexture is { IsEmpty: false } fog)
            {
                Add(usages, fog, AssetUsageKind.MapFog, DocumentPath.Map(definition.Id), "Map fog texture");
            }
        }
    }

    private static void Add(
        ImmutableArray<AssetUsage>.Builder usages,
        AssetId asset,
        AssetUsageKind kind,
        DocumentPath path,
        string description)
    {
        if (asset.IsEmpty)
        {
            return;
        }

        usages.Add(new AssetUsage(asset, kind, path, description));
    }
}

/// <summary>The outcome of an asset removal policy check.</summary>
/// <param name="CanRemove">Whether the manifest may drop the asset now.</param>
/// <param name="IsReferenced">Whether a draft document references the asset.</param>
/// <param name="Message">The explanation shown to the author.</param>
public sealed record AssetRemovalDecision(bool CanRemove, bool IsReferenced, string Message);

/// <summary>
/// The asset removal policy.
/// </summary>
/// <remarks>
/// <para>
/// A referenced asset is never removable: the map palettes, definitions, and environment settings that
/// name it would be left dangling. The policy returns the exact referencing documents so the author can
/// fix them first.
/// </para>
/// <para>
/// The asset manifest itself is not part of the W2-G workspace edit vocabulary, so even an unreferenced
/// asset cannot be removed yet. The policy reports that gap explicitly instead of pretending the asset
/// was deleted; the lane report records it as a required W2-G amendment.
/// </para>
/// </remarks>
public static class AssetRemovalPolicy
{
    /// <summary>Maximum number of referencing documents named in the message.</summary>
    public const int MaximumNamedReferences = 5;

    /// <summary>Evaluates whether an asset may be removed from the manifest.</summary>
    /// <param name="asset">The asset identity.</param>
    /// <param name="index">The draft usage index.</param>
    /// <returns>The policy decision.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="index"/> is <see langword="null"/>.</exception>
    public static AssetRemovalDecision Evaluate(AssetId asset, AssetUsageIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);

        if (asset.IsEmpty)
        {
            return new AssetRemovalDecision(
                false,
                false,
                "An empty asset identity is not a removable manifest entry.");
        }

        var usages = index.UsageFor(asset);
        if (usages.Length == 0)
        {
            return new AssetRemovalDecision(
                false,
                false,
                "No draft document references this asset. The asset manifest has no workspace edit type yet (W2-G gap), so the entry stays read-only until that edit is added.");
        }

        var names = usages
            .Select(static usage => FormattableString.Invariant($"{usage.Path} ({usage.Description})"))
            .Take(MaximumNamedReferences)
            .ToArray();
        var remainder = usages.Length - names.Length;
        var detail = remainder > 0
            ? FormattableString.Invariant($"{string.Join(", ", names)}, and {remainder} more")
            : string.Join(", ", names);

        return new AssetRemovalDecision(
            false,
            true,
            FormattableString.Invariant(
                $"The asset is referenced by {usages.Length} document(s): {detail}. Removing a referenced asset is blocked; update those references first."));
    }
}
