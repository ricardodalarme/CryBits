using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Content.Tests.Definitions;
using CryBits.Content.Tests.Maps;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Catalogs;

/// <summary>Verifies the immutable content snapshot.</summary>
public sealed class ContentSnapshotTests
{
    private static readonly ContentRevision Revision = new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));

    private static readonly LocalizationKey MapNameKey = new("map.test.name");

    private static readonly LocalizationKey ItemNameKey = new("item.potion.name");

    /// <summary>Construction preserves the revision, schema version, and every catalog reference.</summary>
    [Fact]
    public void Construction_preserves_the_revision_schema_version_and_catalogs()
    {
        var definitions = CreateDefinitions();
        var maps = CreateMaps();
        var assets = CreateAssets();
        var rules = GameRules.Default;
        var localization = CreateLocalization();

        var snapshot = new ContentSnapshot(
            Revision,
            ContentSchemaVersion.Current,
            definitions,
            maps,
            assets,
            rules,
            localization
        );

        Assert.Equal(Revision, snapshot.Revision);
        Assert.Equal(ContentSchemaVersion.Current, snapshot.SchemaVersion);
        Assert.Same(definitions, snapshot.Definitions);
        Assert.Same(maps, snapshot.Maps);
        Assert.Same(assets, snapshot.Assets);
        Assert.Equal(rules, snapshot.Rules);
        Assert.Same(localization, snapshot.Localization);
    }

    /// <summary>Every positive schema version is accepted, including a future one.</summary>
    [Fact]
    public void Construction_accepts_any_positive_schema_version()
    {
        var snapshot = CreateSnapshot(schemaVersion: new ContentSchemaVersion(ContentSchemaVersion.Current.Value + 1));

        Assert.Equal(ContentSchemaVersion.Current.Value + 1, snapshot.SchemaVersion.Value);

        var highest = CreateSnapshot(schemaVersion: new ContentSchemaVersion(int.MaxValue));
        Assert.Equal(int.MaxValue, highest.SchemaVersion.Value);
    }

    /// <summary>A null catalog argument is rejected.</summary>
    [Fact]
    public void Construction_rejects_null_catalogs()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new ContentSnapshot(
                Revision,
                ContentSchemaVersion.Current,
                null!,
                MapCatalog.Empty,
                AssetCatalog.Empty,
                GameRules.Default,
                LocalizationSet.Empty
            )
        );

        Assert.Throws<ArgumentNullException>(() =>
            new ContentSnapshot(
                Revision,
                ContentSchemaVersion.Current,
                DefinitionSet.Empty,
                null!,
                AssetCatalog.Empty,
                GameRules.Default,
                LocalizationSet.Empty
            )
        );

        Assert.Throws<ArgumentNullException>(() =>
            new ContentSnapshot(
                Revision,
                ContentSchemaVersion.Current,
                DefinitionSet.Empty,
                MapCatalog.Empty,
                null!,
                GameRules.Default,
                LocalizationSet.Empty
            )
        );

        Assert.Throws<ArgumentNullException>(() =>
            new ContentSnapshot(
                Revision,
                ContentSchemaVersion.Current,
                DefinitionSet.Empty,
                MapCatalog.Empty,
                AssetCatalog.Empty,
                GameRules.Default,
                null!
            )
        );
    }

    /// <summary>A non-positive schema version is rejected.</summary>
    [Fact]
    public void Construction_rejects_non_positive_schema_versions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateSnapshot(schemaVersion: new ContentSchemaVersion(0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateSnapshot(schemaVersion: new ContentSchemaVersion(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateSnapshot(schemaVersion: default(ContentSchemaVersion)));
    }

    /// <summary>The empty snapshot is usable, carries the current schema version, and has no content.</summary>
    [Fact]
    public void Empty_snapshot_is_usable_and_has_no_content()
    {
        var snapshot = ContentSnapshot.Empty;

        Assert.Equal(ContentRevision.Empty, snapshot.Revision);
        Assert.True(snapshot.Revision.IsEmpty);
        Assert.Equal(ContentSchemaVersion.Current, snapshot.SchemaVersion);

        Assert.Equal(0, snapshot.Definitions.Classes.Count);
        Assert.Equal(0, snapshot.Definitions.Items.Count);
        Assert.Equal(0, snapshot.Definitions.Npcs.Count);
        Assert.Equal(0, snapshot.Definitions.Shops.Count);
        Assert.Equal(0, snapshot.Definitions.Tilesets.Count);
        Assert.Equal(0, snapshot.Maps.Count);
        Assert.Equal(0, snapshot.Assets.Count);
        Assert.Empty(snapshot.Localization.Locales);

        Assert.Equal(GameRules.Default, snapshot.Rules);
        Assert.True(snapshot.Rules.IsInitialized);

        Assert.False(snapshot.Maps.TryGet(MapTestData.MapId, out var map));
        Assert.Null(map);
        Assert.Equal("map.test.name", snapshot.Localization.Get(MapNameKey));
    }

    /// <summary><see cref="ContentSnapshot.WithRevision"/> changes only the revision.</summary>
    [Fact]
    public void WithRevision_changes_only_the_revision()
    {
        var snapshot = CreateSnapshot();
        var nextRevision = new ContentRevision(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"));

        var updated = snapshot.WithRevision(nextRevision);

        Assert.NotSame(snapshot, updated);
        Assert.Equal(nextRevision, updated.Revision);
        Assert.Same(snapshot.Definitions, updated.Definitions);
        Assert.Same(snapshot.Maps, updated.Maps);
        Assert.Same(snapshot.Assets, updated.Assets);
        Assert.Equal(snapshot.Rules, updated.Rules);
        Assert.Same(snapshot.Localization, updated.Localization);
        Assert.Equal(snapshot.SchemaVersion, updated.SchemaVersion);

        Assert.Equal(Revision, snapshot.Revision);
    }

    /// <summary>Lookups through the snapshot match the underlying catalogs.</summary>
    [Fact]
    public void Lookups_through_the_snapshot_match_the_catalogs()
    {
        var item = DefinitionTestData.CreateItem();
        var map = MapTestData.CreateContent(MapTestData.MapId);
        var asset = DefinitionTestData.CreateAsset();

        var definitions = new DefinitionSet(
            DefinitionCatalog<ClassDefinition>.Empty,
            new DefinitionCatalog<ItemDefinition>([item]),
            DefinitionCatalog<NpcDefinition>.Empty,
            DefinitionCatalog<ShopDefinition>.Empty,
            DefinitionCatalog<TilesetDefinition>.Empty
        );
        var maps = new MapCatalog([map]);
        var assets = new AssetCatalog([asset]);

        var snapshot = CreateSnapshot(definitions: definitions, maps: maps, assets: assets);

        Assert.Same(item, snapshot.Definitions.Items.Get(DefinitionTestData.ItemId));
        Assert.Same(map, snapshot.Maps.Get(MapTestData.MapId));
        Assert.Same(asset, snapshot.Assets.Get(DefinitionTestData.AssetId));

        Assert.True(snapshot.Definitions.Items.TryGet(DefinitionTestData.ItemId, out var foundItem));
        Assert.Same(item, foundItem);
        Assert.True(snapshot.Maps.TryGet(MapTestData.MapId, out var foundMap));
        Assert.Same(map, foundMap);
        Assert.True(snapshot.Assets.TryGet(DefinitionTestData.AssetId, out var foundAsset));
        Assert.Same(asset, foundAsset);

        Assert.Equal("Test Map", snapshot.Localization.Get(MapNameKey));
        Assert.Equal("Test Map", snapshot.Localization.Get(MapNameKey, "en"));
        Assert.Equal("Potion", snapshot.Localization.Get(ItemNameKey));
        Assert.Equal("missing.key", snapshot.Localization.Get(new LocalizationKey("missing.key")));
    }

    /// <summary>An empty revision is rejected when the snapshot holds content.</summary>
    [Fact]
    public void Construction_rejects_an_empty_revision_when_content_is_present()
    {
        var exception = Assert.Throws<ArgumentException>(() => CreateSnapshot(revision: ContentRevision.Empty));

        Assert.Equal("revision", exception.ParamName);
    }

    /// <summary>An empty revision is valid for a completely empty snapshot.</summary>
    [Fact]
    public void Construction_accepts_an_empty_revision_for_an_empty_snapshot()
    {
        var snapshot = new ContentSnapshot(
            ContentRevision.Empty,
            ContentSchemaVersion.Current,
            DefinitionSet.Empty,
            MapCatalog.Empty,
            AssetCatalog.Empty,
            GameRules.Default,
            LocalizationSet.Empty
        );

        Assert.True(snapshot.Revision.IsEmpty);
        Assert.Same(DefinitionSet.Empty, snapshot.Definitions);
        Assert.Same(MapCatalog.Empty, snapshot.Maps);
        Assert.Same(AssetCatalog.Empty, snapshot.Assets);
        Assert.Same(LocalizationSet.Empty, snapshot.Localization);
    }

    /// <summary>The empty snapshot shares the singleton catalogs.</summary>
    [Fact]
    public void Empty_snapshot_shares_singleton_catalogs()
    {
        Assert.Same(ContentSnapshot.Empty, ContentSnapshot.Empty);
        Assert.Same(DefinitionSet.Empty, ContentSnapshot.Empty.Definitions);
        Assert.Same(MapCatalog.Empty, ContentSnapshot.Empty.Maps);
        Assert.Same(AssetCatalog.Empty, ContentSnapshot.Empty.Assets);
        Assert.Same(LocalizationSet.Empty, ContentSnapshot.Empty.Localization);
    }

    /// <summary>Re-issuing the same revision keeps every catalog reference.</summary>
    [Fact]
    public void WithRevision_is_idempotent_for_the_same_revision()
    {
        var snapshot = CreateSnapshot();
        var updated = snapshot.WithRevision(snapshot.Revision);

        Assert.NotSame(snapshot, updated);
        Assert.Equal(snapshot.Revision, updated.Revision);
        Assert.Same(snapshot.Definitions, updated.Definitions);
        Assert.Same(snapshot.Maps, updated.Maps);
        Assert.Same(snapshot.Assets, updated.Assets);
        Assert.Same(snapshot.Localization, updated.Localization);
        Assert.Equal(snapshot.SchemaVersion, updated.SchemaVersion);
    }

    /// <summary>WithRevision cannot erase the identity of a non-empty snapshot.</summary>
    [Fact]
    public void WithRevision_rejects_an_empty_revision_when_content_is_present()
    {
        var snapshot = CreateSnapshot();

        Assert.Throws<ArgumentException>(() => snapshot.WithRevision(ContentRevision.Empty));
    }

    /// <summary>Creates a snapshot whose catalogs all contain at least one entry.</summary>
    /// <param name="revision">The revision, or <see langword="null"/> for the test revision.</param>
    /// <param name="schemaVersion">The schema version, or <see langword="null"/> for the current one.</param>
    /// <param name="definitions">The definition set, or <see langword="null"/> for a populated one.</param>
    /// <param name="maps">The map catalog, or <see langword="null"/> for a populated one.</param>
    /// <param name="assets">The asset catalog, or <see langword="null"/> for a populated one.</param>
    /// <param name="rules">The rules, or <see langword="null"/> for <see cref="GameRules.Default"/>.</param>
    /// <param name="localization">The localization set, or <see langword="null"/> for a populated one.</param>
    /// <returns>A snapshot built from the supplied or default test data.</returns>
    private static ContentSnapshot CreateSnapshot(
        ContentRevision? revision = null,
        ContentSchemaVersion? schemaVersion = null,
        DefinitionSet? definitions = null,
        MapCatalog? maps = null,
        AssetCatalog? assets = null,
        GameRules? rules = null,
        LocalizationSet? localization = null
    ) =>
        new(
            revision ?? Revision,
            schemaVersion ?? ContentSchemaVersion.Current,
            definitions ?? CreateDefinitions(),
            maps ?? CreateMaps(),
            assets ?? CreateAssets(),
            rules ?? GameRules.Default,
            localization ?? CreateLocalization()
        );

    private static DefinitionSet CreateDefinitions() =>
        new(
            new DefinitionCatalog<ClassDefinition>([DefinitionTestData.CreateClass()]),
            new DefinitionCatalog<ItemDefinition>([DefinitionTestData.CreateItem()]),
            new DefinitionCatalog<NpcDefinition>([DefinitionTestData.CreateNpc()]),
            new DefinitionCatalog<ShopDefinition>([DefinitionTestData.CreateShop()]),
            new DefinitionCatalog<TilesetDefinition>([DefinitionTestData.CreateTileset()])
        );

    private static MapCatalog CreateMaps() => new([MapTestData.CreateContent(MapTestData.MapId)]);

    private static AssetCatalog CreateAssets() => new([DefinitionTestData.CreateAsset()]);

    private static LocalizationSet CreateLocalization()
    {
        var entries = ImmutableDictionary<LocalizationKey, string>
            .Empty.Add(MapNameKey, "Test Map")
            .Add(ItemNameKey, "Potion");

        return new LocalizationSet(
            ImmutableDictionary<string, LocalizationCatalog>.Empty.Add("en", new LocalizationCatalog("en", entries)),
            "en"
        );
    }
}
