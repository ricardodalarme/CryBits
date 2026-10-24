using System.Buffers.Binary;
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

    public static readonly Guid TextureAssetId = Guid.Parse("66666666-0000-0000-0000-000000000001");
    public static readonly Guid FontAssetId = Guid.Parse("66666666-0000-0000-0000-000000000002");
    public static readonly Guid WavAssetId = Guid.Parse("66666666-0000-0000-0000-000000000003");
    public static readonly Guid OggAssetId = Guid.Parse("66666666-0000-0000-0000-000000000004");
    public static readonly Guid ClassId = Guid.Parse("11111111-0000-0000-0000-000000000001");
    public static readonly Guid ItemId = Guid.Parse("22222222-0000-0000-0000-000000000002");
    public static readonly Guid MapId = Guid.Parse("77777777-0000-0000-0000-000000000003");
    public static readonly Guid ZoneId = Guid.Parse("88888888-0000-0000-0000-000000000004");
    public static readonly Guid UiDocumentId = Guid.Parse("99999999-0000-0000-0000-000000000005");

    public static GameRules ChangedRules =>
        GameRules.Default with { Movement = new MovementRules(80, 160, 3, 2) };

    /// <summary>Compiles the seed authoring workspace into a valid bundle.</summary>
    /// <param name="includeUi">Whether to include a base UI document.</param>
    /// <returns>The exact bundle bytes.</returns>
    public static byte[] CreateBundle(bool includeUi = true)
    {
        var root = CreateAuthoringRoot(includeUi);
        return CompileRoot(root);
    }

    /// <summary>Compiles a rich workspace with a texture, font, WAV, map, definitions, and UI.</summary>
    /// <param name="includeOgg">Whether to add an OGG music asset that cannot be republished.</param>
    /// <returns>The exact bundle bytes.</returns>
    public static byte[] CreateRichBundle(bool includeOgg = false)
    {
        var root = CreateRichAuthoringRoot(includeOgg);
        return CompileRoot(root);
    }

    private static byte[] CompileRoot(string root)
    {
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

    /// <summary>Writes the minimal fixture authoring workspace to a fresh temporary root.</summary>
    /// <param name="includeUi">Whether to write the base UI document.</param>
    /// <returns>The root, which the caller deletes.</returns>
    public static string CreateAuthoringRoot(bool includeUi = true)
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

        if (includeUi)
        {
            Directory.CreateDirectory(Path.Combine(authoring, "ui"));
            File.WriteAllText(Path.Combine(authoring, "ui", "hud.json"), UiJson, new UTF8Encoding(false));
        }

        return root;
    }

    /// <summary>Writes a rich authoring workspace with every asset kind used by republish tests.</summary>
    /// <param name="includeOgg">Whether to add an OGG music asset.</param>
    /// <returns>The root, which the caller deletes.</returns>
    public static string CreateRichAuthoringRoot(bool includeOgg = false)
    {
        var root = CreateAuthoringRoot(includeUi: false);
        var authoring = Path.Combine(root, "content");
        var assets = Path.Combine(root, "assets");
        Directory.CreateDirectory(Path.Combine(authoring, "definitions"));
        Directory.CreateDirectory(Path.Combine(authoring, "maps"));
        Directory.CreateDirectory(Path.Combine(authoring, "ui"));
        Directory.CreateDirectory(Path.Combine(assets, "textures"));
        Directory.CreateDirectory(Path.Combine(assets, "audio"));
        Directory.CreateDirectory(Path.Combine(assets, "fonts"));

        File.WriteAllText(
            Path.Combine(authoring, "definitions", "content.json"),
            RichDefinitionsJson,
            new UTF8Encoding(false));
        File.WriteAllText(
            Path.Combine(authoring, "maps", "arena.json"),
            RichMapJson,
            new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(authoring, "ui", "hud.json"), UiJson, new UTF8Encoding(false));

        var manifest = includeOgg ? RichAssetManifestWithOggJson : RichAssetManifestJson;
        File.WriteAllText(Path.Combine(authoring, "assets.json"), manifest, new UTF8Encoding(false));

        File.WriteAllBytes(Path.Combine(assets, "textures", "tile.png"), TextureBytes);
        File.WriteAllBytes(Path.Combine(assets, "audio", "hit.wav"), WavBytes);
        File.WriteAllBytes(Path.Combine(assets, "fonts", "ui.ttf"), MinimalFontBuilder.Create());
        if (includeOgg)
        {
            File.WriteAllBytes(Path.Combine(assets, "audio", "theme.ogg"), OggBytes);
        }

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
            StartMap = CryBits.Core.Ids.MapId.Empty,
            StartPosition = new TilePosition(0, 0),
            StartDirection = Direction.Down,
        };

    /// <summary>The base UI document identity.</summary>
    public static Guid BaseUiDocument => UiDocumentId;

    /// <summary>A tiny valid PNG texture.</summary>
    public static byte[] TextureBytes { get; } =
        Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    /// <summary>A tiny canonical 44.1 kHz mono 16-bit WAV.</summary>
    public static byte[] WavBytes { get; } = Wav(44100, 1, 4);

    /// <summary>A tiny OGG container payload.</summary>
    public static byte[] OggBytes { get; } =
        [
            .. "OggS"u8.ToArray(),
            0,
            2,
            .. Enumerable.Range(6, 122).Select(static value => (byte)(value % 251)),
        ];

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

    /// <summary>A base UI document that must survive a publish that does not edit it.</summary>
    public static string UiJson =>
        JsonSerializer.Serialize(
            new
            {
                id = UiDocumentId,
                screens = new[]
                {
                    new
                    {
                        id = "hud",
                        title = "HUD",
                        labels = new[] { new { key = "hint", text = "Café" } },
                    },
                },
            });

    private static string RichDefinitionsJson =>
        $$"""
        {
          "classes": [
            {
              "id": "{{ClassId}}",
              "name": "class.test.name",
              "description": "class.test.description",
              "sprite": "{{TextureAssetId}}",
              "allowedGenders": "unisex",
              "baseStats": { "strength": 5, "endurance": 4, "intelligence": 3, "agility": 2, "will": 1 },
              "baseVitals": { "hp": 100, "mp": 50, "maxHp": 100, "maxMp": 50 },
              "startingItems": [ { "item": "{{ItemId}}", "amount": 2 } ],
              "startMap": "{{MapId}}",
              "startPosition": { "x": 1, "y": 1 },
              "startDirection": "down"
            }
          ],
          "items": [
            {
              "id": "{{ItemId}}",
              "name": "item.test.name",
              "description": "item.test.description",
              "icon": "{{TextureAssetId}}",
              "kind": "consumable",
              "stackable": true,
              "maxStack": 99,
              "price": 25
            }
          ]
        }
        """;

    private static string RichMapJson =>
        $$"""
        {
          "id": "{{MapId}}",
          "zone": "{{ZoneId}}",
          "name": "map.test.name",
          "bounds": { "x": 0, "y": 0, "width": 32, "height": 32 },
          "environment": { "ambientLight": 0, "weather": "none" },
          "assetPalette": ["{{TextureAssetId}}"],
          "spawns": [
            { "id": 1, "position": { "x": 1, "y": 1 }, "facing": "down", "kind": "player" }
          ],
          "revision": 1,
          "chunks": [
            {
              "x": 0,
              "y": 0,
              "ground": { "assetIndex": [{{Zeros}}] }
            }
          ]
        }
        """;

    private static string RichAssetManifestJson =>
        $$"""
        {
          "assets": [
            { "id": "{{TextureAssetId}}", "kind": "texture", "path": "textures/tile.png" },
            { "id": "{{WavAssetId}}", "kind": "sound", "path": "audio/hit.wav" },
            {
              "id": "{{FontAssetId}}",
              "kind": "font",
              "path": "fonts/ui.ttf",
              "font": { "sizes": [16, 24], "codepoints": ["U+00E9"] }
            }
          ]
        }
        """;

    private static string RichAssetManifestWithOggJson =>
        $$"""
        {
          "assets": [
            { "id": "{{TextureAssetId}}", "kind": "texture", "path": "textures/tile.png" },
            { "id": "{{WavAssetId}}", "kind": "sound", "path": "audio/hit.wav" },
            {
              "id": "{{FontAssetId}}",
              "kind": "font",
              "path": "fonts/ui.ttf",
              "font": { "sizes": [16, 24], "codepoints": ["U+00E9"] }
            },
            {
              "id": "{{OggAssetId}}",
              "kind": "music",
              "path": "audio/theme.ogg",
              "audio": { "sampleRate": 44100, "channels": 2, "durationMs": 1000 }
            }
          ]
        }
        """;

    private static string Zeros => string.Join(",", Enumerable.Repeat("0", 1024));

    private static byte[] Wav(int sampleRate, int channels, int frames)
    {
        var dataLength = frames * channels * sizeof(short);
        var bytes = new byte[44 + dataLength];
        var span = bytes.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(36 + dataLength));
        "WAVE"u8.CopyTo(span[8..]);
        "fmt "u8.CopyTo(span[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)sampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..], (uint)(sampleRate * channels * sizeof(short)));
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)(channels * sizeof(short)));
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..], (uint)dataLength);
        return bytes;
    }
}
