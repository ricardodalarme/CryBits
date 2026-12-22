using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Compiler.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Store;
using CryBits.Content.Workspace.Documents;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;

namespace CryBits.Content.Service.Content;

/// <summary>
/// A temporary authoring root materialized from a validated draft snapshot.
/// </summary>
/// <remarks>
/// The root owns its directory and deletes it on disposal; a publish never leaves a partially written
/// authoring tree behind, whether the compile succeeds or fails.
/// </remarks>
public sealed class MaterializedAuthoringWorkspace : IDisposable
{
    private bool _disposed;

    internal MaterializedAuthoringWorkspace(string root)
    {
        Root = root;
        AuthoringRoot = Path.Combine(root, "content");
        AssetRoot = Path.Combine(root, "assets");
    }

    /// <summary>The temporary root directory.</summary>
    public string Root { get; }

    /// <summary>The authoring root passed to the compiler.</summary>
    public string AuthoringRoot { get; }

    /// <summary>The asset root passed to the compiler.</summary>
    public string AssetRoot { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temporary directory is not a publish failure.
        }
    }
}

/// <summary>
/// Materializes a validated snapshot into the authoring layout the W2-F compiler reads.
/// </summary>
/// <remarks>
/// <para>
/// The service never compiles a snapshot directly: the compiler is a file-based build tool and its
/// authoring format is the contract between editors and CI. A publish therefore writes the draft as
/// JSON plus source asset files, runs the compiler against that root, and removes the root afterwards.
/// </para>
/// <para>
/// Derived atlas page assets are filtered out of the manifest: they are compiler output, not authored
/// inputs, and re-adding them would change atlas layout. Font sizes are taken from the compiled font
/// section when available. Audio payloads prefer the compiler's canonical output, and an OGG source is
/// rejected because <see cref="AssetDescriptor"/> does not carry the encoded metadata the compiler
/// requires; fabricating it would silently publish a wrong duration.
/// </para>
/// </remarks>
public static class AuthoringMaterializer
{
    private const string DefinitionsDirectory = "definitions";
    private const string MapsDirectory = "maps";
    private const string LocalizationDirectory = "localization";
    private const string UiDirectory = "ui";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    /// <summary>Writes a snapshot and its UI documents to a fresh temporary authoring root.</summary>
    /// <param name="snapshot">The validated draft snapshot.</param>
    /// <param name="uiDocuments">The draft UI documents.</param>
    /// <param name="assets">The source asset store the snapshot descriptors resolve against.</param>
    /// <param name="compiledAssets">The compiler's asset section for the base revision, when available.</param>
    /// <param name="pageAssetCount">The upper bound of derived page identities to skip.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The disposable root, or a stable failure.</returns>
    public static async Task<Result<MaterializedAuthoringWorkspace>> MaterializeAsync(
        ContentSnapshot snapshot,
        ImmutableArray<UiDocument> uiDocuments,
        IContentAssetStore assets,
        AssetSection compiledAssets,
        int pageAssetCount,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(compiledAssets);
        ArgumentOutOfRangeException.ThrowIfNegative(pageAssetCount);

        if (FindLocaleFileCollision(snapshot.Localization) is { } collision)
        {
            return Result<MaterializedAuthoringWorkspace>.Fail(
                new Error(ContentServiceErrorCodes.ValidationFailed, collision));
        }

        var root = Path.Combine(
            Path.GetTempPath(),
            "crybits-content-publish-" + Path.GetRandomFileName());
        var workspace = new MaterializedAuthoringWorkspace(root);
        try
        {
            Directory.CreateDirectory(workspace.AuthoringRoot);
            Directory.CreateDirectory(workspace.AssetRoot);
            Directory.CreateDirectory(Path.Combine(workspace.AuthoringRoot, DefinitionsDirectory));
            Directory.CreateDirectory(Path.Combine(workspace.AuthoringRoot, MapsDirectory));
            Directory.CreateDirectory(Path.Combine(workspace.AuthoringRoot, LocalizationDirectory));
            Directory.CreateDirectory(Path.Combine(workspace.AuthoringRoot, UiDirectory));

            WriteRules(workspace.AuthoringRoot, snapshot);
            WriteDefinitions(workspace.AuthoringRoot, snapshot.Definitions);
            WriteMaps(workspace.AuthoringRoot, snapshot.Maps);
            WriteLocalization(workspace.AuthoringRoot, snapshot.Localization);
            WriteUiDocuments(workspace.AuthoringRoot, uiDocuments);

            var manifest = await WriteAssetsAsync(workspace, snapshot.Assets, assets, compiledAssets, pageAssetCount, ct)
                .ConfigureAwait(false);
            if (manifest.IsFailure)
            {
                workspace.Dispose();
                return Result<MaterializedAuthoringWorkspace>.Fail(manifest.Error);
            }

            return Result<MaterializedAuthoringWorkspace>.Ok(workspace);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            workspace.Dispose();
            return Result<MaterializedAuthoringWorkspace>.Fail(
                new Error(ContentServiceErrorCodes.Unavailable, "The authoring root cannot be materialized: " + exception.Message));
        }
    }

