using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editors.Modules.Tilesets;
using System.Collections.Immutable;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The asset usage scan and the removal policy: which documents reference an asset and when removal is
/// refused.
/// </summary>
public sealed class AssetUsageTests
{
    [Fact]
    public void Build_FindsEveryTypedReferenceSite()
    {
        AssetUsageIndex index = AssetUsageIndex.Build(WithEnvironment());

        var textureUsages = index.UsageFor(EditorTestData.TextureId);
        Assert.Contains(textureUsages, usage => usage.Kind == AssetUsageKind.MapPalette);
        Assert.Contains(textureUsages, usage => usage.Kind == AssetUsageKind.TilesetTexture);
        Assert.Contains(textureUsages, usage => usage.Kind == AssetUsageKind.ClassSprite);
        Assert.Contains(
            textureUsages,
            usage => usage.Path == CryBits.Content.Pipeline.Workspace.Documents.DocumentPath.Definition(EditorTestData.TilesetId));

        var iconUsages = index.UsageFor(EditorTestData.IconId);
        Assert.Contains(iconUsages, usage => usage.Kind == AssetUsageKind.ItemIcon);
        Assert.Contains(iconUsages, usage => usage.Kind == AssetUsageKind.NpcSprite);
        Assert.Contains(iconUsages, usage => usage.Kind == AssetUsageKind.MapMusic);
        Assert.Contains(iconUsages, usage => usage.Kind == AssetUsageKind.MapFog);
    }

    [Fact]
    public void Removal_BlocksAReferencedAssetAndNamesTheDocuments()
    {
        AssetUsageIndex index = AssetUsageIndex.Build(WithEnvironment());

        AssetRemovalDecision decision = AssetRemovalPolicy.Evaluate(EditorTestData.TextureId, index);

        Assert.False(decision.CanRemove);
        Assert.True(decision.IsReferenced);
        Assert.Contains("referenced", decision.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("map/", decision.Message, StringComparison.Ordinal);
        Assert.Contains("tileset/", decision.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Removal_ReportsTheManifestGapForAnUnreferencedAsset()
    {
        AssetUsageIndex index = AssetUsageIndex.Build(EditorTestData.DefinitionBase());
        var orphan = new AssetId(Guid.Parse("99999999-0000-0000-0000-000000000009"));

        AssetRemovalDecision decision = AssetRemovalPolicy.Evaluate(orphan, index);

        Assert.False(decision.CanRemove);
        Assert.False(decision.IsReferenced);
        Assert.Contains("W2-G", decision.Message, StringComparison.Ordinal);
        Assert.Contains("read-only", decision.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Index_IsStableAndSortedByAssetThenDocument()
    {
        AssetUsageIndex first = AssetUsageIndex.Build(WithEnvironment());
        AssetUsageIndex second = AssetUsageIndex.Build(WithEnvironment());

        Assert.Equal(first.All.Length, second.All.Length);
        Assert.Equal(
            first.All.Select(static usage => (usage.Asset, usage.Path, usage.Kind)),
            second.All.Select(static usage => (usage.Asset, usage.Path, usage.Kind)));

        var sorted = first.All
            .OrderBy(static usage => usage.Asset)
            .ThenBy(static usage => usage.Path)
            .ThenBy(static usage => usage.Kind)
            .ToArray();
        Assert.Equal(sorted, first.All.ToArray());
    }

    private static ContentSnapshot WithEnvironment()
    {
        ContentSnapshot snapshot = EditorTestData.DefinitionBase();
        MapContent map = snapshot.Maps.Items.Single();
        var definition = map.Definition with
        {
            Environment = new MapEnvironment(
                EditorTestData.IconId,
                AmbientLight: 0,
                WeatherKind.None,
                EditorTestData.IconId),
        };
        var maps = new MapCatalog([new MapContent(definition, ImmutableDictionary<ChunkCoord, MapChunk>.Empty)]);

        return new ContentSnapshot(
            snapshot.Revision,
            snapshot.SchemaVersion,
            snapshot.Definitions,
            maps,
            snapshot.Assets,
            GameRules.Default,
            snapshot.Localization);
    }
}
