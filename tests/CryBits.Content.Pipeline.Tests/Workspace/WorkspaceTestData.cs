using CryBits.Content.Pipeline.Session;
using CryBits.Content.Tests;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Content.Tests.Validation;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Deterministic fixtures and helpers shared by the workspace tests.</summary>
internal static class WorkspaceTestData
{
    /// <summary>The revision of the fixture base snapshot.</summary>
    public static readonly ContentRevision BaseRevision = ValidationTestData.Revision;

    /// <summary>The revision a test candidate is compiled under.</summary>
    public static readonly ContentRevision CandidateRevision =
        new(Guid.Parse("d0d0d0d0-d0d0-d0d0-d0d0-d0d0d0d0d0d0"));

    /// <summary>A published revision that is newer than the fixture base.</summary>
    public static readonly ContentRevision RemoteRevision =
        new(Guid.Parse("e0e0e0e0-e0e0-e0e0-e0e0-e0e0e0e0e0e0"));

    /// <summary>The identity of an item the workspace fixtures add.</summary>
    public static readonly ContentId<ItemDefinition> NewItemId =
        new(Guid.Parse("22222222-0000-0000-0000-0000000000aa"));

    /// <summary>The identity of a UI document the workspace fixtures add.</summary>
    public static readonly UiDocumentId UiDocumentId =
        new(Guid.Parse("99999999-0000-0000-0000-0000000000aa"));

    /// <summary>The chunk coordinate shared by the fixture maps.</summary>
    public static readonly ChunkCoord ChunkCoord = new(0, 0);

    /// <summary>The first fixture map identity.</summary>
    public static MapId FirstMapId => ValidationTestData.FirstMapId;

    /// <summary>A localization key no fixture locale defines.</summary>
    public static readonly LocalizationKey MissingKey = new("item.missing.name");

    /// <summary>Creates a validation-clean base snapshot.</summary>
    /// <returns>The fixture snapshot.</returns>
    public static ContentSnapshot Snapshot() => ValidationTestData.CreateSnapshot();

    /// <summary>Creates the fixture snapshot with a non-zero first map revision.</summary>
    /// <param name="revision">The first map definition revision.</param>
    /// <returns>A snapshot whose first map revision differs from its chunk revisions.</returns>
    public static ContentSnapshot SnapshotWithMapRevision(int revision)
    {
        var definition = ValidationTestData.CreateFirstDefinition() with { Revision = revision };
        return ValidationTestData.CreateSnapshotWithFirstMap(definition);
    }

    /// <summary>Creates the fixture snapshot with a custom localization set.</summary>
    /// <param name="localization">The localization set to use.</param>
    /// <returns>The fixture snapshot carrying the supplied localization.</returns>
    public static ContentSnapshot SnapshotWithLocalization(LocalizationSet localization) =>
        ValidationTestData.CreateSnapshot(localization: localization);

    /// <summary>Creates a localization set for the supplied locale entries.</summary>
    /// <param name="fallbackLocale">The fallback locale. It is added with an empty catalog when absent.</param>
    /// <param name="entries">The entries, keyed by locale.</param>
    /// <returns>A localization set that satisfies the fallback invariant.</returns>
    public static LocalizationSet LocalizationSet(
        string fallbackLocale,
        params (string Locale, LocalizationKey Key, string Text)[] entries)
    {
        var locales = new Dictionary<string, ImmutableDictionary<LocalizationKey, string>.Builder>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (!locales.TryGetValue(entry.Locale, out var catalog))
            {
                catalog = ImmutableDictionary.CreateBuilder<LocalizationKey, string>();
                locales.Add(entry.Locale, catalog);
            }

            catalog[entry.Key] = entry.Text;
        }

        if (!locales.ContainsKey(fallbackLocale))
        {
            locales.Add(fallbackLocale, ImmutableDictionary.CreateBuilder<LocalizationKey, string>());
        }

        var builder = ImmutableDictionary.CreateBuilder<string, LocalizationCatalog>();
        foreach (var pair in locales)
        {
            builder.Add(pair.Key, new LocalizationCatalog(pair.Key, pair.Value.ToImmutable()));
        }

        return new LocalizationSet(builder.ToImmutable(), fallbackLocale);
    }


    /// <summary>Opens an empty workspace over the fixture snapshot.</summary>
    /// <returns>The workspace.</returns>
    public static ProjectSession Open() => new ProjectSession(Snapshot());

    /// <summary>Creates a non-empty tile value using a defined palette entry.</summary>
    /// <param name="SourceX">The horizontal source offset, which distinguishes tiles.</param>
    /// <returns>The tile.</returns>
    public static MapTile Tile(byte SourceX = 1) =>
        new(0, SourceX, 0, TileFlags.None);

    /// <summary>Creates a tile that selects an arbitrary palette index.</summary>
    /// <param name="AssetIndex">The palette index of the tile.</param>
    /// <returns>The tile.</returns>
    public static MapTile PaletteTile(ushort AssetIndex) =>
        new(AssetIndex, 0, 0, TileFlags.None);

    /// <summary>Creates a new, otherwise valid item definition.</summary>
    /// <param name="name">The name localization key.</param>
    /// <returns>The item definition.</returns>
    public static ItemDefinition NewItem(LocalizationKey? name = null) =>
        ValidationTestData.CreateItem() with
        {
            Id = NewItemId,
            Name = name ?? new LocalizationKey("item.workspace.name"),
        };

    /// <summary>Creates a rule set from the defaults with a different loot limit.</summary>
    /// <param name="perMille">The loot multiplier per mille.</param>
    /// <returns>An initialized and valid rule set.</returns>
    public static GameRules Rules(int perMille) =>
        GameRules.Default with { Loot = new LootRules(perMille) };

    /// <summary>Creates a UI document.</summary>
    /// <param name="payload">The canonical payload.</param>
    /// <returns>The UI document.</returns>
    public static UiDocument UiDocument(string payload) =>
        new(UiDocumentId, [.. System.Text.Encoding.UTF8.GetBytes(payload)]);

}
