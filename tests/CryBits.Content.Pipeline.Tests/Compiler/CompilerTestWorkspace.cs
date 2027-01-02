using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Content.Assets;
using CryBits.Content.Bundles;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using SkiaSharp;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>
/// A throwaway authoring workspace with a small, valid content fixture.
/// </summary>
/// <remarks>
/// <para>
/// The fixture is deliberately complete: assets, classes, items, NPCs, shops, tilesets, two maps with
/// chunks, localization with an accented codepoint, a UI document, and full rules. It is the input of
/// the determinism, atlas, font, and audio tests.
/// </para>
/// <para>
/// Files are written to a unique temporary directory and deleted on dispose. The fixture writes its
/// own PNG, WAV, OGG, and TTF bytes, so no test depends on a host asset or a checked-in binary.
/// </para>
/// </remarks>
internal sealed class CompilerTestWorkspace : IDisposable
{
    /// <summary>The class identity used by the fixture.</summary>
    public static readonly Guid ClassId = Guid.Parse("11111111-0000-0000-0000-000000000001");

    /// <summary>The item identity used by the fixture.</summary>
    public static readonly Guid ItemId = Guid.Parse("22222222-0000-0000-0000-000000000002");

    /// <summary>The NPC identity used by the fixture.</summary>
    public static readonly Guid NpcId = Guid.Parse("33333333-0000-0000-0000-000000000003");

    /// <summary>The shop identity used by the fixture.</summary>
    public static readonly Guid ShopId = Guid.Parse("44444444-0000-0000-0000-000000000004");

    /// <summary>The tileset identity used by the fixture.</summary>
    public static readonly Guid TilesetId = Guid.Parse("55555555-0000-0000-0000-000000000005");

    /// <summary>The animation sprite asset identity.</summary>
    public static readonly Guid SpriteAssetId = Guid.Parse("66666666-0000-0000-0000-000000000006");

    /// <summary>The item icon asset identity.</summary>
    public static readonly Guid IconAssetId = Guid.Parse("66666666-0000-0000-0000-000000000007");

    /// <summary>The tileset texture asset identity.</summary>
    public static readonly Guid TilesetTextureAssetId = Guid.Parse("66666666-0000-0000-0000-000000000008");

    /// <summary>The music asset identity.</summary>
    public static readonly Guid MusicAssetId = Guid.Parse("66666666-0000-0000-0000-000000000009");

    /// <summary>The sound asset identity.</summary>
    public static readonly Guid SoundAssetId = Guid.Parse("66666666-0000-0000-0000-00000000000a");

    /// <summary>The font asset identity.</summary>
    public static readonly Guid FontAssetId = Guid.Parse("66666666-0000-0000-0000-00000000000b");

    /// <summary>The first map identity.</summary>
    public static readonly Guid FirstMapId = Guid.Parse("77777777-0000-0000-0000-00000000000a");

    /// <summary>The second map identity.</summary>
    public static readonly Guid SecondMapId = Guid.Parse("77777777-0000-0000-0000-00000000000b");

    /// <summary>The zone identity used by both maps.</summary>
    public static readonly Guid ZoneId = Guid.Parse("88888888-0000-0000-0000-00000000000c");

    /// <summary>The UI document identity.</summary>
    public static readonly Guid UiDocumentId = Guid.Parse("99999999-0000-0000-0000-00000000000d");

    /// <summary>The publication revision used by every compile.</summary>
    public static readonly ContentRevision Revision = new(Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000e"));

    /// <summary>The authoring file that carries every definition.</summary>
    public const string DefinitionsPath = "definitions/core.json";

    /// <summary>The first map document path.</summary>
    public const string FirstMapPath = "maps/arena.json";

    /// <summary>The second map document path.</summary>
    public const string SecondMapPath = "maps/fields.json";

    /// <summary>The localization document path.</summary>
    public const string LocalizationPath = "localization/en.json";

    /// <summary>The UI document path.</summary>
    public const string UiPath = "ui/hud.json";

    private CompilerTestWorkspace(string root, WorkspaceFiles files)
    {
        Root = root;
        Files = files;
        WriteFiles();
    }

    /// <summary>The mutable authoring and asset files of the fixture.</summary>
    public WorkspaceFiles Files { get; }

    /// <summary>The temporary root directory.</summary>
    public string Root { get; }

    /// <summary>The authoring root directory.</summary>
    public string AuthoringRoot => Path.Combine(Root, "content");

    /// <summary>The asset root directory.</summary>
    public string AssetRoot => Path.Combine(Root, "assets");

    /// <summary>The content schema version used by every compile.</summary>
    public static ContentSchemaVersion SchemaVersion => ContentSchemaVersion.Current;

    /// <summary>Creates the default fixture workspace.</summary>
    /// <param name="customize">An optional callback that edits the fixture before it is written.</param>
    /// <returns>The workspace, which deletes itself on dispose.</returns>
    public static CompilerTestWorkspace Create(Action<WorkspaceFiles>? customize = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "crybits-w2f-" + Guid.NewGuid().ToString("N"));
        var files = WorkspaceFiles.CreateDefault();
        customize?.Invoke(files);
        Directory.CreateDirectory(root);
        return new CompilerTestWorkspace(root, files);
    }

