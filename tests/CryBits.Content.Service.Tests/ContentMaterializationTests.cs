using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Compiler;
using CryBits.Content.Maps;
using CryBits.Content.Service.Content;
using CryBits.Content.Service.Tests.Infrastructure;
using CryBits.Content.Store;
using CryBits.Content.Workspace.Documents;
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
        Assert.Empty(decoded.UiDocuments);

        var root = Path.Combine(Path.GetTempPath(), "crybits-republish-" + Path.GetRandomFileName());
        Directory.CreateDirectory(root);
        try
        {
            var materialized = await AuthoringMaterializer.MaterializeAsync(
                decoded.Snapshot,
                decoded.UiDocuments,
                new EmptyAssetStore(),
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
                ImmutableArray.Create(new byte[TileLayer.Length]),
                ImmutableArray.Create(new byte[TileLayer.Length]),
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
