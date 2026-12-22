using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Compiler;
using CryBits.Content.Maps;
using CryBits.Content.Service.Content;
using CryBits.Content.Workspace.Serialization;
using CryBits.Content.Service.Tests.Infrastructure;
using CryBits.Content.Store;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;

namespace CryBits.Content.Service.Tests;

/// <summary>
/// Codec, bundle-decoding, and authoring-materialization coverage that does not need a database.
/// </summary>
public sealed class ContentMaterializationTests
{
    [Fact]
    public async Task Bundle_reader_reconstructs_the_snapshot_and_republishes_identical_bytes()
    {
        var bytes = ContentFixture.CreateBundle();
        var decoded = BundleSnapshotReader.Read(bytes, ContentFixture.SeedRevision);

        Assert.Equal(ContentFixture.SeedRevision, decoded.Snapshot.Revision);
        Assert.Equal("en", decoded.Snapshot.Localization.FallbackLocale);
        Assert.Equal(
            "Test class",
            decoded.Snapshot.Localization.Get(
                new CryBits.Content.Localization.LocalizationKey("class.test.name")));
        Assert.Single(decoded.UiDocuments);

        var root = Path.Combine(Path.GetTempPath(), "crybits-republish-" + Path.GetRandomFileName());
        Directory.CreateDirectory(root);
        try
        {
            var materialized = await AuthoringMaterializer.MaterializeAsync(
                decoded.Snapshot,
                decoded.UiDocuments,
                new EmptyAssetStore(),
                decoded.Assets,
                pageAssetCount: decoded.Snapshot.Assets.Count,
                CancellationToken.None);
            Assert.True(materialized.IsSuccess, materialized.IsFailure ? materialized.Error.Message : null);

            using var workspace = materialized.Value;
            var output = Path.Combine(root, "republished.cbz");
            var compile = ContentCompiler.Compile(
                new ContentCompileRequest(
                    workspace.AuthoringRoot,
                    workspace.AssetRoot,
                    ContentFixture.SeedRevision,
                    ContentSchemaVersion.Current,
                    Strict: true,
                    OutputPath: output));
            Assert.True(compile.Success, Describe(compile));

            Assert.Equal(ContentHash.From(bytes), compile.BundleHash);
            Assert.Equal(bytes, File.ReadAllBytes(output));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("pt-BR", "pt-br")]
    [InlineData("pt.BR", "pt_BR")]
    [InlineData("pt BR", "pt_br")]
    public async Task Materializer_refuses_locales_that_share_a_file_name(string first, string second)
    {
        var decoded = BundleSnapshotReader.Read(ContentFixture.CreateBundle(), ContentFixture.SeedRevision);
        var locales = ImmutableDictionary<string, CryBits.Content.Localization.LocalizationCatalog>.Empty;
        foreach (var locale in new[] { "en", first, second })
        {
            locales = locales.Add(
                locale,
                new CryBits.Content.Localization.LocalizationCatalog(
                    locale,
                    ImmutableDictionary<CryBits.Content.Localization.LocalizationKey, string>.Empty));
        }

        var snapshot = new ContentSnapshot(
            decoded.Snapshot.Revision,
            decoded.Snapshot.SchemaVersion,
            decoded.Snapshot.Definitions,
            decoded.Snapshot.Maps,
            decoded.Snapshot.Assets,
            decoded.Snapshot.Rules,
            new CryBits.Content.Localization.LocalizationSet(locales, "en"));

        var materialized = await AuthoringMaterializer.MaterializeAsync(
            snapshot,
            decoded.UiDocuments,
            new EmptyAssetStore(),
            decoded.Assets,
            pageAssetCount: snapshot.Assets.Count,
            CancellationToken.None);

        Assert.True(materialized.IsFailure);
        Assert.Equal(ContentServiceErrorCodes.ValidationFailed, materialized.Error.Code);
        Assert.Contains(first, materialized.Error.Message, StringComparison.Ordinal);
        Assert.Contains(second, materialized.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Edit_codec_round_trips_rules_localization_definitions_and_chunks()
    {
        var rows = new GameRulesPayload
        {
            Movement = new MovementRulesPayload
            {
                WalkUnitsPerTick = 80,
                RunUnitsPerTick = 160,
                DiagonalCostNumerator = 3,
                DiagonalCostDenominator = 2,
            },
            Combat = new CombatRulesPayload
            {
                BaseDamage = 10,
                DefenseScale = 1,
                CriticalChancePerMille = 50,
                CriticalMultiplierPerMille = 1500,
                AttackCooldownTicks = 23,
                AttackRangeTiles = 1,
            },
            Vitals = new VitalsRulesPayload { RegenIntervalTicks = 30, HpPerRegen = 1, MpPerRegen = 1 },
            Progression = new ProgressionRulesPayload
            {
                BaseExperience = 100,
                ExperienceGrowthPerMille = 150,
                MaxLevel = 99,
                StatPointsPerLevel = 3,
                PartySharePercent = 100,
            },
            Loot = new LootRulesPayload { GlobalChanceMultiplierPerMille = 1000 },
            Shops = new ShopRulesPayload { BuyMultiplierPerMille = 1000, SellMultiplierPerMille = 500 },
        };
        var rules = rows.ToRules();

        var chunk = new MapChunk(
            new ChunkCoord(0, 0),
            3,
            ContentHash.FromUtf8("chunk"),
            new TileLayer(
                ImmutableArray.Create(Layer()),
                ImmutableArray.Create(new ushort[TileLayer.Length]),
                ImmutableArray.Create(new ushort[TileLayer.Length]),
                ImmutableArray.Create(Flags())),
            TileLayer.Empty,
            CollisionMask.Empty.WithBlocked(1, 2, true),
            ImmutableDictionary<int, TileAttribute>.Empty.Add(
                5,
                new TileAttribute { Blocked = true, Light = 2, Trigger = "trap" }));

        var edits = ImmutableArray.Create<WorkspaceEdit>(
            new SetRuleEdit(rules),
            new SetLocalizationEdit("en", new CryBits.Content.Localization.LocalizationKey("class.test.name"), "Renamed"),
            new SetUiDocumentEdit(
                new UiDocumentId(Guid.Parse("dddddddd-0000-0000-0000-000000000004")),
                new UiDocument(
                    new UiDocumentId(Guid.Parse("dddddddd-0000-0000-0000-000000000004")),
                    ImmutableArray.Create("{\"id\":\"dddddddd-0000-0000-0000-000000000004\"}"u8.ToArray()))),
            new AddDefinitionEdit<CryBits.Content.Definitions.ClassDefinition>(ContentFixture.InvalidClass()),
            new AddChunkEdit(new MapId(Guid.Parse("eeeeeeee-0000-0000-0000-000000000005")), chunk));

        var json = WorkspaceEditCodec.Serialize(edits);
        var back = WorkspaceEditCodec.Deserialize(json);
        Assert.True(back.IsSuccess, back.IsFailure ? back.Error.Message : null);
        Assert.Equal(edits.Length, back.Value.Length);

        var rulesEdit = Assert.IsType<SetRuleEdit>(back.Value[0]);
        Assert.Equal(rules, rulesEdit.Rules);

        var localization = Assert.IsType<SetLocalizationEdit>(back.Value[1]);
        Assert.Equal("Renamed", localization.Value);

        var ui = Assert.IsType<SetUiDocumentEdit>(back.Value[2]);
        Assert.Equal("dddddddd-0000-0000-0000-000000000004", ui.Id.Value.ToString("D"));

        var definition = Assert.IsType<AddDefinitionEdit<CryBits.Content.Definitions.ClassDefinition>>(back.Value[3]);
        Assert.Equal(ContentFixture.InvalidClass().Id, definition.Definition.Id);

        var addChunk = Assert.IsType<AddChunkEdit>(back.Value[4]);
        Assert.Equal(chunk.Hash, addChunk.Chunk.Hash);
        Assert.Equal(chunk.Ground.AssetIndex, addChunk.Chunk.Ground.AssetIndex);
        Assert.True(addChunk.Chunk.Collision.IsBlocked(1, 2));
        Assert.True(addChunk.Chunk.TryGetAttribute(5, out var attribute));
        Assert.Equal("trap", attribute.Trigger);
    }

    [Fact]
    public async Task Base_ui_document_survives_a_publish_that_does_not_edit_it()
    {
        var bytes = ContentFixture.CreateBundle(includeUi: true);
        var decoded = BundleSnapshotReader.Read(bytes, ContentFixture.SeedRevision);
        Assert.Single(decoded.UiDocuments);

        var merged = UiDocumentMerge.Merge(
            decoded.UiDocuments,
            [],
            []);

        Assert.Single(merged);
        var republished = await RepublishAsync(decoded, merged, new EmptyAssetStore());
        var roundTrip = BundleSnapshotReader.Read(republished, ContentFixture.SeedRevision);
        Assert.Single(roundTrip.UiDocuments);
        Assert.Equal(decoded.UiDocuments[0].Id, roundTrip.UiDocuments[0].Id);
    }

    [Fact]
    public async Task Removed_ui_document_is_absent_from_the_republished_bundle()
    {
        var bytes = ContentFixture.CreateBundle(includeUi: true);
        var decoded = BundleSnapshotReader.Read(bytes, ContentFixture.SeedRevision);

        var merged = UiDocumentMerge.Merge(
            decoded.UiDocuments,
            [],
            [DocumentPath.UiDocument(decoded.UiDocuments[0].Id)]);
        Assert.Empty(merged);

        var republished = await RepublishAsync(decoded, merged, new EmptyAssetStore());
        var roundTrip = BundleSnapshotReader.Read(republished, ContentFixture.SeedRevision);
        Assert.Empty(roundTrip.UiDocuments);
    }

    [Fact]
    public async Task Rich_snapshot_with_texture_font_and_audio_republishes_identically()
    {
        var bytes = ContentFixture.CreateRichBundle();
        var decoded = BundleSnapshotReader.Read(bytes, ContentFixture.SeedRevision);
        Assert.Single(decoded.UiDocuments);
        Assert.NotEmpty(decoded.Snapshot.Definitions.Classes.Items);
        Assert.NotEmpty(decoded.Snapshot.Definitions.Items.Items);
        Assert.Single(decoded.Snapshot.Maps.Items);
        Assert.NotEmpty(decoded.Snapshot.Maps.Items[0].Chunks);

        var root = Path.Combine(Path.GetTempPath(), "crybits-asset-store-" + Path.GetRandomFileName());
        try
        {
            var store = new FileSystemContentStore(new FileSystemContentStoreOptions { RootPath = root });
            await PutSourceAsync(store, ContentFixture.TextureBytes);
            await PutSourceAsync(store, MinimalFontBuilder.Create());

            var merged = UiDocumentMerge.Merge(decoded.UiDocuments, [], []);
            var republished = await RepublishAsync(decoded, merged, store);

            Assert.Equal(ContentHash.From(bytes), ContentHash.From(republished));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Ogg_asset_is_rejected_instead_of_fabricating_audio_metadata()
    {
        var bytes = ContentFixture.CreateRichBundle(includeOgg: true);
        var decoded = BundleSnapshotReader.Read(bytes, ContentFixture.SeedRevision);

        var root = Path.Combine(Path.GetTempPath(), "crybits-asset-store-" + Path.GetRandomFileName());
        try
        {
            var store = new FileSystemContentStore(new FileSystemContentStoreOptions { RootPath = root });
            await PutSourceAsync(store, ContentFixture.TextureBytes);
            await PutSourceAsync(store, MinimalFontBuilder.Create());

            var materialized = await AuthoringMaterializer.MaterializeAsync(
                decoded.Snapshot,
                decoded.UiDocuments,
                store,
                decoded.Assets,
                decoded.Snapshot.Assets.Count,
                TestContext.Current.CancellationToken);

            Assert.True(materialized.IsFailure);
            Assert.Equal(ContentServiceErrorCodes.ValidationFailed, materialized.Error.Code);
            Assert.Contains("OGG", materialized.Error.Message, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static async Task<byte[]> RepublishAsync(
        DecodedContentBundle decoded,
        ImmutableArray<UiDocument> uiDocuments,
        IContentAssetStore assets)
    {
        var materialized = await AuthoringMaterializer.MaterializeAsync(
            decoded.Snapshot,
            uiDocuments,
            assets,
            decoded.Assets,
            decoded.Snapshot.Assets.Count,
            TestContext.Current.CancellationToken);
        Assert.True(materialized.IsSuccess, materialized.IsFailure ? materialized.Error.Message : null);

        using var workspace = materialized.Value;
        var output = Path.Combine(workspace.Root, "republished.cbz");
        var compile = ContentCompiler.Compile(
            new ContentCompileRequest(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                ContentFixture.SeedRevision,
                ContentSchemaVersion.Current,
                Strict: true,
                OutputPath: output));
        Assert.True(compile.Success, Describe(compile));
        return await File.ReadAllBytesAsync(output);
    }

    private static async Task PutSourceAsync(FileSystemContentStore store, byte[] bytes) =>
        Assert.True(
            (await store.PutAsync(
                ContentHash.From(bytes),
                bytes,
                TestContext.Current.CancellationToken)).IsSuccess);

    private static ushort[] Layer()
    {
        var layer = new ushort[TileLayer.Length];
        layer[0] = 1;
        layer[1] = 2;
        layer[2] = 3;
        return layer;
    }

    private static TileFlags[] Flags()
    {
        var flags = new TileFlags[TileLayer.Length];
        flags[0] = TileFlags.FlipX;
        flags[2] = TileFlags.Autotile;
        return flags;
    }

    private static string Describe(ContentCompileResult result) =>
        string.Join(
            Environment.NewLine,
            result.Diagnostics.Select(diagnostic => $"{diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message}"));

    private sealed class EmptyAssetStore : IContentAssetStore
    {
        public Task<Result> PutAsync(ContentHash hash, ReadOnlyMemory<byte> content, CancellationToken ct) =>
            Task.FromResult(Result.Fail(new Error("test.empty", "No assets are stored.")));

        public Task<Result<ReadOnlyMemory<byte>>> GetAsync(ContentHash hash, CancellationToken ct) =>
            Task.FromResult(Result<ReadOnlyMemory<byte>>.Fail(new Error("test.empty", "No assets are stored.")));

        public Task<bool> ExistsAsync(ContentHash hash, CancellationToken ct) =>
            Task.FromResult(false);

        public Task<Result> DeleteAsync(ContentHash hash, CancellationToken ct) =>
            Task.FromResult(Result.Fail(new Error("test.empty", "No assets are stored.")));
    }
}
