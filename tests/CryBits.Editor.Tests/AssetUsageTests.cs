using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Usage;

namespace CryBits.Editor.Tests;

/// <summary>
/// The asset usage scan and the removal policy: which documents reference an asset and when removal is
/// refused.
/// </summary>
public sealed class AssetUsageTests
{
    [Fact]
    public void Build_FindsEveryTypedReferenceSite()
    {
        var index = AssetUsageIndex.Build(WithEnvironment());

        var textureUsages = index.UsageFor(EditorTestData.TextureId);
        Assert.Contains(textureUsages, usage =>
            usage.Kind == "map" && usage.Field.StartsWith("assetPalette", StringComparison.Ordinal)
        );
        Assert.Contains(textureUsages, usage => usage.Kind == "tileset" && usage.Field == "texture");
        Assert.Contains(textureUsages, usage => usage.Kind == "class" && usage.Field == "sprite");
        Assert.Contains(textureUsages, usage =>
            usage.Path == Content.Pipeline.Workspace.Documents.DocumentPath.Definition(EditorTestData.TilesetId)
        );

        var iconUsages = index.UsageFor(EditorTestData.IconId);
        Assert.Contains(iconUsages, usage => usage.Kind == "item" && usage.Field == "icon");
        Assert.Contains(iconUsages, usage => usage.Kind == "npc" && usage.Field == "sprite");
        Assert.Contains(iconUsages, usage => usage.Kind == "map" && usage.Field == "environment.music");
        Assert.Contains(iconUsages, usage => usage.Kind == "map" && usage.Field == "environment.fogTexture");
    }

    [Fact]
    public void Removal_BlocksAReferencedAssetAndNamesTheDocuments()
    {
        var index = AssetUsageIndex.Build(WithEnvironment());

        var decision = AssetRemovalPolicy.Evaluate(EditorTestData.TextureId, index);

        Assert.False(decision.CanRemove);
        Assert.True(decision.IsReferenced);
        Assert.Contains("referenced", decision.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("map/", decision.Message, StringComparison.Ordinal);
        Assert.Contains("tileset/", decision.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Removal_NamesWhatUsesTheAssetWhenToldHow()
    {
        var index = AssetUsageIndex.Build(WithEnvironment());

        var decision = AssetRemovalPolicy.Evaluate(EditorTestData.TextureId, index, static usage => "Meadow");

        Assert.Contains("Meadow", decision.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("map/", decision.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Removal_AllowsAnUnreferencedAsset()
    {
        var index = AssetUsageIndex.Build(EditorTestData.DefinitionBase());
        var orphan = new AssetId(Guid.Parse("99999999-0000-0000-0000-000000000009"));

        var decision = AssetRemovalPolicy.Evaluate(orphan, index);

        Assert.True(decision.CanRemove);
        Assert.False(decision.IsReferenced);
    }

    [Fact]
    public void Index_IsStableAndSortedByAssetThenDocument()
    {
        var first = AssetUsageIndex.Build(WithEnvironment());
        var second = AssetUsageIndex.Build(WithEnvironment());

        Assert.Equal(first.All.Length, second.All.Length);
        Assert.Equal(
            first.All.Select(static usage => (usage.Asset, usage.Path, usage.Kind)),
            second.All.Select(static usage => (usage.Asset, usage.Path, usage.Kind))
        );

        var sorted = first
            .All.OrderBy(static usage => usage.Asset)
            .ThenBy(static usage => usage.Path)
            .ThenBy(static usage => usage.Kind)
            .ToArray();
        Assert.Equal(sorted, first.All.ToArray());
    }

    private static ContentSnapshot WithEnvironment()
    {
        var snapshot = EditorTestData.DefinitionBase();
        var map = snapshot.Maps.Items.Single();
        var definition = map.Definition with
        {
            Environment = new MapEnvironment(EditorTestData.IconId, Darkness: 0, Weather: null, EditorTestData.IconId),
        };
        var maps = new MapCatalog([new MapContent(definition, [])]);

        return new ContentSnapshot(
            snapshot.Revision,
            snapshot.SchemaVersion,
            snapshot.Definitions,
            maps,
            snapshot.Assets,
            GameRules.Default,
            snapshot.Localization
        );
    }
}