    /// <summary>Compiles the workspace.</summary>
    /// <param name="strict">Whether warnings block.</param>
    /// <param name="outputPath">An optional bundle output path.</param>
    /// <param name="effects">The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.</param>
    /// <returns>The compile result.</returns>
    public ContentCompileResult Compile(
        bool strict = true,
        string? outputPath = null,
        ContentVocabulary? effects = null
    ) =>
        ContentCompiler.Compile(
            new ContentCompileRequest(AuthoringRoot, AssetRoot, Revision, SchemaVersion, strict, outputPath, effects)
        );

    /// <summary>Compiles the workspace and returns the bundle bytes.</summary>
    /// <param name="strict">Whether warnings block.</param>
    /// <param name="effects">The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.</param>
    /// <returns>The bundle bytes and the compile result.</returns>
    public (byte[] Bytes, ContentCompileResult Result) CompileToBytes(
        bool strict = true,
        ContentVocabulary? effects = null
    )
    {
        var output = Path.Combine(Root, "out", "content.cbz");
        var result = Compile(strict, output, effects);
        Assert.True(result.Success, Describe(result));
        return (File.ReadAllBytes(output), result);
    }

    /// <summary>Reads the assets section of a compiled bundle.</summary>
    /// <param name="bytes">The bundle bytes.</param>
    /// <param name="schemaHash">The expected schema hash.</param>
    /// <returns>The decoded assets section.</returns>
    public static AssetSection ReadAssets(byte[] bytes, ContentHash schemaHash)
    {
        var read = ContentBundleReader.Read(bytes, schemaHash);
        Assert.True(read.Success, read.Error?.Message);
        var section = read.Bundle!.Sections.First(static section => section.Id == ContentSectionId.Assets);
        return AssetSectionCodec.Read(section.Payload.Span);
    }

    /// <summary>Formats a failed compile result for an assertion message.</summary>
    /// <param name="result">The result to describe.</param>
    /// <returns>The diagnostic summary.</returns>
    public static string Describe(ContentCompileResult result) =>
        string.Join(
            Environment.NewLine,
            result.Diagnostics.Select(static diagnostic =>
                $"{diagnostic.Severity} {diagnostic.Code} [{diagnostic.Source}]: {diagnostic.Message}"
            )
        );

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temporary directory is not a test failure.
        }
    }

    /// <summary>
    /// A fixture document directly in <c>definitions/</c> holds any lists, to be written where the compiler
    /// reads them: one file per kind. Other documents, and text that is not JSON, keep their content.
    /// </summary>
    private static KeyValuePair<string, string>[] Filed(string path, string content)
    {
        var parts = path.Split('/');
        if (parts is not ["definitions", var file])
        {
            return [KeyValuePair.Create(path, content)];
        }

        try
        {
            return
            [
                .. JsonNode
                    .Parse(content)!
                    .AsObject()
                    .Select(list =>
                        KeyValuePair.Create(
                            $"definitions/{list.Key}/{file}",
                            new JsonObject { [list.Key] = list.Value!.DeepClone() }.ToJsonString()
                        )
                    ),
            ];
        }
        catch (JsonException)
        {
            return [KeyValuePair.Create($"definitions/classes/{file}", content)];
        }
    }

    private void WriteFiles()
    {
        foreach (var pair in Files.Authoring.SelectMany(static file => Filed(file.Key, file.Value)))
        {
            var path = Path.Combine(AuthoringRoot, pair.Key.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, pair.Value, new UTF8Encoding(false));
        }

        foreach (var pair in Files.Assets)
        {
            var path = Path.Combine(AssetRoot, pair.Key.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, pair.Value);
        }
    }
}