    private static void WriteRules(string root, ContentSnapshot snapshot)
    {
        var rules = snapshot.Rules;
        var document = new Dictionary<string, object?>
        {
            ["fallbackLocale"] = snapshot.Localization.FallbackLocale,
            ["movement"] = new Dictionary<string, object?>
            {
                ["walkUnitsPerTick"] = rules.Movement.WalkUnitsPerTick,
                ["runUnitsPerTick"] = rules.Movement.RunUnitsPerTick,
                ["diagonalCostNumerator"] = rules.Movement.DiagonalCostNumerator,
                ["diagonalCostDenominator"] = rules.Movement.DiagonalCostDenominator,
            },
            ["combat"] = new Dictionary<string, object?>
            {
                ["baseDamage"] = rules.Combat.BaseDamage,
                ["defenseScale"] = rules.Combat.DefenseScale,
                ["criticalChancePerMille"] = rules.Combat.CriticalChancePerMille,
                ["criticalMultiplierPerMille"] = rules.Combat.CriticalMultiplierPerMille,
                ["attackCooldownTicks"] = rules.Combat.AttackCooldownTicks,
                ["attackRangeTiles"] = rules.Combat.AttackRangeTiles,
            },
            ["vitals"] = new Dictionary<string, object?>
            {
                ["regenIntervalTicks"] = rules.Vitals.RegenIntervalTicks,
                ["hpPerRegen"] = rules.Vitals.HpPerRegen,
                ["mpPerRegen"] = rules.Vitals.MpPerRegen,
            },
            ["progression"] = new Dictionary<string, object?>
            {
                ["baseExperience"] = rules.Progression.BaseExperience,
                ["experienceGrowthPerMille"] = rules.Progression.ExperienceGrowthPerMille,
                ["maxLevel"] = rules.Progression.MaxLevel,
                ["statPointsPerLevel"] = rules.Progression.StatPointsPerLevel,
                ["partySharePercent"] = rules.Progression.PartySharePercent,
            },
            ["loot"] = new Dictionary<string, object?>
            {
                ["globalChanceMultiplierPerMille"] = rules.Loot.GlobalChanceMultiplierPerMille,
            },
            ["shops"] = new Dictionary<string, object?>
            {
                ["buyMultiplierPerMille"] = rules.Shops.BuyMultiplierPerMille,
                ["sellMultiplierPerMille"] = rules.Shops.SellMultiplierPerMille,
            },
        };

        WriteJson(Path.Combine(root, "rules.json"), document);
    }

