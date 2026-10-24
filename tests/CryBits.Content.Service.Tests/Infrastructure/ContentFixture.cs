using System.Text;
using System.Text.Json;
using CryBits.Content.Catalogs;
using CryBits.Content.Compiler;
using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Service.Tests.Infrastructure;

/// <summary>Fixture content used by the service, client, and CLI tests.</summary>
internal static class ContentFixture
{
    public static readonly ContentRevision SeedRevision =
        new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));

    public static readonly ContentRevision CandidateRevision =
        new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"));

    public static readonly byte[] AssetBytes = [10, 20, 30, 40, 50, 60, 70, 80];

    public static GameRules ChangedRules =>
        GameRules.Default with { Movement = new MovementRules(80, 160, 3, 2) };

    /// <summary>Compiles the seed authoring workspace into a valid bundle.</summary>
    /// <returns>The exact bundle bytes.</returns>
    public static byte[] CreateBundle()
    {
        var root = CreateAuthoringRoot();
        var output = Path.Combine(root, "content.cbz");
        try
        {
            var authoring = Path.Combine(root, "content");
            var assets = Path.Combine(root, "assets");
            var result = ContentCompiler.Compile(
                new ContentCompileRequest(
                    authoring,
                    assets,
                    SeedRevision,
                    ContentSchemaVersion.Current,
                    Strict: true,
                    OutputPath: output));
            Assert.True(
                result.Success,
                string.Join(
                    Environment.NewLine,
                    result.Diagnostics.Select(diagnostic => $"{diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message}")));

            return File.ReadAllBytes(output);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>Writes the fixture authoring workspace to a fresh temporary root.</summary>
    /// <returns>The root, which the caller deletes.</returns>
    public static string CreateAuthoringRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "crybits-content-fixture-" + Path.GetRandomFileName());
        var authoring = Path.Combine(root, "content");
        var assets = Path.Combine(root, "assets");
        Directory.CreateDirectory(authoring);
        Directory.CreateDirectory(Path.Combine(authoring, "localization"));
        Directory.CreateDirectory(assets);

        File.WriteAllText(Path.Combine(authoring, "rules.json"), RulesJson, new UTF8Encoding(false));
        File.WriteAllText(
            Path.Combine(authoring, "localization", "en.json"),
            LocalizationJson,
            new UTF8Encoding(false));
        return root;
    }

    /// <summary>A class definition with references that do not exist, used to force validation errors.</summary>
    /// <returns>The invalid definition.</returns>
    public static ClassDefinition InvalidClass() =>
        new()
        {
            Id = new ContentId<ClassDefinition>(Guid.Parse("cccccccc-0000-0000-0000-000000000003")),
            Name = new CryBits.Content.Localization.LocalizationKey("class.test.name"),
            Sprite = AssetId.Empty,
            AllowedGenders = Gender.Unisex,
            BaseStats = new StatBlock(1, 1, 1, 1, 1),
            BaseVitals = new Vitals(1, 1, 1, 1),
            StartMap = MapId.Empty,
            StartPosition = new TilePosition(0, 0),
            StartDirection = Direction.Down,
        };

    /// <summary>The JSON rules document of the fixture.</summary>
    public static string RulesJson =>
        JsonSerializer.Serialize(
            new
            {
                fallbackLocale = "en",
                movement = new { walkUnitsPerTick = 64, runUnitsPerTick = 128, diagonalCostNumerator = 3, diagonalCostDenominator = 2 },
                combat = new
                {
                    baseDamage = 10,
                    defenseScale = 1,
                    criticalChancePerMille = 50,
                    criticalMultiplierPerMille = 1500,
                    attackCooldownTicks = 23,
                    attackRangeTiles = 1,
                },
                vitals = new { regenIntervalTicks = 30, hpPerRegen = 1, mpPerRegen = 1 },
                progression = new
                {
                    baseExperience = 100,
                    experienceGrowthPerMille = 150,
                    maxLevel = 99,
                    statPointsPerLevel = 3,
                    partySharePercent = 100,
                },
                loot = new { globalChanceMultiplierPerMille = 1000 },
                shops = new { buyMultiplierPerMille = 1000, sellMultiplierPerMille = 500 },
            });

    /// <summary>The JSON localization document of the fixture.</summary>
    public static string LocalizationJson =>
        JsonSerializer.Serialize(
            new
            {
                locale = "en",
                entries = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["class.test.name"] = "Test class",
                    ["class.test.description"] = "A test class.",
                    ["item.test.name"] = "Test item",
                    ["item.test.description"] = "A test item.",
                    ["map.test.name"] = "Test map",
                },
            });
}