/// <summary>The mutable file set of a fixture workspace.</summary>
internal sealed class WorkspaceFiles
{
    /// <summary>The authoring documents keyed by forward-slash relative path.</summary>
    public SortedDictionary<string, string> Authoring { get; } = [with(StringComparer.Ordinal)];

    /// <summary>The binary assets keyed by forward-slash relative path.</summary>
    public SortedDictionary<string, byte[]> Assets { get; } = [with(StringComparer.Ordinal)];

    /// <summary>Builds the default fixture files.</summary>
    /// <returns>The populated file set.</returns>
    public static WorkspaceFiles CreateDefault()
    {
        var files = new WorkspaceFiles();
        files.Authoring["rules.json"] = DefaultRules();
        files.Authoring[CompilerTestWorkspace.DefinitionsPath] = DefaultDefinitions();
        files.Authoring[CompilerTestWorkspace.FirstMapPath] = FirstMap();
        files.Authoring[CompilerTestWorkspace.SecondMapPath] = SecondMap();
        files.Authoring[CompilerTestWorkspace.LocalizationPath] = DefaultLocalization();
        files.Authoring[CompilerTestWorkspace.UiPath] = DefaultUi();
        files.Authoring["assets.json"] = DefaultAssetManifest();

        files.Assets["textures/sprite.png"] = Texture(64, 32, 180, 40, 40);
        files.Assets["textures/icon.png"] = Texture(16, 16, 40, 180, 90);
        files.Assets["textures/tileset.png"] = Texture(64, 64, 70, 70, 160);
        files.Assets["audio/theme.ogg"] = Ogg();
        files.Assets["audio/hit.wav"] = Wav(22050, 1, 1102);
        files.Assets["fonts/ui.ttf"] = MinimalFontBuilder.Create();
        return files;
    }