    private static void WriteDefinitions(string root, DefinitionSet definitions)
    {
        var document = new Dictionary<string, object?>
        {
            ["classes"] = definitions.Classes.Items.Select(ToClass).ToArray(),
            ["items"] = definitions.Items.Items.Select(ToItem).ToArray(),
            ["npcs"] = definitions.Npcs.Items.Select(ToNpc).ToArray(),
            ["shops"] = definitions.Shops.Items.Select(ToShop).ToArray(),
            ["tilesets"] = definitions.Tilesets.Items.Select(ToTileset).ToArray(),
        };

        WriteJson(Path.Combine(root, DefinitionsDirectory, "content.json"), document);
    }

    private static object ToClass(ClassDefinition definition) =>
        new Dictionary<string, object?>
        {
            ["id"] = definition.Id.Value,
            ["name"] = definition.Name.Value,
            ["description"] = Text(definition.Description),
            ["sprite"] = definition.Sprite.Value,
            ["femaleSprite"] = definition.FemaleSprite?.Value,
            ["allowedGenders"] = definition.AllowedGenders.ToString(),
            ["baseStats"] = new Dictionary<string, object?>
            {
                ["strength"] = definition.BaseStats.Strength,
                ["endurance"] = definition.BaseStats.Endurance,
                ["intelligence"] = definition.BaseStats.Intelligence,
                ["agility"] = definition.BaseStats.Agility,
                ["will"] = definition.BaseStats.Will,
            },
            ["baseVitals"] = new Dictionary<string, object?>
            {
                ["hp"] = definition.BaseVitals.Hp,
                ["mp"] = definition.BaseVitals.Mp,
                ["maxHp"] = definition.BaseVitals.MaxHp,
                ["maxMp"] = definition.BaseVitals.MaxMp,
            },
            ["startingItems"] = definition.StartingItems
                .Select(item => new Dictionary<string, object?>
                {
                    ["item"] = item.Item.Value,
                    ["amount"] = item.Amount,
                })
                .ToArray(),
            ["startMap"] = definition.StartMap.Value,
            ["startPosition"] = new Dictionary<string, object?>
            {
                ["x"] = definition.StartPosition.X,
                ["y"] = definition.StartPosition.Y,
            },
            ["startDirection"] = definition.StartDirection.ToString(),
        };

    private static object ToItem(ItemDefinition definition) =>
        new Dictionary<string, object?>
        {
            ["id"] = definition.Id.Value,
            ["name"] = definition.Name.Value,
            ["description"] = Text(definition.Description),
            ["icon"] = definition.Icon.Value,
            ["kind"] = definition.Kind.ToString(),
            ["stackable"] = definition.Stackable,
            ["maxStack"] = definition.MaxStack,
            ["equipSlot"] = definition.EquipSlot?.ToString(),
            ["requiredClass"] = definition.RequiredClass?.Value,
            ["price"] = definition.Price,
            ["potionExperience"] = definition.PotionExperience,
            ["modifiers"] = definition.Modifiers
                .Select(modifier => new Dictionary<string, object?>
                {
                    ["kind"] = modifier.Kind.ToString(),
                    ["amount"] = modifier.Amount,
                })
                .ToArray(),
            ["potionEffects"] = definition.PotionEffects
                .Select(effect => new Dictionary<string, object?>
                {
                    ["vital"] = effect.Vital.ToString(),
                    ["amount"] = effect.Amount,
                    ["durationTicks"] = effect.DurationTicks,
                })
                .ToArray(),
        };