    /// <summary>Creates a deterministic PNG.</summary>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <param name="red">The red channel.</param>
    /// <param name="green">The green channel.</param>
    /// <param name="blue">The blue channel.</param>
    /// <returns>The PNG bytes.</returns>
    public static byte[] Texture(int width, int height, byte red, byte green, byte blue)
    {
        using var bitmap = new SKBitmap(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                bitmap.SetPixel(
                    x,
                    y,
                    new SKColor(
                        (byte)((red + x) % 256),
                        (byte)((green + y) % 256),
                        blue,
                        (byte)(x == 0 && y == 0 ? 128 : 255)
                    )
                );
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>Creates a deterministic mono or stereo 16-bit PCM WAV.</summary>
    /// <param name="sampleRate">The source sample rate.</param>
    /// <param name="channels">The channel count.</param>
    /// <param name="frames">The frame count.</param>
    /// <returns>The WAV bytes.</returns>
    public static byte[] Wav(int sampleRate, int channels, int frames)
    {
        var dataLength = frames * channels * sizeof(short);
        var bytes = new byte[44 + dataLength];
        var span = bytes.AsSpan();
        "RIFF"u8.CopyTo(span);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(36 + dataLength));
        "WAVE"u8.CopyTo(span[8..]);
        "fmt "u8.CopyTo(span[12..]);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 16);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(span[20..], 1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)channels);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)sampleRate);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
            span[28..],
            (uint)(sampleRate * channels * sizeof(short))
        );
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)(channels * sizeof(short)));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(span[40..], (uint)dataLength);

        for (var frame = 0; frame < frames; frame++)
        {
            for (var channel = 0; channel < channels; channel++)
            {
                var sample = (short)((frame * 97 + channel * 11) % 2000 - 1000);
                System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(
                    span[(44 + ((frame * channels) + channel) * sizeof(short))..],
                    sample
                );
            }
        }

        return bytes;
    }

    /// <summary>Creates a deterministic JPEG.</summary>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <param name="red">The red channel.</param>
    /// <param name="green">The green channel.</param>
    /// <param name="blue">The blue channel.</param>
    /// <returns>The JPEG bytes.</returns>
    public static byte[] JpegTexture(int width, int height, byte red, byte green, byte blue)
    {
        using var bitmap = new SKBitmap(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                bitmap.SetPixel(x, y, new SKColor(red, green, blue));
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    /// <summary>Creates a WAV file whose fmt chunk declares IEEE float samples.</summary>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="channels">The channel count.</param>
    /// <param name="frames">The frame count.</param>
    /// <param name="bitsPerSample">The declared bits per sample.</param>
    /// <returns>The WAV bytes.</returns>
    public static byte[] FloatWav(int sampleRate, int channels, int frames, int bitsPerSample)
    {
        var bytesPerSample = bitsPerSample / 8;
        var dataLength = frames * channels * bytesPerSample;
        var bytes = new byte[44 + dataLength];
        var span = bytes.AsSpan();
        "RIFF"u8.CopyTo(span);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(36 + dataLength));
        "WAVE"u8.CopyTo(span[8..]);
        "fmt "u8.CopyTo(span[12..]);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 16);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(span[20..], 3);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)channels);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)sampleRate);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
            span[28..],
            (uint)(sampleRate * channels * bytesPerSample)
        );
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)(channels * bytesPerSample));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(span[34..], (ushort)bitsPerSample);
        "data"u8.CopyTo(span[36..]);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(span[40..], (uint)dataLength);
        return bytes;
    }

    /// <summary>The two pages the compiler reads of an Ogg Vorbis file: one second of stereo at 44,100 Hz.</summary>
    /// <returns>The OGG payload.</returns>
    public static byte[] Ogg()
    {
        var bytes = new byte[128];
        "OggS"u8.CopyTo(bytes);
        bytes[26] = 1;
        bytes[27] = 30;
        "\u0001vorbis"u8.CopyTo(bytes.AsSpan(28));
        bytes[39] = 2;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40), 44100);
        "OggS"u8.CopyTo(bytes.AsSpan(58));
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(64), 44100);
        return bytes;
    }

    private static string DefaultRules() => /*lang=json,strict*/
        """
        {
          "fallbackLocale": "en",
          "movement": {
            "walkUnitsPerTick": 64,
            "runUnitsPerTick": 128,
            "diagonalCostNumerator": 3,
            "diagonalCostDenominator": 2
          },
          "combat": {
            "baseDamage": 10,
            "defenseScale": 1,
            "criticalChancePerMille": 50,
            "criticalMultiplierPerMille": 1500,
            "attackWindUpTicks": 0,
            "attackHitTicks": 1,
            "attackRecoveryTicks": 22,
            "attackRangeTiles": 1
          },
          "vitals": {
            "regenIntervalTicks": 30,
            "hpPerRegen": 1,
            "mpPerRegen": 1
          },
          "progression": {
            "baseExperience": 100,
            "experienceGrowthPerMille": 150,
            "maxLevel": 99,
            "statPointsPerLevel": 3,
            "partySharePercent": 100
          },
          "loot": {
            "globalChanceMultiplierPerMille": 1000
          },
          "shops": {
            "buyMultiplierPerMille": 1000,
            "sellMultiplierPerMille": 500
          }
        }
        """;

    private static string DefaultDefinitions() => $$"""
        {
          "classes": [
            {
              "id": "{{CompilerTestWorkspace.ClassId}}",
              "name": "class.warrior.name",
              "description": "class.warrior.description",
              "sprite": "{{CompilerTestWorkspace.SpriteAssetId}}",
              "allowedGenders": "unisex",
              "baseStats": {
                "strength": 5,
                "endurance": 4,
                "intelligence": 3,
                "agility": 2,
                "will": 1
              },
              "baseVitals": { "hp": 100, "mp": 50, "maxHp": 100, "maxMp": 50 },
              "startingItems": [
                { "item": "{{CompilerTestWorkspace.ItemId}}", "amount": 3 }
              ],
              "startMap": "{{CompilerTestWorkspace.FirstMapId}}",
              "startPosition": { "x": 10, "y": 10 },
              "startDirection": "down"
            }
          ],
          "items": [
            {
              "id": "{{CompilerTestWorkspace.ItemId}}",
              "name": "item.potion.name",
              "description": "item.potion.description",
              "icon": "{{CompilerTestWorkspace.IconAssetId}}",
              "kind": "consumable",
              "stackable": true,
              "maxStack": 99,
              "price": 25,
              "potionExperience": 15,
              "modifiers": [ { "kind": "intelligence", "amount": 2 } ],
              "effects": [
                { "type": "damage", "amount": 10 },
                { "type": "heal", "amount": 30 },
                { "type": "change_vital", "vital": "mp", "amount": -5 },
                { "type": "give_item", "item": "{{CompilerTestWorkspace.ItemId}}", "amount": 1 },
                { "type": "take_item", "item": "{{CompilerTestWorkspace.ItemId}}", "amount": 1 },
                { "type": "give_experience", "amount": 25 },
                { "type": "warp", "map": "{{CompilerTestWorkspace.FirstMapId}}", "position": { "x": 4, "y": 4 } },
                { "type": "apply_status", "status": "burning", "durationTicks": 10 },
                { "type": "remove_status", "status": "burning" }
              ]
            }
          ],
          "npcs": [
            {
              "id": "{{CompilerTestWorkspace.NpcId}}",
              "name": "npc.slime.name",
              "description": "npc.slime.description",
              "sprite": "{{CompilerTestWorkspace.SpriteAssetId}}",
              "behavior": "aggressive",
              "stats": {
                "strength": 1,
                "endurance": 2,
                "intelligence": 0,
                "agility": 1,
                "will": 0
              },
              "vitals": { "hp": 20, "mp": 0, "maxHp": 20, "maxMp": 0 },
              "aggroRangeTiles": 4,
              "movementSpeed": 8,
              "experienceReward": 40,
              "drops": [
                {
                  "item": "{{CompilerTestWorkspace.ItemId}}",
                  "chancePerMille": 500,
                  "minAmount": 1,
                  "maxAmount": 2
                }
              ],
              "dialogue": "npc.slime.dialogue",
              "shop": "{{CompilerTestWorkspace.ShopId}}",
              "respawnSeconds": 30
            }
          ],
          "shops": [
            {
              "id": "{{CompilerTestWorkspace.ShopId}}",
              "name": "shop.general.name",
              "description": "shop.general.description",
              "items": [
                {
                  "item": "{{CompilerTestWorkspace.ItemId}}",
                  "buyPrice": 25,
                  "sellPrice": 12
                }
              ]
            }
          ],
          "weathers": [
            { "id": "5eaa0000-0000-4000-8000-000000000001", "name": "map.arena.name", "particles": 100, "length": 6, "fallSpeed": 200 }
          ],
          "tilesets": [
            {
              "id": "{{CompilerTestWorkspace.TilesetId}}",
              "name": "tileset.terrain.name",
              "description": "tileset.terrain.description",
              "texture": "{{CompilerTestWorkspace.TilesetTextureAssetId}}",
              "tileWidth": 32,
              "tileHeight": 32,
              "tiles": [
                {
                  "index": 0,
                  "sourceX": 0,
                  "sourceY": 0,
                  "width": 32,
                  "height": 32,
                  "blocked": false,
                  "flags": []
                },
                {
                  "index": 1,
                  "sourceX": 32,
                  "sourceY": 0,
                  "width": 32,
                  "height": 32,
                  "blocked": true,
                  "flags": ["flipX", "autotile"]
                }
              ]
            }
          ]
        }
        """;

    private static string FirstMap() => $$"""
        {
          "id": "{{CompilerTestWorkspace.FirstMapId}}",
          "zone": "{{CompilerTestWorkspace.ZoneId}}",
          "name": "map.arena.name",
          "bounds": { "x": 0, "y": 0, "width": 64, "height": 64 },
          "environment": {
            "music": "{{CompilerTestWorkspace.MusicAssetId}}",
            "darkness": 3,
            "weather": "5eaa0000-0000-4000-8000-000000000001"
          },
          "layers": [
            { "id": 1, "name": "Ground", "kind": "ground" },
            { "id": 2, "name": "Fringe", "kind": "fringe" }
          ],
          "assetPalette": [
            "00000000-0000-0000-0000-000000000000",
            "{{CompilerTestWorkspace.TilesetTextureAssetId}}"
          ],
          "spawns": [
            {
              "id": 1,
              "position": { "x": 10, "y": 10 },
              "facing": "down",
              "kind": "player"
            }
          ],
          "npcs": [
            { "npc": "{{CompilerTestWorkspace.NpcId}}", "position": { "x": 8, "y": 8 } }
          ],
          "warps": [
            {
              "from": { "x": 12, "y": 12 },
              "target": {
                "map": "{{CompilerTestWorkspace.SecondMapId}}",
                "position": { "x": 1, "y": 1 },
                "facing": "up"
              }
            }
          ],
          "revision": 1,
          "chunks": [
            {
              "x": 0,
              "y": 0,
              "tiles": {
                "1": {
                  "assetIndex": [{{Ones(1024)}}]
                }
              },
              "collision": {
                "blocked": [ { "x": 5, "y": 5 } ]
              },
              "attributes": [
                { "x": 5, "y": 5, "blocked": true, "light": 2, "trigger": "trap" }
              ]
            }
          ]
        }
        """;

    private static string SecondMap() => $$"""
        {
          "id": "{{CompilerTestWorkspace.SecondMapId}}",
          "zone": "{{CompilerTestWorkspace.ZoneId}}",
          "name": "map.fields.name",
          "bounds": { "x": 0, "y": 0, "width": 32, "height": 32 },
          "environment": { "darkness": 0 },
          "layers": [
            { "id": 1, "name": "Ground", "kind": "ground" },
            { "id": 2, "name": "Fringe", "kind": "fringe" }
          ],
          "assetPalette": [
            "00000000-0000-0000-0000-000000000000",
            "{{CompilerTestWorkspace.TilesetTextureAssetId}}"
          ],
          "spawns": [
            {
              "id": 1,
              "position": { "x": 1, "y": 1 },
              "facing": "down",
              "kind": "player"
            }
          ],
          "revision": 2,
          "chunks": [
            {
              "x": 0,
              "y": 0,
              "tiles": {
                "1": {
                  "assetIndex": [{{Ones(1024)}}]
                }
              },
              "collision": {
                "blocked": [ { "x": 2, "y": 2 } ]
              }
            }
          ]
        }
        """;

    private static string DefaultLocalization() => /*lang=json,strict*/
        """
        {
          "locale": "en",
          "entries": {
            "class.warrior.name": "Warrior",
            "class.warrior.description": "A sturdy fighter.",
            "item.potion.name": "Café Potion",
            "item.potion.description": "Restores health.",
            "npc.slime.name": "Slime",
            "npc.slime.description": "A small blob.",
            "npc.slime.dialogue": "Hello, traveler.",
            "shop.general.name": "General Store",
            "shop.general.description": "Sells useful things.",
            "tileset.terrain.name": "Terrain",
            "tileset.terrain.description": "Grass and stone.",
            "map.arena.name": "Arena",
            "map.fields.name": "Fields"
          }
        }
        """;

    private static string DefaultUi() => $$"""
        {
          "id": "{{CompilerTestWorkspace.UiDocumentId}}",
          "screens": [
            {
              "id": "hud",
              "title": "HUD",
              "labels": [ { "key": "hint", "text": "Café" } ]
            }
          ]
        }
        """;

    private static string DefaultAssetManifest() => $$"""
        {
          "assets": [
            {
              "id": "{{CompilerTestWorkspace.SpriteAssetId}}",
              "kind": "animation",
              "path": "textures/sprite.png",
              "pivotX": 16,
              "pivotY": 24,
              "frames": [
                { "x": 0, "y": 0, "width": 32, "height": 32, "durationTicks": 4 },
                { "x": 32, "y": 0, "width": 32, "height": 32, "durationTicks": 6 }
              ]
            },
            {
              "id": "{{CompilerTestWorkspace.IconAssetId}}",
              "kind": "texture",
              "path": "textures/icon.png"
            },
            {
              "id": "{{CompilerTestWorkspace.TilesetTextureAssetId}}",
              "kind": "texture",
              "path": "textures/tileset.png"
            },
            {
              "id": "{{CompilerTestWorkspace.MusicAssetId}}",
              "kind": "music",
              "path": "audio/theme.ogg",
              "audio": {
                "loopStart": 0,
                "loopEnd": 44100
              }
            },
            {
              "id": "{{CompilerTestWorkspace.SoundAssetId}}",
              "kind": "sound",
              "path": "audio/hit.wav"
            },
            {
              "id": "{{CompilerTestWorkspace.FontAssetId}}",
              "kind": "font",
              "path": "fonts/ui.ttf",
              "font": {
                "sizes": [16, 24],
                "codepoints": ["U+00E9"]
              }
            }
          ]
        }
        """;

    private static string Ones(int count) => string.Join(",", Enumerable.Repeat("1", count));
}