    private static object ToNpc(NpcDefinition definition) =>
        new Dictionary<string, object?>
        {
            ["id"] = definition.Id.Value,
            ["name"] = definition.Name.Value,
            ["description"] = Text(definition.Description),
            ["sprite"] = definition.Sprite.Value,
            ["behavior"] = definition.Behavior.ToString(),
            ["stats"] = new Dictionary<string, object?>
            {
                ["strength"] = definition.Stats.Strength,
                ["endurance"] = definition.Stats.Endurance,
                ["intelligence"] = definition.Stats.Intelligence,
                ["agility"] = definition.Stats.Agility,
                ["will"] = definition.Stats.Will,
            },
            ["vitals"] = new Dictionary<string, object?>
            {
                ["hp"] = definition.Vitals.Hp,
                ["mp"] = definition.Vitals.Mp,
                ["maxHp"] = definition.Vitals.MaxHp,
                ["maxMp"] = definition.Vitals.MaxMp,
            },
            ["aggroRangeTiles"] = definition.AggroRangeTiles,
            ["movementSpeed"] = definition.MovementSpeed,
            ["experienceReward"] = definition.ExperienceReward,
            ["drops"] = definition.Drops
                .Select(drop => new Dictionary<string, object?>
                {
                    ["item"] = drop.Item.Value,
                    ["chancePerMille"] = drop.ChancePerMille,
                    ["minAmount"] = drop.MinAmount,
                    ["maxAmount"] = drop.MaxAmount,
                })
                .ToArray(),
            ["dialogue"] = Text(definition.Dialogue),
            ["shop"] = definition.Shop?.Value,
            ["respawnSeconds"] = definition.RespawnSeconds,
        };

    private static object ToShop(ShopDefinition definition) =>
        new Dictionary<string, object?>
        {
            ["id"] = definition.Id.Value,
            ["name"] = definition.Name.Value,
            ["description"] = Text(definition.Description),
            ["items"] = definition.Items
                .Select(item => new Dictionary<string, object?>
                {
                    ["item"] = item.Item.Value,
                    ["buyPrice"] = item.BuyPrice,
                    ["sellPrice"] = item.SellPrice,
                })
                .ToArray(),
        };

    private static object ToTileset(TilesetDefinition definition) =>
        new Dictionary<string, object?>
        {
            ["id"] = definition.Id.Value,
            ["name"] = definition.Name.Value,
            ["description"] = Text(definition.Description),
            ["texture"] = definition.Texture.Value,
            ["tileWidth"] = definition.TileWidth,
            ["tileHeight"] = definition.TileHeight,
            ["tiles"] = definition.Tiles
                .Select(tile => new Dictionary<string, object?>
                {
                    ["index"] = tile.Index,
                    ["sourceX"] = tile.SourceX,
                    ["sourceY"] = tile.SourceY,
                    ["width"] = tile.Width,
                    ["height"] = tile.Height,
                    ["blocked"] = tile.Blocked,
                    ["flags"] = Flags(tile.Flags),
                })
                .ToArray(),
        };

    private static void WriteMaps(string root, MapCatalog maps)
    {
        foreach (var map in maps.Items)
        {
            WriteJson(
                Path.Combine(root, MapsDirectory, map.Definition.Id.Value.ToString("N", CultureInfo.InvariantCulture) + ".json"),
                ToMap(map));
        }
    }

    private static object ToMap(MapContent map)
    {
        var definition = map.Definition;
        return new Dictionary<string, object?>
        {
            ["id"] = definition.Id.Value,
            ["zone"] = definition.Zone.Value,
            ["name"] = definition.Name.Value,
            ["bounds"] = new Dictionary<string, object?>
            {
                ["x"] = definition.Bounds.X,
                ["y"] = definition.Bounds.Y,
                ["width"] = definition.Bounds.Width,
                ["height"] = definition.Bounds.Height,
            },
            ["environment"] = new Dictionary<string, object?>
            {
                ["music"] = definition.Environment.Music?.Value,
                ["ambientLight"] = definition.Environment.AmbientLight,
                ["weather"] = definition.Environment.Weather.ToString(),
                ["fogTexture"] = definition.Environment.FogTexture?.Value,
            },
            ["assetPalette"] = definition.AssetPalette.Select(id => id.Value.ToString()).ToArray(),
            ["spawns"] = definition.Spawns
                .Select(spawn => new Dictionary<string, object?>
                {
                    ["id"] = spawn.Id,
                    ["position"] = new Dictionary<string, object?>
                    {
                        ["x"] = spawn.Position.X,
                        ["y"] = spawn.Position.Y,
                    },
                    ["facing"] = spawn.Facing.ToString(),
                    ["kind"] = spawn.Kind.ToString(),
                })
                .ToArray(),
            ["npcs"] = definition.Npcs
                .Select(placement => new Dictionary<string, object?>
                {
                    ["npc"] = placement.Npc.Value,
                    ["position"] = new Dictionary<string, object?>
                    {
                        ["x"] = placement.Position.X,
                        ["y"] = placement.Position.Y,
                    },
                    ["respawnSeconds"] = placement.RespawnSeconds,
                })
                .ToArray(),
            ["warps"] = definition.Warps
                .Select(warp => new Dictionary<string, object?>
                {
                    ["from"] = new Dictionary<string, object?>
                    {
                        ["x"] = warp.From.X,
                        ["y"] = warp.From.Y,
                    },
                    ["target"] = new Dictionary<string, object?>
                    {
                        ["map"] = warp.Target.Map.Value,
                        ["position"] = new Dictionary<string, object?>
                        {
                            ["x"] = warp.Target.Position.X,
                            ["y"] = warp.Target.Position.Y,
                        },
                        ["facing"] = warp.Target.Facing.ToString(),
                    },
                })
                .ToArray(),
            ["revision"] = definition.Revision,
            ["chunks"] = map.Chunks
                .OrderBy(pair => pair.Key.X)
                .ThenBy(pair => pair.Key.Y)
                .Select(pair => ToChunk(pair.Value))
                .ToArray(),
        };
    }

    private static object ToChunk(MapChunk chunk)
    {
        var attributes = chunk.SortedAttributes
            .Select(pair => new Dictionary<string, object?>
            {
                ["x"] = pair.Key % ChunkCoord.SizeInTiles,
                ["y"] = pair.Key / ChunkCoord.SizeInTiles,
                ["blocked"] = pair.Value.Blocked,
                ["light"] = pair.Value.Light,
                ["trigger"] = pair.Value.Trigger,
                ["warp"] = pair.Value.Warp is { } warp
                    ? new Dictionary<string, object?>
                    {
                        ["map"] = warp.Map.Value,
                        ["position"] = new Dictionary<string, object?>
                        {
                            ["x"] = warp.Position.X,
                            ["y"] = warp.Position.Y,
                        },
                        ["facing"] = warp.Facing.ToString(),
                    }
                    : null,
                ["spawn"] = pair.Value.Spawn is { } spawn
                    ? new Dictionary<string, object?>
                    {
                        ["id"] = spawn.Id,
                        ["position"] = new Dictionary<string, object?>
                        {
                            ["x"] = spawn.Position.X,
                            ["y"] = spawn.Position.Y,
                        },
                        ["facing"] = spawn.Facing.ToString(),
                        ["kind"] = spawn.Kind.ToString(),
                    }
                    : null,
            })
            .ToArray();

        return new Dictionary<string, object?>
        {
            ["x"] = chunk.Coord.X,
            ["y"] = chunk.Coord.Y,
            ["ground"] = ToLayer(chunk.Ground),
            ["fringe"] = ToLayer(chunk.Fringe),
            ["collision"] = new Dictionary<string, object?>
            {
                ["blocked"] = BlockedTiles(chunk.Collision).ToArray(),
            },
            ["attributes"] = attributes,
        };
    }

    private static object? ToLayer(TileLayer layer)
    {
        if (layer.IsEmpty)
        {
            return null;
        }

        return new Dictionary<string, object?>
        {
            ["assetIndex"] = layer.AssetIndex.Select(index => (int)index).ToArray(),
            ["sourceX"] = layer.SourceX.Select(value => (int)value).ToArray(),
            ["sourceY"] = layer.SourceY.Select(value => (int)value).ToArray(),
            ["flags"] = layer.Flags.Select(flag => flag.ToString()).ToArray(),
        };
    }

    private static IEnumerable<object> BlockedTiles(CollisionMask mask)
    {
        for (var y = 0; y < ChunkCoord.SizeInTiles; y++)
        {
            for (var x = 0; x < ChunkCoord.SizeInTiles; x++)
            {
                if (mask.IsBlocked(x, y))
                {
                    yield return new Dictionary<string, object?> { ["x"] = x, ["y"] = y };
                }
            }
        }
    }

    // Each locale becomes one file. Windows and macOS ignore case, so the later catalog would replace the earlier.
    private static string? FindLocaleFileCollision(LocalizationSet localization)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var locale in localization.SortedLocales)
        {
            var file = SafeFile(locale);
            if (!files.TryAdd(file, locale))
            {
                return $"The locales '{files[file]}' and '{locale}' would be written to the same file. Rename or remove one.";
            }
        }

        return null;
    }

    private static void WriteLocalization(string root, LocalizationSet localization)
    {
        foreach (var locale in localization.SortedLocales)
        {
            var catalog = localization.Locales[locale];
            var entries = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in catalog.EntriesSortedByKey)
            {
                entries[entry.Key.Value] = entry.Value;
            }

            WriteJson(
                Path.Combine(root, LocalizationDirectory, SafeFile(locale) + ".json"),
                new Dictionary<string, object?>
                {
                    ["locale"] = locale,
                    ["entries"] = entries,
                });
        }
    }

    private static void WriteUiDocuments(string root, ImmutableArray<UiDocument> documents)
    {
        foreach (var document in documents)
        {
            var path = Path.Combine(root, UiDirectory, document.Id.Value.ToString("N", CultureInfo.InvariantCulture) + ".json");
            var payload = document.Payload.AsSpan();
            if (payload.Length > 0 && TryWriteCanonicalUi(path, document.Id, payload))
            {
                continue;
            }

            WriteJson(path, new Dictionary<string, object?>
            {
                ["id"] = document.Id.Value,
                ["payload"] = payload.Length == 0 ? null : Encoding.UTF8.GetString(payload),
            });
        }
    }

    private static bool TryWriteCanonicalUi(string path, UiDocumentId id, ReadOnlySpan<byte> payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload.ToArray());
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("id", out var idElement) ||
                idElement.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            if (!Guid.TryParseExact(idElement.GetString(), "D", out var parsed) || parsed != id.Value)
            {
                return false;
            }

            File.WriteAllBytes(path, payload.ToArray());
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static async Task<Result> WriteAssetsAsync(
        MaterializedAuthoringWorkspace workspace,
        AssetCatalog catalog,
        IContentAssetStore assets,
        AssetSection compiledAssets,
        int pageAssetCount,
        CancellationToken ct)
    {
        var derivedPages = new HashSet<AssetId>();
        for (var i = 0; i < pageAssetCount; i++)
        {
            derivedPages.Add(PageAssetId(i));
        }

        var entries = new List<Dictionary<string, object?>>();
        foreach (var descriptor in catalog.Items)
        {
            ct.ThrowIfCancellationRequested();
            if (derivedPages.Contains(descriptor.Id))
            {
                continue;
            }

            var compiled = compiledAssets.TryGet(descriptor.Id, out var compiledAsset)
                ? compiledAsset
                : null;

            byte[] bytes;
            if (descriptor.Kind is AssetKind.Sound or AssetKind.Music &&
                compiled is { Blob.IsDefaultOrEmpty: false })
            {
                // The compiled audio payload is the canonical output; using it keeps a republish
                // independent of a source file that may have been normalized away.
                bytes = compiled.Blob.ToArray();
            }
            else
            {
                var stored = await assets.GetAsync(descriptor.ContentHash, ct).ConfigureAwait(false);
                if (stored.IsFailure)
                {
                    return Result.Fail(
                        new Error(
                            ContentServiceErrorCodes.NotFound,
                            FormattableString.Invariant(
                                $"The source asset '{descriptor.ContentHash.ToHex()}' is not stored; upload it before publishing.")));
                }

                bytes = stored.Value.ToArray();
            }

            var extension = ExtensionFor(descriptor.Kind, bytes);
            if (descriptor.Kind is AssetKind.Sound or AssetKind.Music &&
                extension == ".ogg")
            {
                return Result.Fail(
                    new Error(
                        ContentServiceErrorCodes.ValidationFailed,
                        FormattableString.Invariant(
                            $"The OGG asset '{descriptor.Id.Value:D}' cannot be republished: the runtime asset descriptor does not carry the encoded audio metadata the compiler requires.")));
            }

            var fileName = descriptor.ContentHash.ToHex() + extension;
            await File.WriteAllBytesAsync(
                Path.Combine(workspace.AssetRoot, fileName),
                bytes,
                ct).ConfigureAwait(false);

            var entry = new Dictionary<string, object?>
            {
                ["id"] = descriptor.Id.Value,
                ["kind"] = descriptor.Kind.ToString(),
                ["path"] = fileName,
                ["pivotX"] = descriptor.PivotX,
                ["pivotY"] = descriptor.PivotY,
            };

            if (!descriptor.Frames.IsDefaultOrEmpty)
            {
                entry["frames"] = descriptor.Frames
                    .Select(frame => new Dictionary<string, object?>
                    {
                        ["x"] = frame.X,
                        ["y"] = frame.Y,
                        ["width"] = frame.Width,
                        ["height"] = frame.Height,
                        ["durationTicks"] = frame.DurationTicks,
                    })
                    .ToArray();
            }

            if (descriptor.Kind == AssetKind.Font)
            {
                var sizes = compiledAssets.Fonts
                    .Where(font => font.Font == descriptor.Id)
                    .SelectMany(font => font.Sizes.Select(size => size.Size))
                    .Distinct()
                    .Order()
                    .ToArray();
                if (sizes.Length == 0)
                {
                    sizes = [16, 24];
                }

                entry["font"] = new Dictionary<string, object?>
                {
                    ["sizes"] = sizes,
                };
            }

            entries.Add(entry);
        }

        WriteJson(
            Path.Combine(workspace.AuthoringRoot, "assets.json"),
            new Dictionary<string, object?> { ["assets"] = entries.ToArray() });
        return Result.Ok();
    }

    private static string ExtensionFor(AssetKind kind, ReadOnlySpan<byte> bytes)
    {
        if (kind is AssetKind.Sound or AssetKind.Music)
        {
            return bytes.StartsWith("OggS"u8) ? ".ogg" : ".wav";
        }

        if (kind == AssetKind.Font)
        {
            return ".ttf";
        }

        return ".png";
    }

    private static AssetId PageAssetId(int index)
    {
        var material = Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"crybits.atlas.pagecrybits.atlas.page/{index}"));
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(material, digest);
        digest[6] = (byte)((digest[6] & 0x0F) | 0x50);
        digest[8] = (byte)((digest[8] & 0x3F) | 0x80);
        return new AssetId(new Guid(digest[..16], bigEndian: true));
    }

    private static string? Text(CryBits.Content.Localization.LocalizationKey? key) =>
        key is { IsEmpty: false } value ? value.Value : null;

    private static List<string> Flags(TileFlags flags)
    {
        if (flags == TileFlags.None)
        {
            return [];
        }

        return flags.ToString()
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToList();
    }

    private static string SafeFile(string value) =>
        string.Concat(value.Select(character => char.IsLetterOrDigit(character) || character is '-' or '_' ? character : '_'));

    private static void WriteJson(string path, object document) =>
        File.WriteAllText(
            path,
            JsonSerializer.Serialize(document, JsonOptions),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
}
